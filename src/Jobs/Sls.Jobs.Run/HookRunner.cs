using System.Collections;
using System.Text;

namespace Sls.Jobs.Run;

/// <summary>What a site hook did (docs/12-site-setup-and-hooks.md): whether it worked, what it printed, and the environment variables it set for the job.</summary>
public sealed record HookResult(bool Worked, string Output, IReadOnlyDictionary<string, string> EnvironmentChanges);

/// <summary>
/// Runs a site hook, <c>&lt;Job&gt;.&lt;SiteId&gt;.begin.ps1</c> or <c>.end.ps1</c>, in its own PowerShell (Windows only), exactly as run-job.ps1 did: with the named parameters
/// -Job -SiteId -Root -Target (and, for an end hook, -JobExitCode and -JobOutput). A hook "works" unless it throws or exits non-zero. Environment variables a begin hook sets
/// (for example <c>$env:Ach__FileNamePattern</c>) are handed on to the job, as before.
/// </summary>
public static partial class HookRunner
{
    private const string EnvMark = "@@ENV@@", WorkedMark = "@@WORKED@@=";

    [System.Text.RegularExpressions.GeneratedRegex("<Objs [^>]*>.*?</Objs>", System.Text.RegularExpressions.RegexOptions.Singleline)]
    private static partial System.Text.RegularExpressions.Regex Clixml();

    // Reads its inputs from SLS_HOOK_* variables, so nothing needs quoting; prints the hook's output, then the environment it left behind, then whether it worked.
    private const string Script = """
        $ErrorActionPreference = 'Continue'
        $ProgressPreference = 'SilentlyContinue'
        $arguments = @{ Job = $env:SLS_HOOK_JOB; SiteId = $env:SLS_HOOK_SITEID; Root = $env:SLS_HOOK_ROOT; Target = $env:SLS_HOOK_TARGET }
        if ($env:SLS_HOOK_STAGE -eq 'end') { $arguments.JobExitCode = [int]$env:SLS_HOOK_JOBEXITCODE; $arguments.JobOutput = $env:SLS_HOOK_JOBOUTPUT }
        $global:LASTEXITCODE = 0
        $worked = $true
        try { $hookOutput = & $env:SLS_HOOK_FILE @arguments 2>&1 } catch { $hookOutput = "$_"; $worked = $false }
        if ($LASTEXITCODE -ne 0) { $worked = $false }
        (($hookOutput | ForEach-Object { "$_" }) -join "`n")
        '@@ENV@@'
        Get-ChildItem Env: | ForEach-Object { '{0}={1}' -f $_.Name, ($_.Value -replace "`r?`n", ' ') }
        '@@WORKED@@=' + $worked
        """;

    /// <summary>The hook file for a stage ("begin" or "end"), or null when there is none or no site id.</summary>
    public static string? Find(string root, string job, string siteId, string stage)
    {
        if (string.IsNullOrEmpty(siteId)) return null;
        var file = Path.Combine(root, "hooks", $"{job}.{siteId}.{stage}.ps1");
        return File.Exists(file) ? file : null;
    }

    public static async Task<HookResult> RunAsync(string hookFile, string stage, string job, string siteId, string root, string target, int? jobExitCode, string? jobOutput, CancellationToken ct = default)
    {
        var environment = new Dictionary<string, string>
        {
            ["SLS_HOOK_FILE"] = hookFile, ["SLS_HOOK_STAGE"] = stage, ["SLS_HOOK_JOB"] = job, ["SLS_HOOK_SITEID"] = siteId, ["SLS_HOOK_ROOT"] = root, ["SLS_HOOK_TARGET"] = target,
            ["SLS_HOOK_JOBEXITCODE"] = (jobExitCode ?? 0).ToString(), ["SLS_HOOK_JOBOUTPUT"] = jobOutput ?? "",
        };
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(Script));
        try
        {
            var (_, text) = await JobProcess.RunAsync("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded], TimeSpan.FromMinutes(30),
                environment, root, captureOutput: true, ct);
            return Parse(text, Environment.GetEnvironmentVariables());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new HookResult(false, $"The hook could not be run: {ex.Message}", new Dictionary<string, string>());
        }
    }

    /// <summary>Splits the script's output into the hook's own words, the environment variables that differ from <paramref name="before"/>, and whether it worked.</summary>
    public static HookResult Parse(string text, IDictionary before)
    {
        text = Clixml().Replace(text, "").Replace("#< CLIXML", ""); // PowerShell writes progress records to a redirected error stream as XML: not the hook's words
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var envAt = lines.IndexOf(EnvMark);
        var workedLine = lines.LastOrDefault(l => l.StartsWith(WorkedMark, StringComparison.Ordinal));
        if (envAt < 0 || workedLine is null) return new HookResult(false, text.Trim(), new Dictionary<string, string>()); // PowerShell itself failed: say what it said
        var output = string.Join("\r\n", lines.Take(envAt)).Trim();
        var changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(envAt + 1).TakeWhile(l => !l.StartsWith(WorkedMark, StringComparison.Ordinal)))
        {
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var name = line[..eq];
            if (name.StartsWith("SLS_HOOK_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("PS", StringComparison.OrdinalIgnoreCase)) continue; // PowerShell's own
            var value = line[(eq + 1)..];
            if (!(before.Contains(name) && string.Equals(before[name]?.ToString(), value, StringComparison.Ordinal))) changes[name] = value;
        }
        return new HookResult(string.Equals(workedLine[WorkedMark.Length..].Trim(), "True", StringComparison.OrdinalIgnoreCase), output, changes);
    }
}
