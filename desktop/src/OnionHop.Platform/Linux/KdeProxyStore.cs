using System.Collections.Immutable;
using OnionHop.Core.Computer;
using OnionHop.Core.Covering;
using OnionHop.Platform.Proxy;

namespace OnionHop.Platform.Linux;

/// <summary>The proxy setting of KDE 5 and 6. Both have it in the same file, and each has tools of its own for it.</summary>
internal sealed class KdeProxyStore(IToolRunner tools) : IProxyStore
{
    private const string Type = "ProxyType";
    private const string OnlyForTheseHosts = "ReversedException";
    private const string NotFor = "NoProxyFor";
    private const string Script = "Proxy Config Script";

    private const string Off = "0";
    private const string Manual = "1";
    private const string WithScript = "2";
    private const string Search = "3";

    /// <summary>Stands for a setting that is not in the file. Nobody uses it as a value.</summary>
    private const string NotThere = "onionhop:not-there";

    /// <summary>The switch is the last one.</summary>
    private static readonly ImmutableArray<string> Keys = ["httpProxy", "httpsProxy", "socksProxy", Script, NotFor, OnlyForTheseHosts, Type];

    public string Name => "KDE";

    public async Task<ImmutableArray<ProxyValue>?> ReadAsync(CancellationToken cancel)
    {
        var values = ImmutableArray.CreateBuilder<ProxyValue>();
        foreach (var key in Keys)
        {
            var answer = await RunAsync("kreadconfig", [.. Setting(key), "--default", NotThere], cancel).ConfigureAwait(false);
            if (answer is null) return null;
            if (answer.ExitCode != 0) throw new IOException($"KDE did not show the proxy setting. {answer.Errors.Trim()}");
            var value = answer.Output.TrimEnd('\r', '\n');
            values.Add(new ProxyValue("", key, value == NotThere ? null : value));
        }

        return values.ToImmutable();
    }

    /// <summary>With a blank in front of the port, as KDE's own settings page writes it.</summary>
    public ImmutableArray<ProxyValue> With(ImmutableArray<ProxyValue> now, int socksPort, int? httpPort) =>
    [
        .. now.Select(value => value with
        {
            Value = value.Name switch
            {
                Type => Manual,
                "socksProxy" => $"socks://127.0.0.1 {socksPort}",

                // An address that stays here would get the websites instead of Tor.
                "httpProxy" or "httpsProxy" => httpPort is null ? "" : $"http://127.0.0.1 {httpPort}",
                NotFor => "localhost,127.0.0.1,::1",
                OnlyForTheseHosts => "false",
                _ => value.Value,
            },
        }),
    ];

    public ImmutableArray<ProxyValue> Without(ImmutableArray<ProxyValue> now) =>
        [.. now.Select(value => value.Name == Type ? value with { Value = Off } : value)];

    public ImmutableArray<ProxyState> Describe(ImmutableArray<ProxyValue> values)
    {
        if (values.IsEmpty) return [];
        var byName = values.ToDictionary(value => value.Name, value => value.Value);
        switch (byName[Type])
        {
            case null or "" or Off:
                return [new ProxyState(null, null, null)];
            case WithScript or Search:
                return [new ProxyState(null, null, byName[Type] == WithScript ? byName[Script] : SystemProxyGuard.Searched)];
        }

        var (http, https) = (Address(byName["httpProxy"]), Address(byName["httpsProxy"]));
        return [new ProxyState(http == https ? http : $"{http} {https}", Address(byName["socksProxy"]), null)];
    }

    public async Task WriteAsync(ImmutableArray<ProxyValue> values, CancellationToken cancel)
    {
        foreach (var value in values)
        {
            // The tool wants a value also when it deletes one.
            string[] change = value.Value is null ? ["--delete", ""] : [value.Value];
            var answer = await RunAsync("kwriteconfig", [.. Setting(value.Name), .. change], cancel).ConfigureAwait(false);
            if (answer is not { ExitCode: 0 }) throw new IOException($"KDE did not take the proxy setting. {answer?.Errors.Trim()}");
        }

        // Programs that are running read the file again only when they are told. Without this they stayed with the proxy
        // after disconnecting. It is a call into the room, so nobody can answer that it has failed.
        await tools.RunAsync(
            "dbus-send",
            ["--session", "--type=signal", "/KIO/Scheduler", "org.kde.KIO.Scheduler.reparseSlaveConfiguration", "string:"],
            cancel).ConfigureAwait(false);
    }

    private static string[] Setting(string key) => ["--file", "kioslaverc", "--group", "Proxy Settings", "--key", key];

    /// <summary>The tools of KDE 6, or those of KDE 5 where there are no others.</summary>
    private async Task<ToolAnswer?> RunAsync(string tool, string[] arguments, CancellationToken cancel) =>
        await tools.RunAsync(tool + "6", arguments, cancel).ConfigureAwait(false)
        ?? await tools.RunAsync(tool + "5", arguments, cancel).ConfigureAwait(false);

    /// <summary>Without the protocol, and with the usual colon in front of the port.</summary>
    private static string? Address(string? proxy)
    {
        if (string.IsNullOrEmpty(proxy)) return null;
        var start = proxy.IndexOf("://", StringComparison.Ordinal);
        return (start < 0 ? proxy : proxy[(start + 3)..]).Replace(' ', ':');
    }
}
