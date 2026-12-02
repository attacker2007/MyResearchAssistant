using System.Security.Cryptography;
using System.Text;

namespace MRA.Core.Security;

/// <summary>
/// Transparent cross-platform authenticated encryption (AES-256-GCM) for API keys and plugin secrets
/// stored in local SQLite. Existing plaintext values remain readable and upgrade transparently on save.
/// </summary>
public static class SecretProtector
{
    private const string Prefix = "enc2:";
    private static readonly Lazy<byte[]> MachineUserKey = new(DeriveKey);

    public static string Protect(string? plaintext)
    {
        if (string.IsNullOrWhiteSpace(plaintext)) return string.Empty;
        if (plaintext.StartsWith(Prefix, StringComparison.Ordinal)) return plaintext;

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[16];

        using var aes = new AesGcm(MachineUserKey.Value, 16);
        aes.Encrypt(nonce, plainBytes, cipher, tag);

        var combined = new byte[nonce.Length + tag.Length + cipher.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, nonce.Length);
        Buffer.BlockCopy(tag, 0, combined, nonce.Length, tag.Length);
        Buffer.BlockCopy(cipher, 0, combined, nonce.Length + tag.Length, cipher.Length);
        return Prefix + Convert.ToBase64String(combined);
    }

    public static string Unprotect(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored)) return string.Empty;
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal))
            return stored; // Transparent backward compatibility for pre-v2.8.1 plaintext rows

        try
        {
            var raw = Convert.FromBase64String(stored[Prefix.Length..]);
            if (raw.Length < 28) return string.Empty;

            var nonce = raw.AsSpan(0, 12);
            var tag = raw.AsSpan(12, 16);
            var cipher = raw.AsSpan(28);
            var plain = new byte[cipher.Length];

            using var aes = new AesGcm(MachineUserKey.Value, 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        catch
        {
            return string.Empty;
        }
    }

    public static bool IsSecretKeyName(string key) =>
        key.Contains("api_key", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("apikey", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("token", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("secret", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("creds", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("password", StringComparison.OrdinalIgnoreCase);

    private static byte[] DeriveKey()
    {
        // Scoped to OS user + machine + local app data path so copied DB files cannot be decrypted on another machine/user
        var material = $"{Environment.UserName}|{Environment.MachineName}|{Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)}|MRA.v2.SecretKey.v1";
        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }
}
