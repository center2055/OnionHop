using System.Collections.Immutable;
using System.Globalization;
using System.Net;

namespace OnionHop.Core.Relays;

/// <summary>A relay as Tor lists it. It has an address and no country yet.</summary>
internal sealed record ListedRelay(string Fingerprint, string Name, string Address, long Speed, bool CanBeExit, bool CanBeFirst)
{
    /// <summary>What Tor counts in when it talks about the speed of a relay.</summary>
    private const int Kilobyte = 1000;

    /// <summary>Reads the whole list. Relays that a user can choose neither as the exit nor as the first one are left out.</summary>
    /// <param name="list">The answer to "ns/all": for each relay a line that begins with r, and below it one for its flags and one for its speed.</param>
    public static ImmutableArray<ListedRelay> ReadAll(string list)
    {
        var relays = ImmutableArray.CreateBuilder<ListedRelay>();
        string[]? who = null;
        string[] flags = [];
        var speed = 0L;
        foreach (var line in list.Split('\n'))
        {
            if (line.StartsWith("r ", StringComparison.Ordinal))
            {
                Add();
                (who, flags, speed) = (line.Split(' '), [], 0);
            }
            else if (line.StartsWith("s ", StringComparison.Ordinal))
            {
                flags = line.Split(' ');
            }
            else if (line.StartsWith("w ", StringComparison.Ordinal))
            {
                speed = SpeedIn(line);
            }
        }

        Add();
        return relays.ToImmutable();

        void Add()
        {
            // r <name> <identity> <digest> <day> <time> <address> <port> <directory port>
            if (who is not [_, var name, var identity, _, _, _, var address, ..] || FingerprintOf(identity) is not { } fingerprint || !IPAddress.TryParse(address, out _)) return;
            var (canBeExit, canBeFirst) = (flags.Contains("Exit") && !flags.Contains("BadExit"), flags.Contains("Guard"));
            if (flags.Contains("Running") && flags.Contains("Valid") && (canBeExit || canBeFirst)) relays.Add(new ListedRelay(fingerprint, name, address, speed, canBeExit, canBeFirst));
        }
    }

    /// <param name="line">w Bandwidth=5200, sometimes with more words behind it.</param>
    private static long SpeedIn(string line)
    {
        const string key = "Bandwidth=";
        var word = line.Split(' ').FirstOrDefault(word => word.StartsWith(key, StringComparison.Ordinal), key);
        return long.TryParse(word.AsSpan(key.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var speed) && speed < long.MaxValue / Kilobyte ? speed * Kilobyte : 0;
    }

    /// <summary>The list has the same 20 bytes in base64, without the sign at the end.</summary>
    private static string? FingerprintOf(string identity)
    {
        var bytes = new byte[20];
        return Convert.TryFromBase64String(identity.TrimEnd('=') + "=", bytes, out var length) && length == bytes.Length ? Convert.ToHexString(bytes) : null;
    }
}
