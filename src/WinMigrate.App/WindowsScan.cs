using Microsoft.Win32;
using WinMigrate.Core;

namespace WinMigrate.App;

public static class WindowsScan
{
    public static List<InstalledApp> ScanInstalledApps()
    {
        var apps = new List<InstalledApp>();
        if (!OperatingSystem.IsWindows()) return apps;
        var roots = new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64),
            (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Registry64),
        };
        foreach (var (hive, view) in roots)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var uninstall = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
                if (uninstall == null) continue;
                foreach (var subName in uninstall.GetSubKeyNames())
                {
                    using var sub = uninstall.OpenSubKey(subName);
                    var name = sub?.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (sub!.GetValue("SystemComponent") is int sc && sc == 1) continue;
                    apps.Add(new InstalledApp(name, sub.GetValue("DisplayVersion") as string,
                        sub.GetValue("Publisher") as string, sub.GetValue("InstallLocation") as string, "registry"));
                }
            }
            catch { }
        }
        return apps.GroupBy(a => NameNorm.Norm(a.Name)).Select(g => g.First()).OrderBy(a => a.Name).ToList();
    }

    public static List<DriveInfo2> GetDrives()
    {
        var sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        return DriveInfo.GetDrives().Where(d => d.IsReady && d.DriveType == DriveType.Fixed)
            .Select(d => new DriveInfo2(d.RootDirectory.FullName, d.AvailableFreeSpace,
                d.RootDirectory.FullName.Equals(sysRoot, StringComparison.OrdinalIgnoreCase))).ToList();
    }
}
