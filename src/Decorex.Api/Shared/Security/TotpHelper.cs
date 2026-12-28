using System.Security.Cryptography;

namespace Decorex.Api.Shared.Security;

/// <summary>
/// Dependency-free RFC 6238 TOTP (HMAC-SHA1, 6 digits, 30-second step) helper for optional account MFA.
/// </summary>
public static class TotpHelper
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string GenerateBase32Secret(int byteCount = 20)
    {
        var bytes = RandomNumberGenerator.GetBytes(byteCount);
        return ToBase32(bytes);
    }

    public static string BuildOtpAuthUri(string issuer, string accountEmail, string base32Secret)
    {
        var encIssuer = Uri.EscapeDataString(issuer);
        var encAccount = Uri.EscapeDataString(accountEmail);
        return $"otpauth://totp/{encIssuer}:{encAccount}?secret={base32Secret}&issuer={encIssuer}&algorithm=SHA1&digits=6&period=30";
    }

    public static string ComputeCode(string base32Secret, DateTimeOffset utcNow, long stepOffset = 0)
    {
        var secretBytes = FromBase32(base32Secret);
        var timestep = (utcNow.ToUnixTimeSeconds() / 30L) + stepOffset;
        var counter = BitConverter.GetBytes(timestep);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);

        using var hmac = new HMACSHA1(secretBytes);
        var hash = hmac.ComputeHash(counter);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24)
            | ((hash[offset + 1] & 0xFF) << 16)
            | ((hash[offset + 2] & 0xFF) << 8)
            | (hash[offset + 3] & 0xFF);
        var otp = binary % 1_000_000;
        return otp.ToString("D6");
    }

    public static bool VerifyCode(string base32Secret, string? code, DateTimeOffset? utcNow = null)
    {
        if (string.IsNullOrWhiteSpace(base32Secret) || string.IsNullOrWhiteSpace(code)) return false;
        var trimmed = code.Trim();
        if (trimmed.Length != 6) return false;
        var now = utcNow ?? DateTimeOffset.UtcNow;
        for (long offset = -1; offset <= 1; offset++)
        {
            var expected = ComputeCode(base32Secret, now, offset);
            if (CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.ASCII.GetBytes(expected),
                System.Text.Encoding.ASCII.GetBytes(trimmed)))
            {
                return true;
            }
        }
        return false;
    }

    private static string ToBase32(byte[] data)
    {
        var sb = new System.Text.StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bitsLeft = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                sb.Append(Base32Alphabet[(buffer >> (bitsLeft - 5)) & 31]);
                bitsLeft -= 5;
            }
        }
        if (bitsLeft > 0)
        {
            sb.Append(Base32Alphabet[(buffer << (5 - bitsLeft)) & 31]);
        }
        return sb.ToString();
    }

    private static byte[] FromBase32(string base32)
    {
        var clean = base32.Trim().Replace("=", "").Replace(" ", "").ToUpperInvariant();
        var output = new List<byte>(clean.Length * 5 / 8);
        int buffer = 0, bitsLeft = 0;
        foreach (var c in clean)
        {
            var val = Base32Alphabet.IndexOf(c);
            if (val < 0) throw new FormatException("Invalid Base32 character.");
            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                output.Add((byte)((buffer >> (bitsLeft - 8)) & 0xFF));
                bitsLeft -= 8;
            }
        }
        return output.ToArray();
    }
}
