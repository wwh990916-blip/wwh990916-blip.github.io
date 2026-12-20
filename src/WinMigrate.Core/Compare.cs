namespace WinMigrate.Core;

public static class Compare
{
    private static readonly string[] IgnorableKeys = ["visual c++","vc++","redistributable",".net","runtime","运行库","update health","webview2","directx"];
    private static readonly string[] ImportantKeys = ["微信","飞书","钉钉","企业微信","数字国投","qq","office","wps","chrome","edge","firefox","输入法","sogou","搜狗","安全","杀毒","驱动","driver"];

    public static List<AppCompare> CompareApps(IReadOnlyList<InstalledApp> oldApps, IReadOnlyList<InstalledApp> newApps, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var result = new List<AppCompare>();
        foreach (var old in oldApps)
        {
            var match = newApps.FirstOrDefault(n => NameNorm.Norm(n.Name) == NameNorm.Norm(old.Name))
                        ?? newApps.FirstOrDefault(n => NameNorm.Norm(n.Name).Contains(NameNorm.Norm(old.Name)) || NameNorm.Norm(old.Name).Contains(NameNorm.Norm(n.Name)));
            var rule = Rules.Match(old.Name);
            CompareStatus status;
            if (match != null)
                status = NameNorm.CompareVersion(match.Version, old.Version) < 0 ? CompareStatus.InstalledOld : CompareStatus.InstalledOk;
            else
                status = string.IsNullOrEmpty(old.Source) || old.Source == "unknown" ? CompareStatus.UnknownSource : CompareStatus.Missing;

            var (level, reason) = Classify(old, rule, now);
            result.Add(new AppCompare(old, match, status, level, reason, rule?.WingetId, rule?.Key));
        }
        return result;
    }

    public static (Importance, string) Classify(InstalledApp app, AppRule? rule, DateTime nowUtc)
    {
        var name = app.Name.ToLowerInvariant();
        if (IgnorableKeys.Any(k => name.Contains(k))) return (Importance.Ignorable, "运行库/系统组件，新机按需自动补");
        if (rule?.HasChatData == true) return (Importance.Important, "有聊天记录/工作数据");
        if (ImportantKeys.Any(k => name.Contains(k))) return (Importance.Important, "办公/浏览器/输入法/安全类核心软件");
        if (app.LastUsedUtc is { } t)
        {
            var days = (nowUtc - t).TotalDays;
            if (days <= 30) return (Importance.Important, $"近{(int)Math.Max(1, days)}天用过");
            if (days > 365 && rule == null) return (Importance.Ignorable, "一年未用且无数据目录");
        }
        if (rule != null) return (Importance.Normal, "有配置数据，常用工具");
        return (Importance.Normal, "常用工具，无数据绑定");
    }
}
