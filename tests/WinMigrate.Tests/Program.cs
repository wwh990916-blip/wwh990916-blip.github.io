using WinMigrate.Core;

int pass = 0, fail = 0;
void Check(string name, bool cond, string evidence = "")
{
    Console.WriteLine($"{(cond ? "PASS" : "FAIL")} {name} {evidence}");
    if (cond) pass++; else fail++;
}

var root = Path.Combine(Path.GetTempPath(), "winmigrate-test-" + Guid.NewGuid().ToString("N")[..8]);
var oldProfile = Path.Combine(root, "old", "Users", "wang");
var newProfile = Path.Combine(root, "new", "Users", "wang2");
Directory.CreateDirectory(oldProfile); Directory.CreateDirectory(newProfile);

// fake data: wechat structure, docs, chinese long path, special chars, empty file/dir, big file
void Write(string rel, byte[] data)
{
    var p = Path.Combine(oldProfile, rel);
    Directory.CreateDirectory(Path.GetDirectoryName(p)!);
    File.WriteAllBytes(p, data);
}
Write(@"Documents/WeChat Files/wxid_test/Msg/聊天记录.db", Enumerable.Range(0, 5000).Select(i => (byte)(i % 251)).ToArray());
Write(@"Documents/WeChat Files/wxid_test/File/照片 2026.jpg", new byte[12345]);
Write("Desktop/工作 文档 (终版) #1.docx", "hello 文档"u8.ToArray());
Write("Documents/空文件.txt", []);
Directory.CreateDirectory(Path.Combine(oldProfile, "Documents/空目录"));
Write("Downloads/big.bin", new byte[3 * 1024 * 1024 + 777]);
Write("AppData/Local/Google/Chrome/User Data/Default/Bookmarks", "{\"roots\":{}}"u8.ToArray());
Write("AppData/Local/Google/Chrome/User Data/Default/Cache/junk.bin", new byte[999]); // cache must skip
var longRel = "Documents/" + string.Join("/", Enumerable.Repeat("中文长目录名称测试", 8)) + "/深层文件.txt";
Write(longRel, "deep"u8.ToArray());

// 1 compare + classify
var oldApps = new List<InstalledApp> {
    new("微信","4.0.0","Tencent",null,"registry",DateTime.UtcNow.AddDays(-1)),
    new("飞书","7.0","ByteDance",null,"registry"),
    new("Microsoft Visual C++ 2015-2022 Redistributable","14.0","Microsoft",null,"registry"),
    new("7-Zip","23.0","Igor",null,"registry"),
    new("神秘软件","1.0",null,null,"unknown"),
    new("Google Chrome","130.0","Google",null,"registry"),
};
var newApps = new List<InstalledApp> { new("Google Chrome","129.0","Google",null,"registry") };
var cmp = Compare.CompareApps(oldApps, newApps);
Check("比对-微信未装重要", cmp[0].Status == CompareStatus.Missing && cmp[0].Level == Importance.Important, cmp[0].Reason);
Check("比对-运行库可忽略", cmp[2].Level == Importance.Ignorable, cmp[2].Reason);
Check("比对-未知来源", cmp[4].Status == CompareStatus.UnknownSource);
Check("比对-Chrome版本旧", cmp[5].Status == CompareStatus.InstalledOld);

// 2 scanner + cache skip + blacklist
var files = Scanner.ScanDocuments(oldProfile).Concat(Scanner.ScanAppData(oldProfile)).ToList();
Check("扫描-含微信数据", files.Any(f => f.RuleKey == "wechat"));
Check("扫描-跳过Cache", !files.Any(f => f.SourcePath.Contains("Cache")));
Check("扫描-黑名单", Scanner.IsBlacklisted(@"C:\Windows\System32\a.dll") && Scanner.IsBlacklisted(@"C:\Program Files\X\a.exe"));

