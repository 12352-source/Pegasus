using System.Diagnostics;
using Sls.Application.JobRuns;

namespace Sls.Jobs.Run;

/// <summary>Starts a program, collects what it prints in the order it printed it, and stops it if it runs too long.</summary>
public static class JobProcess
{
    /// <summary>Runs <paramref name="exe"/>. Throws when it can't be started (missing, blocked). After <paramref name="limit"/> the program and its children are stopped and the code is 2.</summary>
    public static async Task<(int ExitCode, string Output)> RunAsync(string exe, IEnumerable<string> args, TimeSpan limit, IReadOnlyDictionary<string, string>? environment = null,
        string? workingDirectory = null, bool captureOutput = true, CancellationToken ct = default)
    {
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = captureOutput, RedirectStandardError = captureOutput,
            RedirectStandardInput = false, WorkingDirectory = workingDirectory ?? Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory,
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        if (environment is not null) foreach (var (k, v) in environment) start.Environment[k] = v;

        var lines = new List<string>();
        using var process = new Process { StartInfo = start };
        if (captureOutput)
        {
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (lines) lines.Add(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (lines) lines.Add(e.Data); };
        }
        process.Start();
        if (captureOutput)
        {
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(limit);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            process.WaitForExit(); // let the last lines of output arrive
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { /* it finished just now */ }
            await process.WaitForExitAsync(CancellationToken.None);
            lock (lines) lines.Add($"[Stopped by the job launcher: it was still running after {limit.TotalMinutes:0} minutes.]");
            return (2, Joined(lines));
        }
        return (process.ExitCode, Joined(lines));
    }

    private static string Joined(List<string> lines)
    {
        lock (lines) return string.Join("\r\n", lines);
    }
}

/// <summary>
/// How the heartbeat starts a due job today (R-132): the launcher is started again as a child process for that job, and the heartbeat waits for it. In AWS an ECS-starting
/// <see cref="IJobStarter"/> takes its place (Q-145).
/// </summary>
public sealed class ProcessJobStarter(string launcherExe, IReadOnlyList<string> launcherArgs, string? root) : IJobStarter
{
    public static readonly TimeSpan Limit = TimeSpan.FromHours(3);

    /// <summary>
    /// How to start this launcher again: its own program, or, when it was started through <c>dotnet Sls.Jobs.Run.dll</c> (a developer's PC), <c>dotnet</c> with the DLL first.
    /// </summary>
    public static (string Exe, IReadOnlyList<string> Args) Self()
    {
        var path = Environment.ProcessPath!;
        return Path.GetFileNameWithoutExtension(path).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? (path, [typeof(ProcessJobStarter).Assembly.Location]) : (path, []);
    }

    public async Task StartAsync(string job, string target, CancellationToken ct)
    {
        var args = new List<string>(launcherArgs) { job, "--scheduled", "--target", target };
        if (root is not null) { args.Add("--root"); args.Add(root); }
        await JobProcess.RunAsync(launcherExe, args, Limit, captureOutput: false, ct: ct); // the launcher records the run itself
    }
}
