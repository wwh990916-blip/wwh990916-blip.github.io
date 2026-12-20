using System.Text.Json;
using WinMigrate.Core;

namespace WinMigrate.App;

public static class Cli
{
    public static bool IsCli(string[] args) => args.Any(a => a.StartsWith("--"));
    private static string? Get(string[] args, string key)
    {
        int i = Array.IndexOf(args, key);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
    private static bool Has(string[] args, string key) => args.Contains(key);

    public static async Task<int> RunAsync(string[] args)
    {
        var profile = Get(args, "--profile") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var code = Get(args, "--code") ?? "000000";
        var port = int.Parse(Get(args, "--port") ?? Discovery.TcpPort.ToString());

        if (Has(args, "--scan-apps"))
        {
            var apps = WindowsScan.ScanInstalledApps();
            Console.WriteLine(JsonSerializer.Serialize(apps, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        if (Has(args, "--make-test-data"))
        {
            TestData.Make(profile);
            Console.WriteLine("test data created at " + profile);
            return 0;
        }
        if (Has(args, "--receive"))
        {
            Console.WriteLine($"接收方等待连接 port={port} code={code}");
            using var peer = await Peer.ListenOnceAsync(port, code, Environment.MachineName);
            Console.WriteLine("已配对: " + peer.RemoteName);
            var drives = WindowsScan.GetDrives();
            if (drives.Count == 0) drives = [new DriveInfo2(Path.GetPathRoot(profile) ?? "/", long.MaxValue / 4, true)];
            var report = await Transfer.ReceiveAsync(peer, profile, drives,
                approve: m => ReceiverFlow.ApproveAsync(m, profile, drives, Has(args, "--install-apps"), Console.WriteLine),
                log: Console.WriteLine);
            Console.WriteLine(JsonSerializer.Serialize(report));
            return report.Failed.Count == 0 ? 0 : 2;
        }
        if (Has(args, "--send"))
        {
            var host = Get(args, "--host") ?? throw new ArgumentException("--host required");
            var apps = WindowsScan.ScanInstalledApps();
            var appsFile = Get(args, "--apps-file");
            if (appsFile != null) apps = JsonSerializer.Deserialize<List<InstalledApp>>(File.ReadAllText(appsFile)) ?? [];
            var only = Get(args, "--only-apps")?.Split(',', StringSplitOptions.RemoveEmptyEntries);
            var files = Scanner.ScanAppData(profile, only);
            if (!Has(args, "--no-docs")) files.AddRange(Scanner.ScanDocuments(profile));
            var extra = Get(args, "--extra-folder");
            if (extra != null) files.AddRange(Scanner.ScanExtraFolder(extra));
            Console.WriteLine($"扫描: 软件{apps.Count} 文件{files.Count}");
            var manifest = Transfer.BuildManifest(profile, apps, files);
            using var peer = await Peer.ConnectAsync(host, port, code, Environment.MachineName);
            Console.WriteLine("已配对: " + peer.RemoteName);
            var report = await Transfer.SendAsync(peer, manifest, Console.WriteLine);
            Console.WriteLine(JsonSerializer.Serialize(report));
            return report.Failed.Count == 0 ? 0 : 2;
        }
        Console.WriteLine("用法: --send --host IP --code 123456 [--profile 路径] [--no-docs] [--only-apps wechat,chrome]");
        Console.WriteLine("      --receive --code 123456 [--profile 路径] [--port 48621]");
        Console.WriteLine("      --scan-apps | --make-test-data --profile 路径");
        return 1;
    }
}

public static class TestData
{
    public static void Make(string profile)
    {
        void W(string rel, byte[] data)
        {
            var p = Path.Combine(profile, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllBytes(p, data);
        }
        W("Documents/WeChat Files/wxid_test/Msg/聊天记录.db", Enumerable.Range(0, 20000).Select(i => (byte)(i % 251)).ToArray());
        W("Documents/WeChat Files/wxid_test/File/照片.jpg", new byte[54321]);
        W("Desktop/工作文档.docx", "旧记录文档内容"u8.ToArray());
        W("Documents/空文件.txt", []);
        Directory.CreateDirectory(Path.Combine(profile, "Documents", "空目录"));
        W("Downloads/big.bin", new byte[2 * 1024 * 1024 + 123]);
        W("AppData/Local/Google/Chrome/User Data/Default/Bookmarks", "{\"roots\":{\"bookmark_bar\":{\"children\":[{\"name\":\"旧书签\",\"type\":\"url\",\"url\":\"https://example.com\"}]}}}"u8.ToArray());
        W("AppData/Roaming/Code/User/settings.json", "{\"editor.fontSize\":14}"u8.ToArray());
    }
}
