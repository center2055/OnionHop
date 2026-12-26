using OnionHop.Core.Computer;
using OnionHop.Platform.Linux;
using OnionHop.Platform.Proxy;

namespace OnionHop.Tests.Platform;

/// <summary>gsettings and the settings of GNOME. Programs see every change at once.</summary>
internal sealed class FakeGnome : FakeTools
{
    private readonly SortedDictionary<string, string> _values = new(StringComparer.Ordinal)
    {
        ["org.gnome.system.proxy autoconfig-url"] = "''",
        ["org.gnome.system.proxy ignore-hosts"] = "['localhost', '127.0.0.0/8', '::1']",
        ["org.gnome.system.proxy mode"] = "'none'",
        ["org.gnome.system.proxy use-same-proxy"] = "true",
        ["org.gnome.system.proxy.ftp host"] = "''",
        ["org.gnome.system.proxy.ftp port"] = "0",
        ["org.gnome.system.proxy.http authentication-password"] = "''",
        ["org.gnome.system.proxy.http host"] = "''",
        ["org.gnome.system.proxy.http port"] = "8080",
        ["org.gnome.system.proxy.https host"] = "''",
        ["org.gnome.system.proxy.https port"] = "0",
        ["org.gnome.system.proxy.socks host"] = "''",
        ["org.gnome.system.proxy.socks port"] = "0",
    };

    public override string Settings => string.Concat(_values.Select(value => $"{value.Key} {value.Value}\n"));

    public override string SeenByPrograms => Settings;

    internal override IProxyStore Store => new GnomeProxyStore(this);

    public bool IsInstalled { get; set; } = true;

    /// <summary>As without a session: the tool says yes, and nothing changes.</summary>
    public bool Forgets { get; set; }

    public override void SetByHand(ProxyState proxy)
    {
        Set("", "mode", proxy.AutoConfigUrl is not null ? "'auto'" : proxy.Http is not null || proxy.Socks is not null ? "'manual'" : "'none'");
        if (proxy.AutoConfigUrl is not null) Set("", "autoconfig-url", $"'{proxy.AutoConfigUrl}'");
        SetAddress(".http", proxy.Http);
        SetAddress(".https", proxy.Http);
        SetAddress(".socks", proxy.Socks);
        Set("", "ignore-hosts", "['localhost', '*.company.example']");
    }

    protected override ToolAnswer? Run(string tool, string[] arguments)
    {
        if (tool != "gsettings") throw Forbidden(tool, arguments);
        if (!IsInstalled) return null;
        switch (arguments)
        {
            case ["list-recursively", "org.gnome.system.proxy"]:
                return Good(Settings);
            case ["set", var schema, var key, var value] when _values.ContainsKey($"{schema} {key}"):
                Changing();
                if (!Forgets) _values[$"{schema} {key}"] = value;
                return Good();
            default:
                return new ToolAnswer(1, "", "No such schema or key");
        }
    }

    private void SetAddress(string group, string? address)
    {
        if (address is null) return;
        Set(group, "host", $"'{address.Split(':')[0]}'");
        Set(group, "port", address.Split(':')[1]);
    }

    private void Set(string group, string key, string value) => _values[$"org.gnome.system.proxy{group} {key}"] = value;
}
