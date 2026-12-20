using WinMigrate.Core;

namespace WinMigrate.App;

/// Receiver-side software stage: compare old-machine apps against this machine,
/// classify importance, winget-install the missing ones (default non-C drive),
/// record what stays unmigrated on the old machine. Then data transfer proceeds.
public static class ReceiverFlow
{
    public static async Task<bool> ApproveAsync(Manifest manifest, string newProfile, IReadOnlyList<DriveInfo2> drives,
        bool installApps, Action<string> log, Action<List<AppCompare>>? onCompare = null)
    {
        var local = WindowsScan.ScanInstalledApps();
        var compared = Compare.CompareApps(manifest.Apps, local);
        onCompare?.Invoke(compared);
        log($"软件清单比对：旧机{manifest.Apps.Count}个，本机{local.Count}个");
        foreach (var c in compared)
            log($"  [{c.Level}] {c.Old.Name} {c.Old.Version} -> {c.Status}（{c.Reason}）{(c.WingetId != null ? " winget:" + c.WingetId : "")}");

        var missing = compared.Where(c => c.Status == CompareStatus.Missing && c.Level != Importance.Ignorable).ToList();
        var installedOk = new HashSet<string>();
        if (installApps && missing.Count > 0)
        {
            log($"一键安装漏装软件 {missing.Count} 个（默认装 C 盘以外最大盘）…");
            var results = await Winget.InstallManyAsync(missing, drives, log: log);
            foreach (var r in results)
            {
                log($"  安装 {(r.Ok ? "OK" : "FAIL")} {r.App}: {r.Message}");
                if (r.Ok) installedOk.Add(r.App);
            }
        }
        else if (missing.Count > 0)
        {
            log($"漏装 {missing.Count} 个未安装（--install-apps 可一键装），其数据留在旧机可后续补迁");
        }

        var pending = compared
            .Where(c => c.Status is CompareStatus.Missing or CompareStatus.UnknownSource && !installedOk.Contains(c.Old.Name))
            .Select(c => c.Old.Name).ToList();
        try
        {
            Directory.CreateDirectory(newProfile);
            new PendingRecord { NotMigratedApps = pending }
                .Save(Path.Combine(newProfile, "winmigrate-pending.json"));
            if (pending.Count > 0) log("未迁软件已记录 winmigrate-pending.json：" + string.Join(", ", pending));
        }
        catch (Exception ex) { log("记录未迁清单失败：" + ex.Message); }
        return true;
    }
}
