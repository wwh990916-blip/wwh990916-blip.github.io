using System.Security.Cryptography;
using System.Text;

namespace WinMigrate.Core;

/// AES-GCM frame encryption, key derived from 6-digit pairing code + session salt.
public sealed class FrameCrypto
{
    private readonly byte[] _key;
    public FrameCrypto(string pairingCode, byte[] salt)
    {
        _key = Rfc2898DeriveBytes.Pbkdf2(pairingCode, salt, 50_000, HashAlgorithmName.SHA256, 32);
    }
    public byte[] Encrypt(byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        var outb = new byte[12 + 16 + cipher.Length];
        nonce.CopyTo(outb, 0); tag.CopyTo(outb, 12); cipher.CopyTo(outb, 28);
        return outb;
    }
    public byte[] Decrypt(byte[] data)
    {
        var nonce = data[..12]; var tag = data[12..28]; var cipher = data[28..];
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }
    public static string Sha256Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    public static string Sha256File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }
}
