using System.Security.Cryptography;
using System.Text;

namespace MMTerminal.Vault;

/// <summary>AES-256-GCM for secrets, PBKDF2-SHA256 for the master password check.</summary>
internal static class VaultCrypto
{
    public const int KeySize = 32;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int SaltSize = 16;

    // OWASP 2023+ recommendation for PBKDF2-HMAC-SHA256.
    public const int Pbkdf2Iterations = 600_000;

    public static byte[] NewKey() => RandomNumberGenerator.GetBytes(KeySize);

    /// <param name="context">Bound into the ciphertext (the credential id), so a blob cannot be moved to another entry.</param>
    public static string Encrypt(byte[] key, string plaintext, string context)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var data = Encoding.UTF8.GetBytes(plaintext);
        var cipher = new byte[data.Length];
        var tag = new byte[TagSize];
        using (var gcm = new AesGcm(key, TagSize))
            gcm.Encrypt(nonce, data, cipher, tag, Encoding.UTF8.GetBytes(context));
        CryptographicOperations.ZeroMemory(data);

        var blob = new byte[NonceSize + TagSize + cipher.Length];
        nonce.CopyTo(blob, 0);
        tag.CopyTo(blob, NonceSize);
        cipher.CopyTo(blob, NonceSize + TagSize);
        return Convert.ToBase64String(blob);
    }

    public static string Decrypt(byte[] key, string blob, string context)
    {
        var bytes = Convert.FromBase64String(blob);
        if (bytes.Length < NonceSize + TagSize) throw new CryptographicException("Blob inválido.");
        var nonce = bytes.AsSpan(0, NonceSize);
        var tag = bytes.AsSpan(NonceSize, TagSize);
        var cipher = bytes.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];
        using (var gcm = new AesGcm(key, TagSize))
            gcm.Decrypt(nonce, cipher, tag, plain, Encoding.UTF8.GetBytes(context));
        var text = Encoding.UTF8.GetString(plain);
        CryptographicOperations.ZeroMemory(plain);
        return text;
    }

    public static MasterPasswordHash HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256, KeySize);
        return new MasterPasswordHash
        {
            Salt = Convert.ToBase64String(salt),
            Iterations = Pbkdf2Iterations,
            Hash = Convert.ToBase64String(hash),
        };
    }

    public static bool Verify(string password, MasterPasswordHash stored)
    {
        var salt = Convert.FromBase64String(stored.Salt);
        var expected = Convert.FromBase64String(stored.Hash);
        var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, stored.Iterations, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

public sealed class MasterPasswordHash
{
    public string Salt { get; set; } = "";
    public int Iterations { get; set; }
    public string Hash { get; set; } = "";
}
