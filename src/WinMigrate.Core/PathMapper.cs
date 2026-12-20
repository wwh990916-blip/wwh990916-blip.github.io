namespace WinMigrate.Core;

public static class PathMapper
{
    /// Map a source absolute path to target. UserProfile paths map to new profile.
    /// Drive paths: if target drive exists keep, else largest non-system drive, keep structure.
    public static (string Target, string? Mapping) Map(string sourcePath, string oldProfile, string newProfile, IReadOnlyList<DriveInfo2> targetDrives)
    {
        var src = sourcePath.Replace('/', '\\');
        var oldP = oldProfile.Replace('/', '\\').TrimEnd('\\');
        if (src.StartsWith(oldP + "\\", StringComparison.OrdinalIgnoreCase) || src.Equals(oldP, StringComparison.OrdinalIgnoreCase))
        {
            var rel = src[oldP.Length..].TrimStart('\\');
            return (Path.Combine(newProfile, rel.Replace('\\', Path.DirectorySeparatorChar)), null);
        }
        // Drive-rooted e.g. E:\Work\a.txt
        if (src.Length >= 3 && src[1] == ':' && src[2] == '\\')
        {
            var root = src[..3];
            if (targetDrives.Any(d => d.Root.Equals(root, StringComparison.OrdinalIgnoreCase)))
                return (src.Replace('\\', Path.DirectorySeparatorChar), null);
            var best = targetDrives.Where(d => !d.IsSystem).OrderByDescending(d => d.FreeBytes).FirstOrDefault()
                       ?? targetDrives.OrderByDescending(d => d.FreeBytes).FirstOrDefault();
            if (best == null) return (src, null);
            var target = Path.Combine(best.Root, src[3..].Replace('\\', Path.DirectorySeparatorChar));
            return (target, $"{src} -> {target}");
        }
        return (Path.Combine(newProfile, "WinMigrate-Inbox", Path.GetFileName(src)), $"{src} -> inbox");
    }

    public static DriveInfo2? LargestNonSystem(IReadOnlyList<DriveInfo2> drives)
        => drives.Where(d => !d.IsSystem).OrderByDescending(d => d.FreeBytes).FirstOrDefault();

    public static string DefaultInstallDir(IReadOnlyList<DriveInfo2> drives, string appName)
    {
        var best = LargestNonSystem(drives);
        var safe = string.Concat(appName.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
        if (best == null) return Path.Combine(@"C:\Program Files", safe);
        return Path.Combine(best.Root, "Program Files", safe);
    }

    public static bool CheckSpace(long neededBytes, IReadOnlyList<DriveInfo2> drives, out string message)
    {
        var totalFree = drives.Sum(d => d.FreeBytes);
        if (neededBytes > totalFree) { message = $"空间不足：需 {neededBytes / 1048576} MB，可用 {totalFree / 1048576} MB"; return false; }
        message = "空间足够"; return true;
    }
}
