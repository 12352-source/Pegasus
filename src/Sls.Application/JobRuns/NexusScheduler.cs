using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Sls.Application.Editing;
using Sls.Domain;

namespace Sls.Application.JobRuns;

/// <summary>
/// Which scheduler starts the jobs (R-146, docs/12 "Scheduler:*"): <c>Internal</c> is the one-minute heartbeat, <c>Nexus</c> is NexusOrchestrator. Only one is ever on, so a job can't start twice.
/// </summary>
public sealed class SchedulerOptions
{
    public const string Internal = "Internal", Nexus = "Nexus";
    public const string DefaultCommand = "& \"C:\\Services\\SlsJobs\\Run\\Sls.Jobs.Run.exe\" {job} --nexus --target {target}\r\nexit $LASTEXITCODE";

    public string Provider { get; set; } = Internal;
    public bool UsesNexus => Provider == Nexus;

    /// <summary>Nexus's address, for example <c>http://localhost:8080</c>.</summary>
    public string BaseUrl { get; set; } = "";
    /// <summary>The Nexus API key (sent as <c>X-API-Key</c>). A secret: never shown or logged.</summary>
    public string ApiKey { get; set; } = "";
    /// <summary>The Nexus customer folder Pegasus's jobs live in (the key should be limited to it).</summary>
    public int? CustomerId { get; set; }
    /// <summary>Put in front of a job's name in Nexus so Pegasus's jobs are easy to see.</summary>
    public string JobPrefix { get; set; } = "Pegasus ";
    /// <summary>The script Nexus runs for a job: <c>{job}</c> and <c>{target}</c> are filled in.</summary>
    public string Command { get; set; } = DefaultCommand;
    public string Target { get; set; } = "Test";

    /// <summary>Reads <c>Scheduler:*</c>. A provider other than Internal or Nexus is refused rather than guessed.</summary>
    public static SchedulerOptions From(IConfiguration? configuration)
    {
        var o = new SchedulerOptions();
        if (configuration is null) return o;
        var provider = configuration["Scheduler:Provider"];
        if (!string.IsNullOrWhiteSpace(provider))
            o.Provider = provider.Trim().Equals(Nexus, StringComparison.OrdinalIgnoreCase) ? Nexus : provider.Trim().Equals(Internal, StringComparison.OrdinalIgnoreCase) ? Internal
                : throw new InvalidOperationException($"Scheduler:Provider must be Internal or Nexus, not '{provider}'.");
        o.BaseUrl = (configuration["Scheduler:Nexus:BaseUrl"] ?? "").Trim();
        o.ApiKey = (configuration["Scheduler:Nexus:ApiKey"] ?? "").Trim();
        if (int.TryParse(configuration["Scheduler:Nexus:CustomerId"], out var customer)) o.CustomerId = customer;
        if (configuration["Scheduler:Nexus:JobPrefix"] is { } prefix) o.JobPrefix = prefix;
        if (!string.IsNullOrWhiteSpace(configuration["Scheduler:Nexus:Command"])) o.Command = configuration["Scheduler:Nexus:Command"]!;
        if (!string.IsNullOrWhiteSpace(configuration["Scheduler:Nexus:Target"])) o.Target = configuration["Scheduler:Nexus:Target"]!.Trim();
        return o;
    }
}

public sealed record NexusHealth(bool Ok, string? Problem);

/// <summary>
/// The Pegasus side of NexusOrchestrator (R-146 – R-152, Q-171): adds, changes, turns on or off, removes and runs Pegasus's jobs in Nexus through its REST API. Pegasus is the source of truth
/// (R-147): <see cref="ReconcileAsync"/> puts back anything changed in Nexus. A job in Nexus is named <see cref="SchedulerOptions.JobPrefix"/> + the Pegasus job name, which Nexus keeps unique.
/// </summary>
public sealed class NexusScheduler : IDisposable
{
    private static readonly TimeSpan HealthCache = TimeSpan.FromSeconds(30);
    private readonly SchedulerOptions _options;
    private readonly HttpClient? _http;
    private NexusHealth? _health;
    private DateTime _healthAt;

