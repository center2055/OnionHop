using System.Collections.Immutable;
using OnionHop.Core.Computer;
using OnionHop.Core.Covering;
using OnionHop.Platform.Proxy;

namespace OnionHop.Platform.Linux;

/// <summary>The proxy setting of GNOME, which its tool gsettings reads and writes. Programs that are running see a change at once.</summary>
internal sealed class GnomeProxyStore(IToolRunner tools) : IProxyStore
{
    private const string Tool = "gsettings";
    private const string Schema = "org.gnome.system.proxy";
    private const string Mode = Schema + " mode";
    private const string AutoConfigUrl = Schema + " autoconfig-url";
    private const string NotFor = Schema + " ignore-hosts";
    private const string Nothing = "''";

    /// <summary>Each with a blank between the group and the key, as the tool lists them. The switch is the last one.</summary>
    private static readonly ImmutableArray<string> Keys =
    [
        Schema + ".http host", Schema + ".http port", Schema + ".https host", Schema + ".https port",
        Schema + ".socks host", Schema + ".socks port", AutoConfigUrl, NotFor, Mode,
    ];

    public string Name => "GNOME";

    public async Task<ImmutableArray<ProxyValue>?> ReadAsync(CancellationToken cancel)
    {
        // It says that it does not know the group if only the tool is there, without the desktop's own list of settings.
        var answer = await tools.RunAsync(Tool, ["list-recursively", Schema], cancel).ConfigureAwait(false);
        if (answer is not { ExitCode: 0 }) return null;

        var lines = answer.Output.Split('\n').Select(line => line.Split(' ', 3)).Where(words => words.Length == 3).ToList();
        ImmutableArray<ProxyValue> values =
        [
            .. from key in Keys
               from words in lines
               where $"{words[0]} {words[1]}" == key
               select new ProxyValue("", key, words[2].Trim()),
        ];
        return values.Length == Keys.Length ? values : null;
    }

    public ImmutableArray<ProxyValue> With(ImmutableArray<ProxyValue> now, int socksPort, int? httpPort) =>
    [
        .. now.Select(value => value with
        {
            Value = value.Name switch
            {
                Mode => "'manual'",
                NotFor => "['localhost', '127.0.0.0/8', '::1']",
                Schema + ".socks host" => "'127.0.0.1'",
                Schema + ".socks port" => $"{socksPort}",

                // An address that stays here would get the websites instead of Tor.
                Schema + ".http host" or Schema + ".https host" => httpPort is null ? Nothing : "'127.0.0.1'",
                Schema + ".http port" or Schema + ".https port" => httpPort is null ? "0" : $"{httpPort}",
                _ => value.Value,
            },
        }),
    ];

    public ImmutableArray<ProxyValue> Without(ImmutableArray<ProxyValue> now) =>
        [.. now.Select(value => value.Name == Mode ? value with { Value = "'none'" } : value)];

    public ImmutableArray<ProxyState> Describe(ImmutableArray<ProxyValue> values)
    {
        if (values.IsEmpty) return [];
        var byName = values.ToDictionary(value => value.Name, value => value.Value!.Trim('\''));
        if (byName[Mode] == "none") return [new ProxyState(null, null, null)];
        if (byName[Mode] == "auto") return [new ProxyState(null, null, byName[AutoConfigUrl] is { Length: > 0 } url ? url : SystemProxyGuard.Searched)];

        var (http, https) = (Of("http"), Of("https"));
        return [new ProxyState(http == https ? http : $"{http} {https}", Of("socks"), null)];

        string? Of(string kind) => byName[$"{Schema}.{kind} host"] is { Length: > 0 } host ? $"{host}:{byName[$"{Schema}.{kind} port"]}" : null;
    }

    public async Task WriteAsync(ImmutableArray<ProxyValue> values, CancellationToken cancel)
    {
        foreach (var value in values)
        {
            var words = value.Name.Split(' ');
            var answer = await tools.RunAsync(Tool, ["set", words[0], words[1], value.Value!], cancel).ConfigureAwait(false);
            if (answer is not { ExitCode: 0 }) throw new IOException($"GNOME did not take the proxy setting. {answer?.Errors.Trim()}");
        }
    }
}
