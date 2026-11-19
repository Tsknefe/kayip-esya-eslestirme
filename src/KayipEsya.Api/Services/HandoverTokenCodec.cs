using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace KayipEsya.Api.Services;

/// <summary>
/// Cryptographically random, opaque, single-purpose handover challenge.
/// The plaintext is shown once to an authorized claimant; only its hash is
/// eligible for persistence. Code possession never proves ownership on its own.
/// Database-level one-time consumption and current-role authorization are
/// separate requirements and are NOT implemented by this codec.
/// </summary>
public static partial class HandoverTokenCodec
{
    public const int TokenBytes = 32;
    public const int MaxAgeMinutes = 10;

    [GeneratedRegex("^[A-Za-z0-9_-]{43}$", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    public static string Generate()
    {
        Span<byte> bytes = stackalloc byte[TokenBytes];
        RandomNumberGenerator.Fill(bytes);
        return Encode(bytes);
    }

    private static string Encode(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    public static string Hash(string code)
    {
        if (!IsWellFormed(code))
            throw new ArgumentException("Invalid handover code.", nameof(code));

        return Convert.ToHexString(
            SHA256.HashData(Encoding.ASCII.GetBytes(code)));
    }

    public static bool Verify(string? suppliedCode, string? storedSha256)
    {
        if (!IsWellFormed(suppliedCode) ||
            storedSha256 is null || storedSha256.Length != 64)
            return false;

        // Convert.TryFromHexString is not available on this target framework.
        // A 64-character SHA-256 hex digest decodes to exactly 32 bytes.
        byte[] expected;
        try { expected = Convert.FromHexString(storedSha256); }
        catch (FormatException) { return false; }

        byte[] actual = SHA256.HashData(Encoding.ASCII.GetBytes(suppliedCode!));
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public static bool IsWellFormed(string? code)
    {
        if (code is null || !CodePattern().IsMatch(code))
            return false;

        // Reject noncanonical encodings; 32 random bytes encode to 43 chars.
        try
        {
            string padded = code.Replace('-', '+').Replace('_', '/') + "=";
            byte[] decoded = Convert.FromBase64String(padded);
            return decoded.Length == TokenBytes &&
                string.Equals(Encode(decoded), code, StringComparison.Ordinal);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static bool IsValidNow(DateTimeOffset createdAt, DateTimeOffset now) =>
        now >= createdAt && now < createdAt.AddMinutes(MaxAgeMinutes);
}
