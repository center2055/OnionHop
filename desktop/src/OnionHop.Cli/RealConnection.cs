using System.Net;
using OnionHop.Core.Connecting;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Platform;
using OnionHop.Platform.Proxy;

namespace OnionHop.Cli;

/// <summary>A connection with the real Tor and the real proxy of this system.</summary>
internal static class RealConnection
{
    private static readonly Reason NotYet = new(ReasonCode.Internal, "This preview cannot do that yet");

    public static async Task<OpenConnection> OpenAsync(bool isPreview, Action<string> log, CancellationToken cancel)
    {
        try
        {
            await CleanUpAsync();
        }
        catch (IOException error)
        {
            // It is tried again before the proxy is set, and whoever connects without it needs none of this.
            log($"An old proxy setting could not be taken away: {error.Message}");
        }

        var time = TimeProvider.System;
        var place = await new RuntimeFiles(AppContext.BaseDirectory, ProgramsFolder.Of(isPreview), time, log).PrepareAsync(cancel);
        var proxy = SystemProxyHere();
        var engine = new ClassicTorEngine(new EngineParts(place.Folders, ChildPrograms.TieToUs, time, log), hasExit: _ => true);
        return new OpenConnection(
            new ConnectionService(new ConnectionParts(engine, proxy, CheckAsync, time, log)),
            _ => Task.FromResult<Reason?>(NotYet),
            (_, _) => Task.FromResult<Reason?>(NotYet),
            (_, _) => Task.FromResult<Reason?>(NotYet),
            () =>
            {
                proxy.Dispose();
                place.Dispose();
            });
    }

    public static async Task CleanUpAsync()
    {
        using var proxy = SystemProxyHere();
        await proxy.RestoreAsync();
    }

    /// <summary>Its note lies in one place for all kinds of OnionHop on this computer, also for previews, so each can clean up after the others.</summary>
    private static SystemProxy SystemProxyHere() => SystemProxy.OfThisComputer(ProgramsFolder.Of(preview: false), TimeProvider.System);

    /// <summary>One page through Tor. That Tor says it is ready does not prove that anything comes through (#98).</summary>
    private static async Task<Reason?> CheckAsync(LocalPorts ports, CancellationToken cancel)
    {
        using var handler = new SocketsHttpHandler { Proxy = new WebProxy($"socks5://127.0.0.1:{ports.Socks}") };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        for (var tries = 0; tries < 3; tries++)
        {
            try
            {
                using var answer = await client.GetAsync(new Uri("https://check.torproject.org/api/ip"), cancel);
                if (answer.IsSuccessStatusCode) return null;
            }
            catch (Exception error) when (error is HttpRequestException or TaskCanceledException && !cancel.IsCancellationRequested)
            {
                // One exit in many does not work. The next request can take another one.
            }
        }

        return new Reason(ReasonCode.NoTraffic);
    }
}
