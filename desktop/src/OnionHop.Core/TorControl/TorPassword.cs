using System.Security.Cryptography;
using System.Text;

namespace OnionHop.Core.TorControl;

/// <summary>
/// The password of one control port, new for every start. Tor gets only its hash. A cookie file would be found by every
/// program of the user.
/// </summary>
internal sealed class TorPassword
{
    /// <summary>How often the password is hashed, in the form that Tor reads: 65536 bytes.</summary>
    private const byte Count = 0x60;

    public string Text { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>The iterated and salted form of RFC 2440, as "tor --hash-password" prints it.</summary>
    public string Hash()
    {
        byte[] salt = RandomNumberGenerator.GetBytes(8);
        byte[] block = [.. salt, .. Encoding.ASCII.GetBytes(Text)];
#pragma warning disable CA5350 // The format is Tor's. The password is random and lives as long as this Tor.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
#pragma warning restore CA5350
        for (var left = (16 + (Count & 15)) << ((Count >> 4) + 6); left > 0; left -= block.Length) hash.AppendData(block, 0, Math.Min(left, block.Length));
        return $"16:{Convert.ToHexString(salt)}{Count:X2}{Convert.ToHexString(hash.GetHashAndReset())}";
    }
}
