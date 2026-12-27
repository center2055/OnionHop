using System.Collections.Immutable;
using OnionHop.App.Tests.Home;
using OnionHop.Core.Relays;

namespace OnionHop.App.Tests.Relays;

/// <summary>The relays of the drawing, and as many more as its numbers say.</summary>
internal static class RelayExamples
{
    private static readonly ImmutableArray<(string Name, string Country, int Speed, string Print)> Named =
    [
        ("kestrel", "SE", 38, "0F1E2D3C"), ("moorhen", "SE", 31, "1A2B3C4D"), ("northlamp", "SE", 24, "2B3C4D5E"),
        ("tallpine", "SE", 12, "3C4D5E6F"), ("quietharbour", "SE", 9, "4D5E6F70"), ("sweetgale", "NL", 27, "5E6F7081"),
        ("canalhouse", "NL", 44, "6F708192"), ("stoneferry", "NL", 18, "708192A3"), ("blackbird", "DE", 52, "8192A3B4"),
        ("fogbank", "DE", 33, "92A3B4C5"), ("lindenhof", "DE", 21, "A3B4C5D6"), ("oldmill", "FR", 16, "B4C5D6E7"),
        ("saltmarsh", "FR", 11, "C5D6E7F8"), ("redcedar", "US", 29, "D6E7F809"), ("lakeside", "US", 14, "E7F8091A"),
        ("alpenrose", "CH", 19, "F8091A2B"), ("wienfluss", "AT", 22, "091A2B3C"), ("fjordlight", "NO", 13, "AB12CD34"),
        ("birchwood", "FI", 17, "BC23DE45"), ("geysir", "IS", 6, "CD34EF56"),
    ];

    private static readonly ImmutableArray<(string Country, int Exits)> Exits =
    [
        ("AU", 3), ("AT", 123), ("AZ", 1), ("BE", 1), ("BA", 11), ("BG", 12), ("CA", 5), ("CL", 3), ("CR", 2), ("HR", 3), ("CY", 1), ("CZ", 13),
        ("DK", 17), ("EE", 1), ("FI", 14), ("FR", 64), ("DE", 387), ("HK", 8), ("HU", 13), ("IS", 14), ("IN", 1), ("ID", 7), ("IL", 1), ("IT", 13),
        ("JP", 1), ("KR", 2), ("LT", 5), ("LU", 17), ("MY", 5), ("MX", 2), ("MD", 5), ("NL", 657), ("NZ", 2), ("NO", 40), ("PE", 2), ("PL", 10),
        ("RO", 18), ("RS", 4), ("SG", 9), ("ZA", 9), ("ES", 3), ("SE", 164), ("CH", 23), ("TW", 2), ("TR", 2), ("UA", 12), ("AE", 1),
        ("GB", 9), ("US", 1097), ("VN", 3), ("VG", 2),
    ];

    /// <summary>Two hours old at the time of the tests. Every second relay can also be the first one.</summary>
    public static RelayList List { get; } = new(Homes.Noon.AddHours(-2), [.. Exits.SelectMany((place, index) => In(place.Country, index, place.Exits))]);

    public static Relay Kestrel => Find("kestrel");

    public static Relay Find(string name) => List.All.First(relay => relay.Name == name);

    /// <summary>As many as the network has, and all of them in a few countries.</summary>
    public static RelayList Many(int count) => new(
        Homes.Noon, [.. Enumerable.Range(0, count).Select(index => new Relay($"{index:X40}", $"relay{index}", index % 3 == 0 ? "DE" : "NL", (index * 37 % 5000) * 10_000L, true, true))]);

    private static IEnumerable<Relay> In(string country, int number, int exits)
    {
        var named = Named.Where(relay => relay.Country == country).Select(relay => new Relay(relay.Print + new string('0', 32), relay.Name, country, relay.Speed * 1_000_000L, true, true)).ToList();
        return named.Concat(Enumerable.Range(0, Math.Max(0, exits - named.Count)).Select(index =>
            new Relay($"{0xA0000000 + (number * 65536) + index:X8}{new string('1', 32)}", $"relay{number:00}{index:0000}", country, Math.Max(20_000L, 5_200_000 - (index * 31_000L)), true, index % 2 == 0)));
    }
}