    public NexusScheduler(SchedulerOptions options, HttpMessageHandler? handler = null)
    {
        _options = options;
        if (!options.UsesNexus) return;
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromSeconds(15);
        if (Uri.TryCreate(options.BaseUrl.TrimEnd('/') + "/", UriKind.Absolute, out var baseUri)) _http.BaseAddress = baseUri;
        if (options.ApiKey.Length > 0) _http.DefaultRequestHeaders.Add("X-API-Key", options.ApiKey);
    }

    public SchedulerOptions Options => _options;
    public bool Enabled => _options.UsesNexus;

    public string NexusName(string jobName) => _options.JobPrefix + jobName;

    /// <summary>What Nexus should hold for a schedule row: daily at HH:MM or every N minutes, on or off, started through the Pegasus launcher, no retries (R-149).</summary>
    public Dictionary<string, object?> Payload(JobSchedule s, string description)
    {
        var daily = s.ScheduleType == JobScheduleTypes.Daily;
        var p = new Dictionary<string, object?>
        {
            ["name"] = NexusName(s.JobName),
            ["description"] = description,
            ["script_type"] = "powershell",
            ["script_content"] = _options.Command.Replace("{job}", s.JobName).Replace("{target}", _options.Target),
            ["schedule_type"] = daily ? "daily" : "interval",
            ["schedule_value"] = daily ? JobScheduleRules.Show(s.TimeOfDay) : $"{s.IntervalMinutes}m",
            ["is_enabled"] = s.IsEnabled,
            ["max_retries"] = 0,
            ["timeout_seconds"] = (int)TimeSpan.FromHours(3).TotalSeconds,
        };
        if (_options.CustomerId is { } customer) p["customer_id"] = customer;
        return p;
    }

    // ---- health ----

