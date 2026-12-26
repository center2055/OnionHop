using System.Collections.Immutable;
using OnionHop.Core.Computer;
using OnionHop.Core.Covering;
using OnionHop.Platform.Proxy;

namespace OnionHop.Platform.MacOS;

/// <summary>
/// The proxy of macOS, which each network service such as Wi-Fi has for itself. Its own tool changes it without a password
/// if the user is an administrator of the Mac, and refuses it to all others.
/// </summary>
internal sealed class MacProxyStore(IToolRunner tools) : IProxyStore
{
    private const string Tool = "/usr/sbin/networksetup";
    private const string Socks = "socksfirewallproxy";
    private const string Web = "webproxy";
    private const string SecureWeb = "securewebproxy";
    private const string AutoConfig = "autoproxyurl";
    private const string AutoDetect = "proxyautodiscovery";
    private const string NotFor = "proxybypassdomains";

    private const string On = "on";
    private const string Off = "off";

    /// <summary>As the tool names them. What decides before a fixed proxy does is switched off at the end, when the proxy is there.</summary>
    private static readonly ImmutableArray<string> Settings = [NotFor, Socks, Web, SecureWeb, AutoConfig, AutoDetect];

    public string Name => "macOS";

    public async Task<ImmutableArray<ProxyValue>?> ReadAsync(CancellationToken cancel)
    {
        var services = await RunAsync(["-listallnetworkservices"], cancel).ConfigureAwait(false);

        // The first line explains the star, which stands before a service that is switched off.
        var reads = from service in services.Split('\n').Skip(1).Select(line => line.Trim())
                    where service.Length > 0 && !service.StartsWith('*')
                    from setting in Settings
                    select ReadAsync(service, setting, cancel);
        return [.. await Task.WhenAll(reads).ConfigureAwait(false)];
    }

    public ImmutableArray<ProxyValue> With(ImmutableArray<ProxyValue> now, int socksPort, int? httpPort) =>
    [
        .. now.Select(value => value with
        {
            Value = value.Name switch
            {
                Socks => $"{On} 127.0.0.1 {socksPort}",
                Web or SecureWeb when httpPort is not null => $"{On} 127.0.0.1 {httpPort}",
                NotFor => "localhost\n127.0.0.1\n::1",
                _ => SwitchedOff(value.Value),
            },
        }),
    ];

    public ImmutableArray<ProxyValue> Without(ImmutableArray<ProxyValue> now) =>
        [.. now.Select(value => value.Name is Socks or Web or SecureWeb ? value with { Value = SwitchedOff(value.Value) } : value)];

    public ImmutableArray<ProxyState> Describe(ImmutableArray<ProxyValue> values) =>
    [
        .. values.GroupBy(value => value.Part).Select(service =>
        {
            var byName = service.ToDictionary(value => value.Name, value => value.Value!);
            var (http, https) = (Address(byName[Web]), Address(byName[SecureWeb]));
            var automatic = byName[AutoDetect] == On ? SystemProxyGuard.Searched : byName[AutoConfig].StartsWith(On + " ", StringComparison.Ordinal) ? byName[AutoConfig][3..] : null;
            return new ProxyState(http == https ? http : $"{http} {https}", Address(byName[Socks]), automatic);
        }),
    ];

    public async Task WriteAsync(ImmutableArray<ProxyValue> values, CancellationToken cancel)
    {
        IOException? problem = null;
        foreach (var (service, setting, value) in values)
        {
            try
            {
                foreach (var arguments in Commands(service, setting, value!)) await RunAsync(arguments, cancel).ConfigureAwait(false);
            }
            catch (IOException error)
            {
                // The others are changed all the same: a proxy that stays on after disconnecting means no internet.
                problem ??= error;
            }
        }

        if (problem is not null) throw new IOException(problem.Message, problem);
    }

    /// <summary>
    /// To set an address also switches it on, so the switch comes after it. What goes off is switched off before it too,
    /// so that it is off even if macOS refuses the address.
    /// </summary>
    private static IEnumerable<string[]> Commands(string service, string setting, string value)
    {
        if (setting == NotFor)
        {
            // The tool has a word of its own for an empty list.
            return [[$"-set{setting}", service, .. value.Length == 0 ? ["Empty"] : value.Split('\n')]];
        }

        if (setting == AutoDetect) return [[$"-set{setting}", service, value]];
        string[] words = value.Split(' ');
        string[] turn = [setting == AutoConfig ? "-setautoproxystate" : $"-set{setting}state", service, words[0]];

        // It takes an empty address for a proxy, but not for a script. So a script without one is only switched.
        if (setting == AutoConfig && words.Length == 1) return [turn];
        string[] change = [$"-set{setting}", service, .. words.Length > 1 ? words[1..] : ["", ""]];
        return words[0] == Off ? [turn, change, turn] : [change, turn];
    }

    private async Task<ProxyValue> ReadAsync(string service, string setting, CancellationToken cancel)
    {
        var output = await RunAsync([$"-get{setting}", service], cancel).ConfigureAwait(false);
        var isOn = Field("Enabled") == "Yes";
        return new ProxyValue(service, setting, setting switch
        {
            // Without a list there is a sentence instead, and only a sentence has blanks.
            NotFor => string.Join('\n', output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(line => !line.Contains(' '))),
            AutoDetect => Field("Auto Proxy Discovery") == "On" ? On : Off,
            AutoConfig => Join(isOn, Field("URL") is "(null)" ? "" : Field("URL")),
            _ => Join(isOn, Field("Server").Length == 0 ? "" : $"{Field("Server")} {Field("Port")}"),
        });

        string Field(string name) =>
            output.Split('\n').FirstOrDefault(line => line.StartsWith(name + ":", StringComparison.Ordinal))?[(name.Length + 1)..].Trim() ?? "";

        static string Join(bool isOn, string address) => ((isOn ? On : Off) + " " + address).TrimEnd();
    }

    private async Task<string> RunAsync(string[] arguments, CancellationToken cancel)
    {
        var answer = await tools.RunAsync(Tool, arguments, cancel).ConfigureAwait(false) ?? throw new IOException("macOS has no networksetup here.");
        if (answer.ExitCode == 0) return answer.Output;

        // It explains itself on either way out.
        var words = $"{answer.Output} {answer.Errors}".Trim();
        throw new IOException(words.Contains("admin", StringComparison.OrdinalIgnoreCase)
            ? "macOS lets only an administrator of this Mac change the proxy."
            : $"macOS refused the proxy setting: {words}");
    }

    private static string SwitchedOff(string? value) => value!.StartsWith(On, StringComparison.Ordinal) ? Off + value[On.Length..] : value;

    private static string? Address(string value) => value.StartsWith(On + " ", StringComparison.Ordinal) ? value[3..].Replace(' ', ':') : null;
}
