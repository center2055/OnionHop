using System.Net;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Home;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Tests.Bridges;

/// <summary>Bridges that do not exist, with addresses that are kept free for examples.</summary>
internal static class BridgeSamples
{
    private const string Cert = "ssH+9rP8dG2NLDN2XuFw63hIO/9MNNinLmxQDpVa+7kTOa9/m+tGWT1SmSYpQ9uTBGa6Hw";

    /// <summary>The five of the drawing, with their results.</summary>
    public static OwnBridges Five { get; } = OwnBridges.Empty.With(
    [
        new OwnBridge(Obfs4("192.0.2.11:443", 1), Test: new LastTest(Homes.Noon.AddHours(-2), Worked: true, 48)),
        new OwnBridge(Obfs4("192.0.2.12:9001", 2), Test: new LastTest(Homes.Noon.AddHours(-2), Worked: false)),
        new OwnBridge(WebTunnel("files.example.com", 3), Name: "Spare", Test: new LastTest(Homes.Noon.AddHours(-2), Worked: true, 121)),
        new OwnBridge(Snowflake("example.net", 4), Test: new LastTest(Homes.Noon.AddDays(-1), Worked: true, 80)),
        new OwnBridge(Obfs4("198.51.100.7:8443", 5)),
    ]);

    public static string Obfs4(string place, int number) => $"obfs4 {place} {Fingerprint(number)} cert={Cert} iat-mode=0";

    public static string WebTunnel(string site, int number) => $"webtunnel [2001:db8::{number}]:443 {Fingerprint(number)} url=https://{site}/path ver=0.0.3";

    public static string Snowflake(string front, int number) => $"snowflake 192.0.2.3:{number} {Fingerprint(number)} url=https://broker.example.org/ fronts={front},cdn.example.org ice=stun:stun.example.org:3478";

    public static string Plain(string place, int number) => $"{place} {Fingerprint(number)}";

    public static string Fingerprint(int number) => $"{number:D40}";

    public static BridgeLine Line(string text) => new OwnBridge(text).Line ?? throw new ArgumentException("No bridge", nameof(text));

    /// <summary>Many different ones of the kind obfs4.</summary>
    public static string Many(int count) => string.Join('\n', Enumerable.Range(1, count).Select(number => Obfs4($"203.0.113.{(number % 250) + 1}:{443 + (number / 250)}", number)));

    /// <summary>Connected through this bridge.</summary>
    public static Snapshot Through(string line) => Homes.Connected() with
    {
        State = new ConnectionState.Connected(Homes.Noon, Homes.By(Line(line).Transport), new ExitInfo(IPAddress.Parse("192.0.2.44"), "AT")),
        Route = Homes.Connected().Route.Through(Line(line).Fingerprint!),
    };

    /// <summary>The page with these bridges, in a window of this size.</summary>
    public static void Show(this AppBench bench, int width = 1000, int height = 680)
    {
        // On every system the same: the real one has this bar only on Windows.
        bench.Window.HasOwnBar = true;
        (bench.Window.MinWidth, bench.Window.MinHeight, bench.Window.Width, bench.Window.Height) = (0, 0, width, height);
        bench.Window.Model.Page = PageKind.Bridges;
        bench.Window.Show();
        bench.Settle();
    }
}