    /// <summary>Whether Nexus answers (R-151). Asked at most every 30 seconds, so the status light on every page is cheap.</summary>
    public async Task<NexusHealth> HealthAsync(CancellationToken ct = default)
    {
        if (_http is null) return new NexusHealth(true, null);
        if (_health is { } cached && DateTime.UtcNow - _healthAt < HealthCache) return cached;
        NexusHealth result;
        try
        {
            if (_http.BaseAddress is null) result = new NexusHealth(false, "Scheduler:Nexus:BaseUrl is not a web address.");
            else
            {
                using var response = await _http.GetAsync("health", ct);
                result = response.IsSuccessStatusCode ? new NexusHealth(true, null) : new NexusHealth(false, $"Nexus answered {(int)response.StatusCode}.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException) { result = new NexusHealth(false, $"Nexus does not answer: {ex.Message}"); }
        (_health, _healthAt) = (result, DateTime.UtcNow);
        return result;
    }

    // ---- jobs ----

    private sealed record NexusJob(int Id, string Name, bool IsEnabled, string? ScheduleType, string? ScheduleValue, string? ScriptContent, int? CustomerId);

    private async Task<List<NexusJob>> ListAsync(CancellationToken ct)
    {
        using var response = await Send(HttpMethod.Get, "api/jobs", null, ct);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var jobs = new List<NexusJob>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            string? Str(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            jobs.Add(new NexusJob(e.GetProperty("id").GetInt32(), Str("name") ?? "", e.TryGetProperty("is_enabled", out var en) && en.ValueKind == JsonValueKind.True,
                Str("schedule_type"), Str("schedule_value"), Str("script_content"),
                e.TryGetProperty("customer_id", out var cu) && cu.ValueKind == JsonValueKind.Number ? cu.GetInt32() : null));
        }
        return jobs;
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        if (_http is null || _http.BaseAddress is null) throw new ValidationException("Nexus is not set up: Scheduler:Nexus:BaseUrl is missing.");
        if (_options.ApiKey.Length == 0) throw new ValidationException("Nexus is not set up: Scheduler:Nexus:ApiKey is missing.");
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { throw new ValidationException($"Nexus does not answer: {ex.Message}"); }
        if (response.IsSuccessStatusCode) return response;
        var detail = await response.Content.ReadAsStringAsync(ct);
        response.Dispose();
        throw new ValidationException(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? $"Nexus refused the request ({(int)response.StatusCode}). Check the API key and that it may manage jobs in the Pegasus folder."
            : $"Nexus answered {(int)response.StatusCode}: {(detail.Length > 300 ? detail[..300] : detail)}");
    }

    private static bool Matches(NexusJob j, Dictionary<string, object?> want) =>
        (want.TryGetValue("customer_id", out var cust) && cust is int wantCustomer ? j.CustomerId == wantCustomer : true)
        && j.IsEnabled == (bool)want["is_enabled"]! && string.Equals(j.ScheduleType, (string)want["schedule_type"]!, StringComparison.OrdinalIgnoreCase)
        && j.ScheduleValue == (string?)want["schedule_value"] && Normal(j.ScriptContent) == Normal((string?)want["script_content"]);

    private static string Normal(string? s) => (s ?? "").Replace("\r\n", "\n").Trim();

    /// <summary>Adds the job to Nexus, or changes it when it is there. Throws a <see cref="ValidationException"/> (readable) when Nexus can't be reached or refuses.</summary>
    public async Task SyncAsync(JobSchedule schedule, string description, CancellationToken ct = default)
    {
        var existing = (await ListAsync(ct)).FirstOrDefault(j => j.Name == NexusName(schedule.JobName));
        var payload = Payload(schedule, description);
        (existing is null ? await Send(HttpMethod.Post, "api/jobs", payload, ct) : await Send(HttpMethod.Put, $"api/jobs/{existing.Id}", payload, ct)).Dispose();
    }

    /// <summary>Takes the job out of Nexus (history stays in Pegasus). A job that isn't there is fine.</summary>
    public async Task RemoveAsync(string jobName, CancellationToken ct = default)
    {
        if ((await ListAsync(ct)).FirstOrDefault(j => j.Name == NexusName(jobName)) is { } existing)
            (await Send(HttpMethod.Delete, $"api/jobs/{existing.Id}", null, ct)).Dispose();
    }

    /// <summary>Asks Nexus to start the job now (R-148).</summary>
    public async Task RunNowAsync(string jobName, CancellationToken ct = default)
    {
        var existing = (await ListAsync(ct)).FirstOrDefault(j => j.Name == NexusName(jobName))
            ?? throw new ValidationException($"{jobName} isn't in Nexus yet. Save its schedule first, or run the Nexus sync.");
        (await Send(HttpMethod.Post, $"api/jobs/{existing.Id}/run", null, ct)).Dispose();
    }

    /// <summary>
    /// Makes Nexus match Pegasus (R-147): adds a missing job and puts back one that was changed in Nexus. Returns what it did, for the page and the log. It never removes a job Pegasus doesn't know.
    /// </summary>
    public async Task<IReadOnlyList<string>> ReconcileAsync(IEnumerable<JobSchedule> schedules, CancellationToken ct = default)
    {
        var done = new List<string>();
        var jobs = await ListAsync(ct);
        foreach (var s in schedules)
        {
            var description = JobScheduleRules.DefaultFor(s.JobName)?.Description ?? s.JobName;
            var want = Payload(s, description);
            var have = jobs.FirstOrDefault(j => j.Name == NexusName(s.JobName));
            if (have is null)
            {
                (await Send(HttpMethod.Post, "api/jobs", want, ct)).Dispose();
                done.Add($"{s.JobName}: added to Nexus");
            }
            else if (!Matches(have, want))
            {
                (await Send(HttpMethod.Put, $"api/jobs/{have.Id}", want, ct)).Dispose();
                done.Add($"{s.JobName}: put back to Pegasus's schedule");
            }
        }
        return done;
    }

    public void Dispose() => _http?.Dispose();
}