// 3 path mapper
var drives = new List<DriveInfo2> { new(@"C:\", 10_000_000_000, true), new(@"D:\", 50_000_000_000, false) };
var (t1, _) = PathMapper.Map(Path.Combine(oldProfile, "Desktop/a.txt"), oldProfile, newProfile, drives);
Check("路径-用户目录映射", t1.StartsWith(newProfile), t1);
var (t2, m2) = PathMapper.Map(@"E:\Work\项目\a.txt", oldProfile, newProfile, drives);
Check("路径-无原盘存最大非C盘", t2.StartsWith(@"D:\") && m2 != null, t2);
Check("空间预检拦截", !PathMapper.CheckSpace(999_000_000_000, drives, out var sm), sm);
Check("默认安装目录非C盘", PathMapper.DefaultInstallDir(drives, "微信").StartsWith(@"D:\"));

// 4 crypto
var crypto = new FrameCrypto("123456", new byte[16]);
Check("AES-GCM加解密", crypto.Decrypt(crypto.Encrypt("聊天记录"u8.ToArray())).SequenceEqual("聊天记录"u8.ToArray()));

// 5 full transfer loopback (normal flow + empty + chinese + big)
async Task<(TransferReport Send, TransferReport Recv)> RunTransfer(List<FileItem> items, string recvProfile, List<DriveInfo2> drv)
{
    var manifest = Transfer.BuildManifest(oldProfile, oldApps, items);
    var listen = Peer.ListenOnceAsync(19877, "123456", "B机");
    await Task.Delay(200);
    var sendPeer = await Peer.ConnectAsync("127.0.0.1", 19877, "123456", "A机");
    var recvPeer = await listen;
    var recvTask = Transfer.ReceiveAsync(recvPeer, recvProfile, drv, log: Console.WriteLine); _ = recvTask.ContinueWith(t => { if (t.IsFaulted) Console.WriteLine("RECV FAULT " + t.Exception); });
    var sendReport = await Transfer.SendAsync(sendPeer, manifest, Console.WriteLine);
    var recvReport = await recvTask;
    sendPeer.Dispose(); recvPeer.Dispose();
    return (sendReport, recvReport);
}
var (s1, r1) = await RunTransfer(files, newProfile, drives);
Check("全流程-无失败", r1.Failed.Count == 0 && s1.Failed.Count == 0, string.Join(";", r1.Failed));
var wechatTarget = Path.Combine(newProfile, "Documents/WeChat Files/wxid_test/Msg/聊天记录.db");
Check("全流程-微信记录完整哈希", File.Exists(wechatTarget) &&
    FrameCrypto.Sha256File(wechatTarget) == FrameCrypto.Sha256File(Path.Combine(oldProfile, "Documents/WeChat Files/wxid_test/Msg/聊天记录.db")));
Check("全流程-空文件", File.Exists(Path.Combine(newProfile, "Documents/空文件.txt")) && new FileInfo(Path.Combine(newProfile, "Documents/空文件.txt")).Length == 0);
Check("全流程-空目录", Directory.Exists(Path.Combine(newProfile, "Documents/空目录")));
Check("全流程-中文长路径", File.Exists(Path.Combine(newProfile, longRel)));
Check("全流程-大文件", new FileInfo(Path.Combine(newProfile, "Downloads/big.bin")).Length == 3 * 1024 * 1024 + 777);

// 6 duplicate skip (run again)
var (_, r2) = await RunTransfer(files, newProfile, drives);
Check("重复文件跳过", r2.Skipped >= 7, $"skipped={r2.Skipped}");

// 7 conflict backup
File.WriteAllText(Path.Combine(newProfile, "Desktop/工作 文档 (终版) #1.docx"), "新机原有内容");
var conflictItem = files.Where(f => f.SourcePath.Contains("工作 文档")).ToList();
var (_, r3) = await RunTransfer(conflictItem, newProfile, drives);
Check("冲突备份", Directory.GetFiles(Path.Combine(newProfile, "Desktop"), "*.bak-*").Length >= 1 && r3.Failed.Count == 0);

// 8 resume: pre-create .part with first 1MB of big.bin, transfer only it
var bigItem = files.Where(f => f.SourcePath.EndsWith("big.bin")).ToList();
var bigTarget = Path.Combine(newProfile, "Downloads/big.bin");
File.Delete(bigTarget);
var partData = File.ReadAllBytes(Path.Combine(oldProfile, "Downloads/big.bin"))[..(1024 * 1024)];
File.WriteAllBytes(bigTarget + ".winmigrate-part", partData);
var (s4, r4) = await RunTransfer(bigItem, newProfile, drives);
Check("断点续传", r4.Failed.Count == 0 && FrameCrypto.Sha256File(bigTarget) == FrameCrypto.Sha256File(Path.Combine(oldProfile, "Downloads/big.bin")),
    $"sentBytes={s4.Bytes} full={3 * 1024 * 1024 + 777}");
Check("续传只传剩余", s4.Bytes < 3 * 1024 * 1024, $"sent={s4.Bytes}");

// 9 space precheck in receive
var tinyDrives = new List<DriveInfo2> { new(@"C:\", 1000, true) };
var (_, r5) = await RunTransfer(bigItem, Path.Combine(root, "new2"), tinyDrives);
Check("空间不足预检拦截", r5.Failed.Any(f => f.Contains("空间不足")), string.Join(";", r5.Failed));

// 10 winget failure doesn't block
var installApps = cmp.Where(c => c.Status == CompareStatus.Missing).ToList();
var results = await Winget.InstallManyAsync(installApps, drives, runner: (f, a) =>
    Task.FromResult(a.Contains("WeChat") ? (1, "error") : (0, "ok")));
Check("软件装失败不卡整体", results.Count == installApps.Count && results.Any(r => !r.Ok) && results.Any(r => r.Ok),
    string.Join(";", results.Select(r => $"{r.App}:{(r.Ok ? "ok" : "fail")}")));
Check("winget参数含location", Winget.BuildInstallArgs("Tencent.WeChat", @"D:\Program Files\微信").Contains("--location"));

// 11 pending record (未装留旧机后补迁清单)
var pending = new PendingRecord { NotMigratedApps = ["飞书"] };
var pendingPath = Path.Combine(root, "pending.json");
pending.Save(pendingPath);
Check("后悔机制清单", PendingRecord.Load(pendingPath).NotMigratedApps.Contains("飞书"));

Console.WriteLine($"== {pass} passed, {fail} failed ==");
return fail;
