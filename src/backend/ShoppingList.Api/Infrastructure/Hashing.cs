using System.Security.Cryptography;
using System.Text;

namespace ShoppingList.Api.Infrastructure;

public static class Hashing
{
    /// <summary>Lower-case hex SHA-256. Used for deterministic, non-reversible lookup keys.</summary>
    public static string Sha256Hex(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    public static string EmailHash(string email) => Sha256Hex("email:" + NormalizeEmail(email));

    /// <summary>Cryptographically secure URL-safe random token.</summary>
    public static string RandomToken(int bytes = 32) => Base64Url(RandomNumberGenerator.GetBytes(bytes));

    public static string Base64Url(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static bool FixedTimeEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));
}
