using System.Diagnostics;

namespace WinMigrate.Core;

public static class Winget
{
    public static string BuildInstallArgs(string wingetId, string? location)
    {
        var args = $"install --id {wingetId} --exact --silent --accept-package-agreements --accept-source-agreements";
        if (!string.IsNullOrEmpty(location)) args += $" --location \"{location}\"";
        return args;
    }

    public sealed record InstallResult(string App, bool Ok, string Message);

    /// Install one by one; failure does not block others.
    public static async Task<List<InstallResult>> InstallManyAsync(IEnumerable<AppCompare> apps, IReadOnlyList<DriveInfo2> drives,
        Func<string, string, Task<(int Code, string Output)>>? runner = null, Action<string>? log = null)
    {
        runner ??= DefaultRunner;
        var results = new List<InstallResult>();
        foreach (var app in apps)
        {
            if (app.WingetId == null) { results.Add(new(app.Old.Name, false, "无 winget 包，需手动安装")); continue; }
            var location = PathMapper.DefaultInstallDir(drives, app.Old.Name);
            try
            {
                var (code, output) = await runner("winget", BuildInstallArgs(app.WingetId, location));
                if (code != 0 && output.Contains("location", StringComparison.OrdinalIgnoreCase))
                {
                    log?.Invoke($"{app.Old.Name} 不支持改路径，改装 C 盘");
                    (code, output) = await runner("winget", BuildInstallArgs(app.WingetId, null));
                }
                results.Add(new(app.Old.Name, code == 0, code == 0 ? $"已装到 {location}" : $"安装失败 code={code}"));
            }
            catch (Exception ex) { results.Add(new(app.Old.Name, false, ex.Message)); }
        }
        return results;
    }

    private static async Task<(int, string)> DefaultRunner(string file, string args)
    {
        var psi = new ProcessStartInfo(file, args) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            return (-1, "安装超时10分钟已终止");
        }
        return (p.ExitCode, await outTask + await errTask);
    }
}

/// Records apps whose data was NOT migrated (stays on old machine), for later补迁.
public sealed class PendingRecord
{
    public List<string> NotMigratedApps { get; set; } = [];
    public DateTime RecordedUtc { get; set; } = DateTime.UtcNow;
    public void Save(string path) => File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(this, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    public static PendingRecord Load(string path) => File.Exists(path)
        ? System.Text.Json.JsonSerializer.Deserialize<PendingRecord>(File.ReadAllText(path)) ?? new()
        : new();
}
