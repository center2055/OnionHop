namespace FakeTor.Scripts;

/// <summary>A relay that FakeTor puts into its circuits and knows in ns/id and ip-to-country.</summary>
public sealed record TorRelay(string Nickname, string Fingerprint, string Address, string Country, params string[] Flags)
{
    public int Port { get; init; } = 9001;

    public string? AddressV6 { get; init; }

    /// <summary>The form in circuit-status and in events.</summary>
    internal string LongName => $"${Fingerprint}~{Nickname}";

    internal static IReadOnlyList<TorRelay> Standard { get; } =
    [
        new("guardone", Print("A1"), "192.0.2.1", "de", "Fast", "Guard", "Running", "Stable", "Valid"),
        new("guardtwo", Print("A2"), "192.0.2.2", "nl", "Fast", "Guard", "Running", "Stable", "Valid"),
        new("middleone", Print("B1"), "198.51.100.1", "fr", "Fast", "Running", "Valid"),
        new("middletwo", Print("B2"), "198.51.100.2", "fi", "Fast", "Running", "Valid"),
        new("exitone", Print("C1"), "203.0.113.1", "se", "Exit", "Fast", "Running", "Valid"),
        new("exittwo", Print("C2"), "203.0.113.2", "de", "Exit", "Fast", "Running", "Valid") { AddressV6 = "2001:db8::2" },
        new("exitthree", Print("C3"), "203.0.113.3", "us", "Exit", "Fast", "Running", "Valid"),
        new("exitfour", Print("C4"), "203.0.113.4", "se", "Exit", "Fast", "Running", "Valid"),
    ];

    private static string Print(string two) => string.Concat(Enumerable.Repeat(two, 20));
}
