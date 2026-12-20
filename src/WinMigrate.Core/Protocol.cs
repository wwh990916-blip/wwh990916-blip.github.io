using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace WinMigrate.Core;

/// Length-prefixed encrypted JSON frames over TCP. First frame: plaintext hello with salt.
public sealed class Peer : IDisposable
{
    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;
    private FrameCrypto? _crypto;
    public string RemoteName { get; private set; } = "";
    private Peer(TcpClient tcp) { _tcp = tcp; _stream = tcp.GetStream(); }

    public static async Task<Peer> ListenOnceAsync(int port, string pairingCode, string myName, CancellationToken ct = default)
    {
        var listener = new TcpListener(IPAddress.Any, port);
        listener.Start();
        try
        {            var tcp = await listener.AcceptTcpClientAsync(ct);
            var peer = new Peer(tcp);
            var salt = System.Security.Cryptography.RandomNumberGenerator.GetBytes(16);
            await peer.WriteRawAsync(JsonSerializer.Serialize(new { type = "hello", salt = Convert.ToBase64String(salt), name = myName }), ct);
            peer._crypto = new FrameCrypto(pairingCode, salt);
            var hello = await peer.ReadJsonAsync(ct);
            peer.RemoteName = hello.RootElement.GetProperty("name").GetString() ?? "";
            return peer;
        }
        catch (Exception ex) { Console.Error.WriteLine("ListenOnce error: " + ex); throw; }
        finally { listener.Stop(); }
    }

    public static async Task<Peer> ConnectAsync(string host, int port, string pairingCode, string myName, CancellationToken ct = default)
    {
        var tcp = new TcpClient(AddressFamily.InterNetwork);
        await tcp.ConnectAsync(host, port, ct);
        var peer = new Peer(tcp);
        var hello = await peer.ReadRawJsonAsync(ct);
        var salt = Convert.FromBase64String(hello.RootElement.GetProperty("salt").GetString()!);
        peer.RemoteName = hello.RootElement.GetProperty("name").GetString() ?? "";
        peer._crypto = new FrameCrypto(pairingCode, salt);
        await peer.WriteJsonAsync(new { type = "hello", name = myName }, ct);
        return peer;
    }

    private async Task WriteRawAsync(string json, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var len = BitConverter.GetBytes(bytes.Length);
        await _stream.WriteAsync(len, ct); await _stream.WriteAsync(bytes, ct); await _stream.FlushAsync(ct);
    }
    private async Task<JsonDocument> ReadRawJsonAsync(CancellationToken ct)
    {
        var lenBuf = await ReadExactAsync(4, ct);
        int len = BitConverter.ToInt32(lenBuf);
        if (len <= 0 || len > 64 * 1024 * 1024) throw new InvalidDataException("bad frame length");
        var buf = await ReadExactAsync(len, ct);
        return JsonDocument.Parse(buf);
    }
    public async Task WriteJsonAsync(object obj, CancellationToken ct = default)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(obj);
        var enc = _crypto!.Encrypt(plain);
        await _stream.WriteAsync(BitConverter.GetBytes(enc.Length), ct);
        await _stream.WriteAsync(enc, ct); await _stream.FlushAsync(ct);
    }
    public async Task<JsonDocument> ReadJsonAsync(CancellationToken ct = default)
    {
        var lenBuf = await ReadExactAsync(4, ct);
        int len = BitConverter.ToInt32(lenBuf);
        if (len <= 0 || len > 64 * 1024 * 1024) throw new InvalidDataException("bad frame length");
        var enc = await ReadExactAsync(len, ct);
        return JsonDocument.Parse(_crypto!.Decrypt(enc));
    }
    private async Task<byte[]> ReadExactAsync(int n, CancellationToken ct)
    {
        var buf = new byte[n]; int got = 0;
        while (got < n)
        {
            int r = await _stream.ReadAsync(buf.AsMemory(got, n - got), ct);
            if (r == 0) throw new EndOfStreamException("peer closed");
            got += r;
        }
        return buf;
    }
    public void Dispose() { _stream.Dispose(); _tcp.Dispose(); }
}

public static class Discovery
{
    public const int UdpPort = 48620;
    public const int TcpPort = 48621;
    public static async Task BroadcastAsync(string name, CancellationToken ct = default)
    {
        using var udp = new UdpClient { EnableBroadcast = true };
        var msg = Encoding.UTF8.GetBytes($"WINMIGRATE|{name}|{TcpPort}");
        while (!ct.IsCancellationRequested)
        {
            try { await udp.SendAsync(msg, new IPEndPoint(IPAddress.Broadcast, UdpPort), ct); } catch { }
            await Task.Delay(1000, ct);
        }
    }
    public static async Task<(string Name, string Host, int Port)?> ListenAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        using var udp = new UdpClient(UdpPort);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            var r = await udp.ReceiveAsync(cts.Token);
            var parts = Encoding.UTF8.GetString(r.Buffer).Split('|');
            if (parts.Length == 3 && parts[0] == "WINMIGRATE")
                return (parts[1], r.RemoteEndPoint.Address.ToString(), int.Parse(parts[2]));
        }
        catch (OperationCanceledException) { }
        return null;
    }
}
