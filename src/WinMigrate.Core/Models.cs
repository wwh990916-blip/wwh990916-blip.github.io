namespace WinMigrate.Core;

public sealed record InstalledApp(string Name, string? Version, string? Publisher, string? InstallPath, string Source, DateTime? LastUsedUtc = null);
public enum CompareStatus { InstalledOk, InstalledOld, Missing, UnknownSource }
public enum Importance { Important, Normal, Ignorable }
public sealed record AppCompare(InstalledApp Old, InstalledApp? New, CompareStatus Status, Importance Level, string Reason, string? WingetId, string? RuleKey);
public sealed record FileItem(string SourcePath, string RelativePath, long Size, string Category, string? RuleKey, string TargetHint);
public sealed record TransferReport(int Ok, int Skipped, List<string> Failed, long Bytes, List<string> Mappings);
public sealed record DriveInfo2(string Root, long FreeBytes, bool IsSystem);

public static class NameNorm
{
    public static string Norm(string s)
    {
        s = s.ToLowerInvariant();
        foreach (var w in new[]{"(x64)","(x86)","64-bit","32-bit","version","版","®","™"}) s = s.Replace(w,"");
        return new string(s.Where(c => char.IsLetterOrDigit(c) || c > 127).ToArray()).Trim();
    }
    public static int CompareVersion(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return 0;
        var pa = a.Split('.', '-', ' ', '_').Select(x => int.TryParse(new string(x.TakeWhile(char.IsDigit).ToArray()), out var n) ? n : 0).ToArray();
        var pb = b.Split('.', '-', ' ', '_').Select(x => int.TryParse(new string(x.TakeWhile(char.IsDigit).ToArray()), out var n) ? n : 0).ToArray();
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            int x = i < pa.Length ? pa[i] : 0, y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x.CompareTo(y);
        }
        return 0;
    }
}
