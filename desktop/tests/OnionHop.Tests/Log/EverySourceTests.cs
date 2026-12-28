using System.Collections.Concurrent;
using OnionHop.Core.Connecting;
using OnionHop.Core.Covering;
using OnionHop.Core.Engines;
using OnionHop.Core.Runtime;
using OnionHop.Core.TorControl;
using OnionHop.Platform;
using OnionHop.Tests.Bridges;
using OnionHop.Tests.Fakes;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Log;

/// <summary>
/// Whoever writes a line or a reason, and whoever forgets that other people will read it: no bridge, no relay and no address
/// gets through (#81, #98).
/// </summary>
public sealed class EverySourceTests
{
    private const string Address6 = "2001:db8::7";

    /// <summary>A bridge that this start has never heard of, as Tor and the system print it.</summary>
    private static readonly string Poison = $"refused {Sample.Obfs4(77)} at [{Address6}]:28443, front.example:28443 or 192.0.2.78 (port 28443)";

    private static readonly Reason Refused = new(ReasonCode.ConfigRefused, Poison);

    private static readonly IReadOnlyList<(string Name, Func<Task<IReadOnlyCollection<string>>> Read)> Sources =
    [
        ("a line of Tor", TakeLineOfTor),
        ("a line of the tunnel program", () => WithLogAsync(HearHelperAsync)),
        ("an exception", () => WithLogAsync(log =>
        {
            log($"Unexpected in the loop: {new IOException(Poison, new InvalidOperationException(Poison))}");
            return Task.CompletedTask;
        })),
        ("a reason", () => Now(Refused.Detail!, $"{Refused}")),
        ("a reason that is thrown", () => Now($"{new ReasonException(Refused)}")),
        ("a reason in another one", () => Now($"{new Reason(ReasonCode.NothingGetsOut, $"{Refused}")}")),
        ("a step that broke", () => Now($"{Step.ReasonFor(new IOException(Poison), ReasonCode.Internal)}")),
        ("what the helper could not do", () => Now($"{HelperReasons.Of(new HelperEvent.Failed(HelperProblem.TunnelDidNotStart, Poison))}")),
    ];

    public static TheoryData<string> Names => [.. Sources.Select(source => source.Name)];

    [Theory]
    [MemberData(nameof(Names))]
    public async Task No_bridge_relay_or_address_gets_through(string source)
    {
        var lines = await Sources.Single(one => one.Name == source).Read();

        Assert.NotEmpty(lines);
        foreach (var secret in new[] { Sample.Fingerprint, Sample.Cert, "192.0.2.77", Address6, "front.example", "28443" })
        {
            Assert.DoesNotContain(lines, line => line.Contains(secret, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary>The words of the system often name a file, and the folder of the user can lie where no rule finds their name.</summary>
    [Fact]
    public void A_reason_does_not_tell_the_folder_of_the_user()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Equal("Access to '~/file' is denied", new Reason(ReasonCode.SystemProxyNotSet, $"Access to '{home}/file' is denied").Detail);
    }

    private static Task<IReadOnlyCollection<string>> Now(params string[] lines) => Task.FromResult<IReadOnlyCollection<string>>(lines);

    private static Task<IReadOnlyCollection<string>> TakeLineOfTor()
    {
        var log = new List<string>();
        var output = new EngineOutput("Tor", "listens on ", new LineFilter(new EngineFolders("engines"), null, []), log.Add);
        output.Take(Poison);
        Assert.True(output.Lines.TryRead(out var forReasons));
        return Now([.. log, .. output.LastLines, forReasons]);
    }

    /// <summary>What arrives where the lines are shown and written, for the app and the command line alike.</summary>
    private static async Task<IReadOnlyCollection<string>> WithLogAsync(Func<Action<string>, Task> write)
    {
        var lines = new ConcurrentQueue<string>();
        using var computer = new ThisComputer("package", preview: true, TimeProvider.System, lines.Enqueue);
        await write(computer.Parts.Log);
        return lines;
    }

    private static async Task HearHelperAsync(Action<string> log)
    {
        var host = new FakeTunnelHost(new CallLog());
        var parts = new TunnelParts(host, _ => [], _ => throw new InvalidOperationException(), (_, _, _) => Task.FromResult(TunnelCarrying.Yes), _ => null);
        await using var keeper = new TunnelKeeper(parts, new EngineSlot(), _ => { }, _ => { }, log);
        host.Say(new HelperEvent.LogLine(Poison));
    }
}
