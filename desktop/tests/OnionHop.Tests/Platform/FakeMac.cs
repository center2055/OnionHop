using OnionHop.Core.Computer;
using OnionHop.Platform.MacOS;
using OnionHop.Platform.Proxy;

namespace OnionHop.Tests.Platform;

/// <summary>
/// networksetup of a Mac with two services that are on and one that is off. Programs see every change at once. Its answers
/// are those of macOS 15.8.
/// </summary>
internal sealed class FakeMac : FakeTools
{
    private const string Thunderbolt = "Thunderbolt Bridge";

    private readonly SortedDictionary<string, Service> _services = new(StringComparer.Ordinal) { ["Wi-Fi"] = new(), [Thunderbolt] = new(), ["*Old modem"] = new() };

    public override string Settings => string.Join('\n', _services.Select(service => $"{service.Key}: {service.Value.Show()}"));

    public override string SeenByPrograms => Settings;

    internal override IProxyStore Store => new MacProxyStore(this);

    /// <summary>The user of this Mac is not its administrator.</summary>
    public bool Refuses { get; set; }

    /// <summary>macOS 15 takes an empty address. Nobody promises that for the next one.</summary>
    public bool RefusesEmpty { get; set; }

    public void Unplug() => _services.Remove(Thunderbolt);

    public void SearchForProxies()
    {
        foreach (var service in _services.Values) service.Searches = true;
    }

    public override void SetByHand(ProxyState proxy)
    {
        foreach (var service in _services.Where(service => service.Key[0] != '*').Select(service => service.Value))
        {
            service.Proxies["webproxy"] = service.Proxies["securewebproxy"] = proxy.Http is null
                ? service.Proxies["webproxy"] with { IsOn = false }
                : new Proxy(true, proxy.Http.Split(':')[0], proxy.Http.Split(':')[1]);
            service.Proxies["socksfirewallproxy"] = proxy.Socks is null
                ? service.Proxies["socksfirewallproxy"] with { IsOn = false }
                : new Proxy(true, proxy.Socks.Split(':')[0], proxy.Socks.Split(':')[1]);
            (service.Url, service.IsUrlOn) = (proxy.AutoConfigUrl ?? service.Url, proxy.AutoConfigUrl is not null);
            service.NotFor = ["*.local", "company.example"];
        }
    }

    protected override ToolAnswer? Run(string tool, string[] arguments)
    {
        if (tool != "/usr/sbin/networksetup") throw Forbidden(tool, arguments);
        if (arguments is ["-listallnetworkservices"])
        {
            return Good($"An asterisk (*) denotes that a network service is disabled.\n{string.Join('\n', _services.Keys)}\n");
        }

        var service = _services[arguments[1]];
        if (arguments[0].StartsWith("-get", StringComparison.Ordinal)) return Good(service.Read(arguments[0]["-get".Length..], arguments[1]));

        Changing();
        if (Refuses) return new ToolAnswer(14, "** Error: Command requires admin privileges.\n", "");
        if (arguments[2] == "" && (RefusesEmpty || arguments[0] == "-setautoproxyurl")) return new ToolAnswer(4, "** Error: The parameters were not valid.\n", "");
        service.Write(arguments[0]["-set".Length..], arguments[2..]);
        return Good();
    }

    private sealed record Proxy(bool IsOn, string Server, string Port);

    private sealed class Service
    {
        public Dictionary<string, Proxy> Proxies { get; } = new()
        {
            ["webproxy"] = new Proxy(false, "", "0"),
            ["securewebproxy"] = new Proxy(false, "", "0"),
            ["socksfirewallproxy"] = new Proxy(false, "", "0"),
        };

        public string Url { get; set; } = "";

        public bool IsUrlOn { get; set; }

        public bool Searches { get; set; }

        public string[] NotFor { get; set; } = ["*.local", "169.254/16"];

        public string Show() => $"{string.Join(' ', Proxies)} {Url} {IsUrlOn} {Searches} {string.Join(',', NotFor)}";

        public string Read(string setting, string name) => setting switch
        {
            "autoproxyurl" => $"URL: {(Url == "" ? "(null)" : Url)}\nEnabled: {YesOrNo(IsUrlOn)}\n",
            "proxyautodiscovery" => $"Auto Proxy Discovery: {(Searches ? "On" : "Off")}\n",
            "proxybypassdomains" => NotFor.Length == 0 ? $"There aren't any bypass domains set on {name}.\n" : string.Join('\n', NotFor) + "\n",
            _ => $"Enabled: {YesOrNo(Proxies[setting].IsOn)}\nServer: {Proxies[setting].Server}\nPort: {Proxies[setting].Port}\nAuthenticated Proxy Enabled: 0\n",
        };

        public void Write(string setting, string[] values)
        {
            switch (setting)
            {
                case "autoproxyurl":
                    (Url, IsUrlOn) = (Assert.Single(values), true);
                    break;
                case "autoproxystate":
                    IsUrlOn = OnOrOff(values);
                    break;
                case "proxyautodiscovery":
                    Searches = OnOrOff(values);
                    break;
                case "proxybypassdomains":
                    NotFor = values is ["Empty"] ? [] : values;
                    break;
                case var _ when setting.EndsWith("state", StringComparison.Ordinal):
                    Proxies[setting[..^"state".Length]] = Proxies[setting[..^"state".Length]] with { IsOn = OnOrOff(values) };
                    break;
                default:
                    Assert.Equal(2, values.Length);
                    Assert.True(Proxies.ContainsKey(setting));
                    Proxies[setting] = new Proxy(true, values[0], values[1] == "" ? "0" : values[1]);
                    break;
            }
        }

        private static string YesOrNo(bool value) => value ? "Yes" : "No";

        private static bool OnOrOff(string[] values)
        {
            var value = Assert.Single(values);
            Assert.True(value is "on" or "off", value);
            return value == "on";
        }
    }
}
