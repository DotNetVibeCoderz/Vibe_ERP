using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace BagusErp.Kernel.Security;

/// <summary>Time-based one-time passwords (RFC 6238: SHA-1, 6 digits, 30 seconds), as authenticator apps expect.</summary>
public static class Totp
{
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    public const int StepSeconds = 30;

    public static string NewSecret() => Base32(RandomNumberGenerator.GetBytes(20));
    public static long Step(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds() / StepSeconds;

    public static string Code(string secret, long step)
    {
        Span<byte> counter = stackalloc byte[8], hash = stackalloc byte[20];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        HMACSHA1.HashData(FromBase32(secret), counter, hash);
        var value = BinaryPrimitives.ReadInt32BigEndian(hash[(hash[19] & 15)..]) & 0x7fffffff;
        return (value % 1_000_000).ToString("D6");
    }

    /// <summary>Returns the matched step, or null. A step at or before <paramref name="lastStep"/> is refused, so a code works once.</summary>
    public static long? Match(string secret, string code, long lastStep, DateTime utc)
    {
        var now = Step(utc);
        for (var s = now - 1; s <= now + 1; s++) // one step of clock difference either way
            if (s > lastStep && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, s)), Encoding.UTF8.GetBytes(code))) return s;
        return null;
    }

    public static string Uri(string secret, string account, string issuer = "Bagus ERP") =>
        $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(account)}?secret={secret}&issuer={System.Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits=6&period=30";

    public static string Base32(ReadOnlySpan<byte> data)
    {
        var s = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            for (bits += 8; bits >= 5; bits -= 5) s.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
            buffer &= (1 << bits) - 1;
        }
        if (bits > 0) s.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return s.ToString();
    }

    public static byte[] FromBase32(string text)
    {
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in text)
        {
            buffer = (buffer << 5) | Alphabet.IndexOf(c);
            if ((bits += 5) < 8) continue;
            bytes.Add((byte)(buffer >> (bits -= 8)));
            buffer &= (1 << bits) - 1;
        }
        return [.. bytes];
    }
}
