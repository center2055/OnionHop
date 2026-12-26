using System.Collections.Immutable;
using OnionHop.Core.Computer;
using OnionHop.Core.Connecting;
using OnionHop.Platform.Linux;
using OnionHop.Platform.Proxy;

namespace OnionHop.Tests.Platform;

/// <summary>The fake systems, the proxies that can stand there, and a folder for the note of one test.</summary>
public abstract class SystemProxyBench : IDisposable
{
    private protected static readonly ProxyState None = new(null, null, null);
    private protected static readonly ProxyState Ours = new("127.0.0.1:9080", "127.0.0.1:9050", null);
    private protected static readonly ProxyState OfCompany = new("proxy.example:3128", null, null);
    private protected static readonly ProxyState WithScript = new(null, null, "http://proxy.example/x.pac");
    private protected static readonly LocalPorts Ports = new(9050, 9080, []);

    private readonly List<SystemProxy> _programs = [];

    public static TheoryData<string> Systems => ["Windows", "macOS", "GNOME", "KDE 5", "KDE 6"];

    private protected static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private protected string Folder { get; } = Directory.CreateTempSubdirectory("proxy-").FullName;

    public void Dispose()
    {
        _programs.ForEach(program => program.Dispose());
        Directory.Delete(Folder, recursive: true);
        GC.SuppressFinalize(this);
    }

    private protected static FakeDesktop Create(string system) => system switch
    {
        "Windows" => new FakeWindows(),
        "macOS" => new FakeMac(),
        "GNOME" => new FakeGnome(),
        _ => new FakeKde(system[^1] - '0'),
    };

    private protected static ImmutableArray<ProxyPlace> PlacesOf(FakeDesktop desktop) =>
        desktop is FakeKde kde ? LinuxDesktops.Places(kde, Session("KDE")) : [new ProxyPlace(desktop.Store, PlaceRole.Decides)];

    /// <summary>The variables of a session with this desktop.</summary>
    private protected static Func<string, string?> Session(string? desktop) => name => name == "XDG_CURRENT_DESKTOP" ? desktop : null;

    /// <summary>One start of OnionHop. In between a program can end without a word, which only closes its note.</summary>
    /// <param name="desktop">The system it runs on.</param>
    /// <param name="listening">The ports of this computer that are open.</param>
    private protected SystemProxy Start(FakeDesktop desktop, params int[] listening)
    {
        var proxy = new SystemProxy(PlacesOf(desktop), Folder, listening.Contains);
        _programs.Add(proxy);
        return proxy;
    }
}
