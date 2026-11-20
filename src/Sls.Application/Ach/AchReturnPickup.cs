using Microsoft.Extensions.Configuration;
using Sls.Application.Editing;

namespace Sls.Application.Ach;

public sealed record AchPickedUp(string FileName, string Outcome, string? MovedTo, AchLoadResult? Result, string? Problem);

/// <summary>
/// Picks up the bank's return, notification and reject files from the folder the transmissions team drops them in (docs/02-data-model.md, "Folders and the two jobs",
/// Q-162 c), loads each with <see cref="AchReturnService"/>, and moves it: to a dated folder under the processed folder when it was read (even a duplicate), or to the
/// error folder, with a note of why, when it could not be. Files are never deleted. A file is taken only once it has stopped changing, so one still being copied is left alone.
/// </summary>
public class AchReturnPickup(AchReturnService returns, IConfiguration configuration, TimeProvider clock)
{
    public const string InboundFolderSetting = "Ach:InboundFolder";
    public const string ProcessedFolderSetting = "Ach:ProcessedFolder";
    public const string ErrorFolderSetting = "Ach:ErrorFolder";
    public const string StableSecondsSetting = "Ach:StableSeconds";
    public const int DefaultStableSeconds = 60;

    /// <summary>Not taken at all: still being written by a copy, or not a bank file.</summary>
    private static bool IsTemporary(string name) =>
        name.StartsWith('.') || name.StartsWith('~') || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".filepart", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".reason.txt", StringComparison.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<AchPickedUp>> RunAsync(bool dryRun, CancellationToken ct = default)
    {
        if (configuration[InboundFolderSetting] is not { Length: > 0 } inbound) return [];
        if (!Directory.Exists(inbound)) return [];
        var processed = configuration[ProcessedFolderSetting] is { Length: > 0 } p ? p : Path.Combine(inbound, "processed");
        var errors = configuration[ErrorFolderSetting] is { Length: > 0 } e ? e : Path.Combine(inbound, "error");
        var stable = int.TryParse(configuration[StableSecondsSetting], out var s) && s >= 0 ? s : DefaultStableSeconds;
        var now = clock.GetUtcNow().UtcDateTime;

        var results = new List<AchPickedUp>();
        foreach (var path in Directory.EnumerateFiles(inbound).OrderBy(f => File.GetLastWriteTimeUtc(f)).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(path);
            if (IsTemporary(name)) continue;
            if (now - File.GetLastWriteTimeUtc(path) < TimeSpan.FromSeconds(stable))
            {
                results.Add(new(name, "waiting: still changing", null, null, null));
                continue;
            }

            byte[] bytes;
            try { bytes = await File.ReadAllBytesAsync(path, ct); }
            catch (IOException)
            {
                results.Add(new(name, "waiting: in use", null, null, null)); // locked by the copier: next time
                continue;
            }
            if (dryRun) { results.Add(new(name, "would load", null, null, null)); continue; }

            try
            {
                var result = await returns.LoadAsync(name, bytes, ct);
                if (result.Refused is not null)
                {
                    var moved = Move(path, errors, name, result.Refused);
                    results.Add(new(name, "refused", moved, result, result.Refused));
                }
                else results.Add(new(name, result.DuplicateFile ? "already loaded" : "loaded", Move(path, Path.Combine(processed, DateOnly.FromDateTime(now).ToString("yyyy-MM-dd")), name, null), result, null));
            }
            catch (Exception ex) when (ex is ValidationException or IOException or InvalidOperationException)
            {
                results.Add(new(name, "error", Move(path, errors, name, ex.Message), null, ex.Message));
            }
        }
        return results;
    }

    /// <summary>Moves the file into <paramref name="folder"/>, never over another (a clash gets a number), with a note beside it when there is a reason.</summary>
    private static string Move(string path, string folder, string name, string? reason)
    {
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, name);
        for (var n = 1; File.Exists(target); n++) target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)}.{n}{Path.GetExtension(name)}");
        File.Move(path, target);
        if (reason is not null) File.WriteAllText(target + ".reason.txt", reason);
        return target;
    }
}
