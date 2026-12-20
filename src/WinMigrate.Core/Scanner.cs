namespace WinMigrate.Core;

public static class Scanner
{
    private static readonly string[] DocFolders = ["Desktop", "Documents", "Downloads", "Pictures", "Videos", "Music"];
    private static readonly HashSet<string> BlacklistRoots = new(StringComparer.OrdinalIgnoreCase)
        { "Windows", "Program Files", "Program Files (x86)", "ProgramData", "$Recycle.Bin", "System Volume Information", "Recovery" };

    public static bool IsBlacklisted(string path)
    {
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Any(p => BlacklistRoots.Contains(p)) || Rules.IsCachePath(path);
    }

    public static List<FileItem> ScanDocuments(string userProfile)
    {
        var items = new List<FileItem>();
        foreach (var folder in DocFolders)
        {
            var dir = Path.Combine(userProfile, folder);
            if (Directory.Exists(dir)) AddTree(items, dir, userProfile, "文档", null);
        }
        foreach (var extra in new[] { ".ssh", ".gitconfig" })
        {
            var p = Path.Combine(userProfile, extra);
            if (File.Exists(p)) items.Add(new FileItem(p, extra, new FileInfo(p).Length, "配置", null, p));
            else if (Directory.Exists(p)) AddTree(items, p, userProfile, "配置", null);
        }
        return items;
    }

    public static List<FileItem> ScanAppData(string userProfile, IEnumerable<string>? onlyRuleKeys = null)
    {
        var items = new List<FileItem>();
        foreach (var rule in Rules.All)
        {
            if (onlyRuleKeys != null && !onlyRuleKeys.Contains(rule.Key)) continue;
            foreach (var tpl in rule.DataPaths)
            {
                var path = Rules.Expand(tpl, userProfile);
                if (File.Exists(path)) items.Add(new FileItem(path, Path.GetRelativePath(userProfile, path), new FileInfo(path).Length, "软件数据", rule.Key, path));
                else if (Directory.Exists(path)) AddTree(items, path, userProfile, "软件数据", rule.Key);
            }
        }
        return items;
    }

    public static List<FileItem> ScanExtraFolder(string folder)
    {
        var items = new List<FileItem>();
        if (Directory.Exists(folder)) AddTree(items, folder, Path.GetDirectoryName(folder.TrimEnd('\\', '/')) ?? folder, "文档", null);
        return items;
    }

    private static void AddTree(List<FileItem> items, string dir, string baseDir, string category, string? ruleKey)
    {
        foreach (var file in EnumerateSafe(dir))
        {
            if (IsBlacklisted(file)) continue;
            try
            {
                var fi = new FileInfo(file);
                items.Add(new FileItem(file, Path.GetRelativePath(baseDir, file), fi.Length, category, ruleKey, file));
            }
            catch { /* locked/unreadable: skip, reported by caller count diff */ }
        }
        // keep empty dirs
        foreach (var d in EnumerateDirsSafe(dir))
        {
            if (IsBlacklisted(d)) continue;
            if (!Directory.EnumerateFileSystemEntries(d).Any())
                items.Add(new FileItem(d, Path.GetRelativePath(baseDir, d), -1, category, ruleKey, d)); // Size=-1 => empty dir marker
        }
    }

    private static IEnumerable<string> EnumerateSafe(string dir)
    {
        var stack = new Stack<string>(); stack.Push(dir);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            string[] files = [], dirs = [];
            try { files = Directory.GetFiles(cur); } catch { }
            try { dirs = Directory.GetDirectories(cur); } catch { }
            foreach (var f in files) yield return f;
            foreach (var d in dirs) if (!Rules.IsCachePath(d)) stack.Push(d);
        }
    }
    private static IEnumerable<string> EnumerateDirsSafe(string dir)
    {
        var stack = new Stack<string>(); stack.Push(dir);
        while (stack.Count > 0)
        {
            var cur = stack.Pop();
            string[] dirs = [];
            try { dirs = Directory.GetDirectories(cur); } catch { }
            foreach (var d in dirs) { yield return d; stack.Push(d); }
        }
    }
}
