using OnionHop.Core.Computer;
using OnionHop.Platform.Linux;
using OnionHop.Platform.Proxy;

namespace OnionHop.Tests.Platform;

/// <summary>The file with the settings of KDE and the tools of one version. Programs read it again only when they are told.</summary>
internal sealed class FakeKde(int version) : FakeTools
{
    private static readonly IReadOnlyList<string> Setting = ["--file", "kioslaverc", "--group", "Proxy Settings", "--key"];

    /// <summary>A fresh KDE has nothing in it.</summary>
    private readonly SortedDictionary<string, string> _file = new(StringComparer.Ordinal);
    private string? _seen;

    /// <summary>Stands beside KDE, because Firefox reads it there.</summary>
    public FakeGnome Gnome { get; } = new();

    public bool IsReadOnly { get; set; }

    public override string Settings => string.Concat(_file.Select(value => $"{value.Key}={value.Value}\n"));

    public override string SeenByPrograms => _seen ?? Settings;

    internal override IProxyStore Store => new KdeProxyStore(this);

    public override void SetByHand(ProxyState proxy)
    {
        _file["ProxyType"] = proxy.AutoConfigUrl is not null ? "2" : proxy.Http is not null || proxy.Socks is not null ? "1" : "0";
        if (proxy.AutoConfigUrl is not null) _file["Proxy Config Script"] = proxy.AutoConfigUrl;
        if (proxy.Http is not null) _file["httpProxy"] = _file["httpsProxy"] = "http://" + proxy.Http.Replace(':', ' ');
        if (proxy.Socks is not null) _file["socksProxy"] = "socks://" + proxy.Socks.Replace(':', ' ');
        _file["NoProxyFor"] = ".company.example";
        _file["ReversedException"] = "true";
        _seen = Settings;
    }

    protected override ToolAnswer? Run(string tool, string[] arguments)
    {
        if (tool == "gsettings") return ((IToolRunner)Gnome).RunAsync(tool, arguments, CancellationToken.None).GetAwaiter().GetResult();
        if (tool == "dbus-send")
        {
            Assert.Equal(["--session", "--type=signal", "/KIO/Scheduler", "org.kde.KIO.Scheduler.reparseSlaveConfiguration", "string:"], arguments);
            _seen = Settings;
            return Good();
        }

        if (tool is not ("kreadconfig5" or "kreadconfig6" or "kwriteconfig5" or "kwriteconfig6")) throw Forbidden(tool, arguments);
        if (!tool.EndsWith($"{version}", StringComparison.Ordinal)) return null;
        Assert.Equal(Setting, arguments[..5]);
        var key = arguments[5];
        if (tool.StartsWith("kread", StringComparison.Ordinal))
        {
            Assert.Equal("--default", arguments[6]);
            return Good(_file.GetValueOrDefault(key, arguments[7]) + "\n");
        }

        Changing();
        if (IsReadOnly) return new ToolAnswer(1, "", "The file cannot be written.");
        _seen ??= Settings;
        if (arguments[6] == "--delete") _file.Remove(key);
        else _file[key] = Assert.Single(arguments[6..]);
        return Good();
    }
}
