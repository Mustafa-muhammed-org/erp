using System.Security.Cryptography;
using System.Text;

namespace ERP.Warehouse.Api.Services;

public static class PasswordHasher
{
    private const int SaltSize = 16;
    private const int SubkeySize = 32;
    private const int Iterations = 100_000;

    public static string Hash(string password)
    {
        if (string.IsNullOrEmpty(password)) return string.Empty;

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var subkey = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            SubkeySize);

        // ASP.NET Core Identity v3 format: 0x01 | prf (1 = SHA256) | iterCount | saltLength | salt | subkey
        var outputBytes = new byte[13 + SaltSize + SubkeySize];
        outputBytes[0] = 0x01;
        WriteNetworkByteOrder(outputBytes, 1, 1);
        WriteNetworkByteOrder(outputBytes, 5, (uint)Iterations);
        WriteNetworkByteOrder(outputBytes, 9, (uint)SaltSize);
        Buffer.BlockCopy(salt, 0, outputBytes, 13, SaltSize);
        Buffer.BlockCopy(subkey, 0, outputBytes, 13 + SaltSize, SubkeySize);

        return Convert.ToBase64String(outputBytes);
    }

    public static bool NeedsRehash(string? storedHash) =>
        string.IsNullOrEmpty(storedHash) || !storedHash.StartsWith("AQAAAA", StringComparison.Ordinal);

    public static bool Verify(string password, string storedHash)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(storedHash))
            return false;

        // 1. ASP.NET Core Identity PBKDF2 v2/v3 verification (AQAAAA...)
        if (storedHash.StartsWith("AQAAAA", StringComparison.Ordinal) && VerifyAspNetIdentityPbkdf2(password, storedHash))
            return true;

        // 2. Legacy SHA-256 check (rehashed to PBKDF2 on login)
        using var sha256 = SHA256.Create();
        var legacyHash = Convert.ToHexString(sha256.ComputeHash(Encoding.UTF8.GetBytes(password))).ToLowerInvariant();
        if (string.Equals(legacyHash, storedHash, StringComparison.OrdinalIgnoreCase))
            return true;

        return false;
    }

    private static void WriteNetworkByteOrder(byte[] buffer, int offset, uint value)
    {
        buffer[offset + 0] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)(value >> 0);
    }

    private static bool VerifyAspNetIdentityPbkdf2(string password, string storedHash)
    {
        try
        {
            var decoded = Convert.FromBase64String(storedHash);
            if (decoded.Length == 0) return false;

            // Format v3: 0x01 | prf (4B) | iterCount (4B) | saltLength (4B) | salt | subkey
            if (decoded[0] == 0x01 && decoded.Length >= 13)
            {
                uint prf = ReadNetworkByteOrder(decoded, 1);
                int iterCount = (int)ReadNetworkByteOrder(decoded, 5);
                int saltLength = (int)ReadNetworkByteOrder(decoded, 9);

                if (saltLength < 16 || iterCount <= 0 || 13 + saltLength > decoded.Length)
                    return false;

                int subkeyLength = decoded.Length - 13 - saltLength;
                if (subkeyLength < 16)
                    return false;

                var hashAlg = prf switch
                {
                    0 => HashAlgorithmName.SHA1,
                    1 => HashAlgorithmName.SHA256,
                    2 => HashAlgorithmName.SHA512,
                    _ => default
                };
                if (hashAlg == default) return false;

                var salt = decoded.AsSpan(13, saltLength);
                var expectedSubkey = decoded.AsSpan(13 + saltLength, subkeyLength);
                var actualSubkey = Rfc2898DeriveBytes.Pbkdf2(
                    Encoding.UTF8.GetBytes(password),
                    salt,
                    iterCount,
                    hashAlg,
                    subkeyLength);

                return CryptographicOperations.FixedTimeEquals(actualSubkey, expectedSubkey);
            }

            // Format v2: 0x00 | salt (16B) | subkey (32B), 1000 iterations HMAC-SHA1
            if (decoded[0] == 0x00 && decoded.Length == 49)
            {
                var salt = decoded.AsSpan(1, 16);
                var expectedSubkey = decoded.AsSpan(17, 32);
                var actualSubkey = Rfc2898DeriveBytes.Pbkdf2(
                    Encoding.UTF8.GetBytes(password),
                    salt,
                    1000,
                    HashAlgorithmName.SHA1,
                    32);

                return CryptographicOperations.FixedTimeEquals(actualSubkey, expectedSubkey);
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static uint ReadNetworkByteOrder(byte[] buffer, int offset)
    {
        return ((uint)buffer[offset] << 24)
             | ((uint)buffer[offset + 1] << 16)
             | ((uint)buffer[offset + 2] << 8)
             | buffer[offset + 3];
    }
}
