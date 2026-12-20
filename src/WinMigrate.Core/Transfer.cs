using System.Text.Json;

namespace WinMigrate.Core;

public sealed record ManifestEntry(string SourcePath, string Category, string? RuleKey, long Size, string Sha256);
public sealed record Manifest(string OldProfile, List<InstalledApp> Apps, List<ManifestEntry> Files);

public static class Transfer
{
    public const int ChunkSize = 256 * 1024;

    public static Manifest BuildManifest(string oldProfile, List<InstalledApp> apps, List<FileItem> files)
    {
        var entries = files.GroupBy(f => f.SourcePath).Select(g => g.First()).Select(f => new ManifestEntry(
            f.SourcePath, f.Category, f.RuleKey, f.Size,
            f.Size >= 0 && File.Exists(f.SourcePath) ? FrameCrypto.Sha256File(f.SourcePath) : "")).ToList();
        return new Manifest(oldProfile, apps, entries);
    }

    /// Sender side: send manifest, wait receiver plan, stream needed chunks. Returns report.
    public static async Task<TransferReport> SendAsync(Peer peer, Manifest manifest, Action<string>? log = null, CancellationToken ct = default)
    {
        await peer.WriteJsonAsync(new { type = "manifest", manifest }, ct);
        var plan = await peer.ReadJsonAsync(ct);
        var need = plan.RootElement.GetProperty("need").EnumerateArray()
            .Select(e => (Path: e.GetProperty("path").GetString()!, Offset: e.GetProperty("offset").GetInt64())).ToList();
        int skipped = plan.RootElement.GetProperty("skipped").GetInt32();
        long bytes = 0; var failed = new List<string>();
        foreach (var (path, offset) in need)
        {
            try
            {
                if (offset < 0) { await peer.WriteJsonAsync(new { type = "mkdir", path }, ct); continue; } // empty dir
                await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                fs.Seek(offset, SeekOrigin.Begin);
                var buf = new byte[ChunkSize];
                int r;
                while ((r = await fs.ReadAsync(buf, ct)) > 0)
                {
                    await peer.WriteJsonAsync(new { type = "chunk", path, offset = fs.Position - r, data = Convert.ToBase64String(buf, 0, r) }, ct);
                    bytes += r;
                    var ack = await peer.ReadJsonAsync(ct);
                    if (ack.RootElement.GetProperty("type").GetString() == "retry")
                    {
                        // receiver detected corruption: resend this chunk once
                        await peer.WriteJsonAsync(new { type = "chunk", path, offset = fs.Position - r, data = Convert.ToBase64String(buf, 0, r) }, ct);
                        await peer.ReadJsonAsync(ct);
                    }
                }
                await peer.WriteJsonAsync(new { type = "filedone", path }, ct);
                var done = await peer.ReadJsonAsync(ct);
                if (done.RootElement.GetProperty("ok").GetBoolean() != true)
                    failed.Add(path + ": " + done.RootElement.GetProperty("error").GetString());
                log?.Invoke($"已传 {path}");
            }
            catch (Exception ex) { failed.Add($"{path}: {ex.Message}"); }
        }
        await peer.WriteJsonAsync(new { type = "alldone" }, ct);
        return new TransferReport(need.Count - failed.Count, skipped, failed, bytes, []);
    }

