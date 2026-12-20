namespace WinMigrate.Core;

public sealed record AppRule(string Key, string Display, string[] NameKeys, string? WingetId, string[] DataPaths, string[] Processes, bool HasChatData, string Note);

public static class Rules
{
    // DataPaths use tokens: {USERPROFILE} {APPDATA} {LOCALAPPDATA} {DOCUMENTS}
    public static readonly AppRule[] All =
    [
        new("wechat","微信",["微信","wechat"],"Tencent.WeChat",[@"{DOCUMENTS}\WeChat Files",@"{APPDATA}\Tencent\WeChat"],["WeChat"],true,"聊天记录整目录迁移，迁前关闭微信"),
        new("feishu","飞书",["飞书","feishu","lark"],"ByteDance.Feishu",[@"{APPDATA}\LarkShell",@"{DOCUMENTS}\Feishu"],["Feishu","Lark"],true,"记录在云端登录即回，只迁本地文件"),
        new("dingtalk","钉钉",["钉钉","dingtalk"],"Alibaba.DingTalk",[@"{APPDATA}\DingTalk"],["DingTalk"],true,"聊天记录云端+本地缓存"),
        new("wxwork","企业微信",["企业微信","wxwork"],"Tencent.WeCom",[@"{DOCUMENTS}\WXWork",@"{APPDATA}\Tencent\WXWork"],["WXWork"],true,"聊天记录整目录迁移"),
        new("qq","QQ",["qq","腾讯qq"],"Tencent.QQ",[@"{DOCUMENTS}\Tencent Files",@"{APPDATA}\Tencent\QQ"],["QQ"],true,"聊天记录整目录迁移"),
        new("chrome","Chrome",["google chrome","chrome"],"Google.Chrome",[@"{LOCALAPPDATA}\Google\Chrome\User Data"],["chrome"],false,"密码 DPAPI 绑旧机，请开同步或导出"),
        new("edge","Edge",["microsoft edge","edge"],"Microsoft.Edge",[@"{LOCALAPPDATA}\Microsoft\Edge\User Data"],["msedge"],false,"密码 DPAPI 绑旧机，请开同步或导出"),
        new("firefox","Firefox",["firefox"],"Mozilla.Firefox",[@"{APPDATA}\Mozilla\Firefox\Profiles"],["firefox"],false,""),
        new("vscode","VS Code",["visual studio code","vscode"],"Microsoft.VisualStudioCode",[@"{APPDATA}\Code\User",@"{USERPROFILE}\.vscode"],["Code"],false,""),
        new("clash","Clash",["clash"],"ClashVergeRev.ClashVergeRev",[@"{APPDATA}\io.github.clash-verge-rev.clash-verge-rev",@"{APPDATA}\clash_win"],["Clash Verge","clash-verge"],false,"含节点配置，注意保密"),
        new("office","Microsoft Office",["microsoft office","office 365","microsoft 365"],null,[@"{APPDATA}\Microsoft\Office",@"{APPDATA}\Microsoft\Templates"],[],false,"需重新激活"),
        new("wps","WPS Office",["wps office","wps"],null,[@"{APPDATA}\Kingsoft\office6"],[],false,""),
        new("notepadpp","Notepad++",["notepad++"],"Notepad++.Notepad++",[@"{APPDATA}\Notepad++"],["notepad++"],false,""),
        new("7zip","7-Zip",["7-zip"],"7zip.7zip",[],[],false,""),
        new("git","Git",["git"],"Git.Git",[@"{USERPROFILE}\.gitconfig",@"{USERPROFILE}\.ssh"],[],false,".ssh 私钥注意保密"),
        new("everything","Everything",["everything"],"voidtools.Everything",[@"{APPDATA}\Everything"],["Everything"],false,""),
        new("sumatrapdf","SumatraPDF",["sumatrapdf"],"SumatraPDF.SumatraPDF",[@"{LOCALAPPDATA}\SumatraPDF"],["SumatraPDF"],false,""),
    ];

    public static AppRule? Match(string appName)
    {
        var n = NameNorm.Norm(appName);
        return All.FirstOrDefault(r => r.NameKeys.Any(k => n.Contains(NameNorm.Norm(k))));
    }

    private static readonly string[] CacheParts = ["cache","code cache","gpucache","shadercache","crashpad","temp","tmp","logs","log"];
    public static bool IsCachePath(string path)
    {
        var parts = path.Replace('\\','/').Split('/');
        return parts.Any(p => CacheParts.Contains(p.ToLowerInvariant()));
    }

    public static string Expand(string template, string userProfile)
    {
        var t = template.Replace('\\', Path.DirectorySeparatorChar);
        return t
            .Replace("{USERPROFILE}", userProfile)
            .Replace("{APPDATA}", Path.Combine(userProfile, "AppData", "Roaming"))
            .Replace("{LOCALAPPDATA}", Path.Combine(userProfile, "AppData", "Local"))
            .Replace("{DOCUMENTS}", Path.Combine(userProfile, "Documents"));
    }
}
