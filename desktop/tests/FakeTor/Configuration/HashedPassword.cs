using System.Security.Cryptography;

namespace FakeTor.Configuration;

/// <summary>A line of HashedControlPassword: "16:" and in hex eight bytes salt, one byte for the length and a SHA-1.</summary>
internal sealed record HashedPassword(byte[] Salt, byte Length, byte[] Hash)
{
    private const int SaltSize = 8;
    private const int Size = SaltSize + 1 + SHA1.HashSizeInBytes;

    public static HashedPassword Read(string text)
    {
        if (text.StartsWith("16:", StringComparison.Ordinal) && text.Length == 3 + 2 * Size && text[3..].All(char.IsAsciiHexDigit))
        {
            byte[] bytes = Convert.FromHexString(text[3..]);
            return new(bytes[..SaltSize], bytes[SaltSize], bytes[(SaltSize + 1)..]);
        }
        throw new RefusedException(Refusal.BadValue, "Bad HashedControlPassword: wrong length or bad encoding");
    }

    public bool Fits(byte[] password)
    {
        byte[] piece = [.. Salt, .. password];
        int left = (16 + (Length & 15)) << ((Length >> 4) + 6);
#pragma warning disable CA5350 // Tor stores passwords this way (RFC 2440).
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
#pragma warning restore CA5350
        for (; left > 0; left -= piece.Length)
            hash.AppendData(piece, 0, Math.Min(left, piece.Length));
        return hash.GetHashAndReset().AsSpan().SequenceEqual(Hash);
    }
}