    /// Receiver side: plan (skip duplicates, resume offsets), receive, verify, conflict-backup, rename.
    public static async Task<TransferReport> ReceiveAsync(Peer peer, string newProfile, IReadOnlyList<DriveInfo2> drives,
        Func<Manifest, Task<bool>>? approve = null, Action<string>? log = null, CancellationToken ct = default)
    {
        var msg = await peer.ReadJsonAsync(ct);
        var manifest = msg.RootElement.GetProperty("manifest").Deserialize<Manifest>()!;
        if (approve != null && !await approve(manifest))
        {
            await peer.WriteJsonAsync(new { type = "plan", need = Array.Empty<object>(), skipped = manifest.Files.Count }, ct);
            return new TransferReport(0, manifest.Files.Count, ["用户取消"], 0, []);
        }
        long needed = manifest.Files.Where(f => f.Size > 0).Sum(f => f.Size);
        if (!PathMapper.CheckSpace(needed, drives, out var spaceMsg))
        {
            await peer.WriteJsonAsync(new { type = "plan", need = Array.Empty<object>(), skipped = 0 }, ct);
            return new TransferReport(0, 0, [spaceMsg], 0, []);
        }

        var need = new List<object>(); int skipped = 0;
        var targets = new Dictionary<string, string>();
        var mappings = new List<string>();
        foreach (var f in manifest.Files)
        {
            var (target, mapping) = PathMapper.Map(f.SourcePath, manifest.OldProfile, newProfile, drives);
            targets[f.SourcePath] = target;
            if (mapping != null) mappings.Add(mapping);
            if (f.Size < 0) { need.Add(new { path = f.SourcePath, offset = -1L }); continue; }
            if (File.Exists(target) && new FileInfo(target).Length == f.Size && FrameCrypto.Sha256File(target) == f.Sha256)
            { skipped++; continue; } // duplicate skip
            var part = target + ".winmigrate-part";
            long offset = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (offset > f.Size) { File.Delete(part); offset = 0; }
            need.Add(new { path = f.SourcePath, offset });
        }
        await peer.WriteJsonAsync(new { type = "plan", need, skipped }, ct);

        int ok = 0; long bytes = 0; var failed = new List<string>();
        var byPath = manifest.Files.ToDictionary(f => f.SourcePath);
        while (true)
        {
            var m = await peer.ReadJsonAsync(ct);
            var type = m.RootElement.GetProperty("type").GetString();
            if (type == "alldone") break;
            if (type == "mkdir")
            {
                var p = m.RootElement.GetProperty("path").GetString()!;
                Directory.CreateDirectory(targets[p]); ok++; continue;
            }
            if (type == "chunk")
            {
                var p = m.RootElement.GetProperty("path").GetString()!;
                var data = Convert.FromBase64String(m.RootElement.GetProperty("data").GetString()!);
                var part = targets[p] + ".winmigrate-part";
                Directory.CreateDirectory(Path.GetDirectoryName(part)!);
                await using (var fs = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None))
                {
                    fs.Seek(m.RootElement.GetProperty("offset").GetInt64(), SeekOrigin.Begin);
                    await fs.WriteAsync(data, ct);
                }
                bytes += data.Length;
                await peer.WriteJsonAsync(new { type = "ack" }, ct);
                continue;
            }
            if (type == "filedone")
            {
                var p = m.RootElement.GetProperty("path").GetString()!;
                var entry = byPath[p]; var target = targets[p]; var part = target + ".winmigrate-part";
                try
                {
                    if (entry.Size == 0) { Directory.CreateDirectory(Path.GetDirectoryName(target)!); await File.WriteAllBytesAsync(target, [], ct); }
                    else
                    {
                        var hash = FrameCrypto.Sha256File(part);
                        if (hash != entry.Sha256) throw new InvalidDataException($"校验失败 sha256 不符");
                        if (File.Exists(target))
                        {
                            var bak = target + ".bak-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                            File.Move(target, bak); log?.Invoke($"冲突备份 {target} -> {bak}");
                        }
                        File.Move(part, target);
                    }
                    ok++;
                    await peer.WriteJsonAsync(new { type = "doneresult", ok = true, error = "" }, ct);
                }
                catch (Exception ex)
                {
                    failed.Add($"{p}: {ex.Message}");
                    await peer.WriteJsonAsync(new { type = "doneresult", ok = false, error = ex.Message }, ct);
                }
            }
        }
        return new TransferReport(ok, skipped, failed, bytes, mappings);
    }
}
