using System.Buffers.Binary;
using System.Text;
using OnionHop.Tunnel;

namespace OnionHop.Tests.Tunnel;

public sealed class HelperConnectionTests
{
    private static readonly HelperState State = new(TunnelState.Running, BlockState.Damaged, TorOnly: false);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public static TheoryData<HelperCommand> Commands =>
    [
        new HelperCommand.Hello(HelperConnection.Protocol),
        new HelperCommand.StartTunnel(Plans.Full, Block: true),
        new HelperCommand.StopTunnel(KeepBlock: true),
        new HelperCommand.ReleaseBlock(),
        new HelperCommand.TorReady(true),
        new HelperCommand.SetTorOnly(true, ["/opt/tor"]),
        new HelperCommand.Repair(),
        new HelperCommand.Quit(),
    ];

    public static TheoryData<HelperEvent> Events =>
    [
        new HelperEvent.Welcome(HelperConnection.Protocol, "one-time", State, new Leftovers(true, false, true, false)),
        new HelperEvent.Done(),
        new HelperEvent.Failed(HelperProblem.BlockNotConfirmed, "Read back: nothing."),
        new HelperEvent.StateChanged(State),
        new HelperEvent.CoreExited(-1, CoreProblem.Ipv6AddressRefused),
        new HelperEvent.ListLeftOut("geosite-xx"),
        new HelperEvent.NotUndone("FirewallRules: The firewall is off."),
        new HelperEvent.LogLine("line \"with\" quotes\n"),
    ];

    [Fact]
    public void Every_message_is_tested_here()
    {
        Assert.Equal(typeof(HelperCommand).GetNestedTypes().Length, Commands.Select(row => row.Data.GetType()).Distinct().Count());
        Assert.Equal(typeof(HelperEvent).GetNestedTypes().Length, Events.Select(row => row.Data.GetType()).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Commands))]
    public async Task A_command_arrives_as_it_was_sent(HelperCommand command)
    {
        using var pipe = new MemoryStream();
        using var connection = new HelperConnection(pipe);
        await connection.SendAsync(command, Cancel);
        pipe.Position = 0;

        var arrived = await connection.ReadCommandAsync(Cancel);

        Assert.IsType(command.GetType(), arrived);
        Assert.Equal(Written(command), Written(arrived));
    }

    [Theory]
    [MemberData(nameof(Events))]
    public async Task An_event_arrives_as_it_was_sent(HelperEvent happened)
    {
        using var pipe = new MemoryStream();
        using var connection = new HelperConnection(pipe);
        await connection.SendAsync(happened, Cancel);
        pipe.Position = 0;

        Assert.Equal(happened, await connection.ReadEventAsync(Cancel));
    }

    [Fact]
    public async Task A_plan_arrives_with_every_part()
    {
        using var pipe = new MemoryStream();
        using var connection = new HelperConnection(pipe);
        await connection.SendAsync(new HelperCommand.StartTunnel(Plans.Full, Block: true), Cancel);
        pipe.Position = 0;

        var plan = Assert.IsType<HelperCommand.StartTunnel>(await connection.ReadCommandAsync(Cancel)).Plan;

        Assert.Null(PlanCheck.Check(plan));
        Assert.Equal(Plans.Full.Apps, plan.Apps.AsEnumerable());
        Assert.Equal(Plans.Full.Sites.Select(site => (site.Kind, site.Value, site.Path)), plan.Sites.Select(site => (site.Kind, site.Value, site.Path)));
        Assert.Equal(Plans.Full.Sites[2].Lists[0].Content.ToArray(), plan.Sites[2].Lists[0].Content.ToArray());
        Assert.Equal(Plans.Full.EnginePaths, plan.EnginePaths.AsEnumerable());
        Assert.Equal(Plans.Full.AlwaysDirect, plan.AlwaysDirect.AsEnumerable());
        Assert.Equal(Plans.Full.Names.EngineNames, plan.Names.EngineNames.AsEnumerable());
        Assert.Equal((Plans.Full.TorSocks, Plans.Full.Names.DnsThroughTor, Plans.Full.Check), (plan.TorSocks, plan.Names.DnsThroughTor, plan.Check));
        Assert.Equal((Plans.Full.Options, Plans.Full.FakeAddressEpoch, Plans.Full.OnionProxyPort), (plan.Options, plan.FakeAddressEpoch, plan.OnionProxyPort));
        Assert.Equal((Plans.Full.AllowLocalNetwork, Plans.Full.EngineUdp), (plan.AllowLocalNetwork, plan.EngineUdp));
    }

    /// <summary>A number would mean something else as soon as somebody adds a word in the middle.</summary>
    [Fact]
    public void Every_choice_is_sent_as_a_word()
    {
        var choices = typeof(HelperEvent).Assembly.GetTypes().Where(type => type.IsEnum && type.Namespace == typeof(HelperEvent).Namespace && type != typeof(PlanProblem)).ToList();

        Assert.Contains(typeof(BlockState), choices);
        Assert.All(choices, type => Assert.StartsWith("EnumAsName", HelperJson.Default.Options.GetConverter(type).GetType().Name, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("""{"$type":"RunProgram","Path":"/bin/sh"}""")]
    [InlineData("""{"KeepBlock":true}""")]
    [InlineData("""{"$type":"StopTunnel"}""")]
    [InlineData("""{"$type":"StopTunnel","KeepBlock":true,"Path":"/bin/sh"}""")]
    [InlineData("""{"$type":"StopTunnel","KeepBlock":true,"KeepBlock":false}""")]
    [InlineData("""{"$type":"SetTorOnly","On":true,"EnginePaths":null}""")]
    [InlineData("""{"$type":"StartTunnel","Plan":null,"Block":true}""")]
    [InlineData("""{"$type":"Quit"} and more""")]
    [InlineData("null")]
    [InlineData("not json")]
    public async Task Unknown_and_broken_commands_are_refused(string json) =>
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadCommandAsync(Framed(json)));

    [Theory]
    [InlineData("\"Kind\":\"Name\"", "\"Kind\":3")]
    [InlineData("\"Kind\":\"Name\"", "\"Kind\":\"3\"")]
    [InlineData("\"Kind\":\"Name\"", "\"Kind\":\"name\"")]
    [InlineData("\"Path\":\"Blocked\"", "\"Path\":\"Tor, Blocked\"")]
    [InlineData("\"127.0.0.1:9050\"", "\"127.0.0.1\"")]
    [InlineData("\"127.0.0.1:9050\"", "\"127.1:9050\"")]
    [InlineData("\"AQID\"", "\"AQI\"")]
    public async Task A_value_of_the_wrong_kind_is_refused(string good, string bad)
    {
        var json = Written(new HelperCommand.StartTunnel(Plans.Full, Block: false));
        Assert.Contains(good, json, StringComparison.Ordinal);

        await Assert.ThrowsAsync<InvalidDataException>(() => ReadCommandAsync(Framed(json.Replace(good, bad, StringComparison.Ordinal))));
    }

    [Fact]
    public async Task A_null_inside_a_list_gets_as_far_as_the_check_and_no_further()
    {
        var json = Written(new HelperCommand.StartTunnel(Plans.Full with { Apps = [], Sites = [] }, Block: false));

        async Task<PlanProblem?> CheckWith(string part) =>
            PlanCheck.Check(Assert.IsType<HelperCommand.StartTunnel>(await ReadCommandAsync(Framed(json.Replace($"\"{part}\":[]", $"\"{part}\":[null]", StringComparison.Ordinal)))).Plan);

        Assert.Equal(PlanProblem.App, await CheckWith("Apps"));
        Assert.Equal(PlanProblem.Site, await CheckWith("Sites"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(HelperConnection.MaxMessageBytes + 1)]
    public async Task A_length_outside_the_limit_is_refused_before_anything_is_read(int length)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, length);
        using var pipe = new MemoryStream(bytes);
        using var connection = new HelperConnection(pipe);

        await Assert.ThrowsAsync<InvalidDataException>(() => connection.ReadCommandAsync(Cancel));
        Assert.Equal(4, pipe.Position);
    }

    [Fact]
    public async Task A_message_above_the_limit_is_never_sent()
    {
        using var pipe = new MemoryStream();
        using var connection = new HelperConnection(pipe);

        await Assert.ThrowsAsync<InvalidDataException>(() => connection.SendAsync(new HelperEvent.LogLine(new string('a', HelperConnection.MaxMessageBytes)), Cancel));
        Assert.Equal(0, pipe.Length);
    }

    [Fact]
    public async Task A_closed_pipe_is_no_message_and_half_a_message_is_an_error()
    {
        var whole = Framed("""{"$type":"Quit"}""");

        Assert.Null(await ReadCommandAsync([]));
        Assert.IsType<HelperCommand.Quit>(await ReadCommandAsync(whole));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadCommandAsync(whole[..3]));
        await Assert.ThrowsAsync<InvalidDataException>(() => ReadCommandAsync(whole[..^1]));
    }

    [Fact]
    public async Task Messages_from_several_threads_do_not_mix()
    {
        using var pipe = new SlowStream();
        using var connection = new HelperConnection(pipe);
        await Task.WhenAll(Enumerable.Range(0, 20).Select(number => Task.Run(() => connection.SendAsync(new HelperEvent.LogLine($"line {number}"), Cancel), Cancel)));
        pipe.Position = 0;

        var lines = new List<string>();
        while (await connection.ReadEventAsync(Cancel) is HelperEvent.LogLine line) lines.Add(line.Text);

        Assert.Equal(20, lines.Distinct().Count());
    }

    [Fact]
    public async Task Closing_the_connection_ends_everybody_who_waits_for_a_turn()
    {
        var connection = new HelperConnection(new FullStream());
        var first = connection.SendAsync(new HelperEvent.Done(), Cancel);
        var second = connection.SendAsync(new HelperEvent.Done(), Cancel);
        connection.Dispose();

        await Assert.ThrowsAsync<IOException>(() => first.WaitAsync(TimeSpan.FromSeconds(10), Cancel));
        await Assert.ThrowsAsync<IOException>(() => second.WaitAsync(TimeSpan.FromSeconds(10), Cancel));
    }

    [Fact]
    public async Task Two_versions_can_always_tell_each_other_that_they_do_not_fit()
    {
        Assert.Equal("""{"$type":"Hello","Protocol":1}""", Written(new HelperCommand.Hello(1)));

        using var pipe = new MemoryStream(Framed("""{"$type":"Failed","Problem":"OtherProtocol","Detail":"mine is 2"}"""));
        using var connection = new HelperConnection(pipe);
        Assert.Equal(new HelperEvent.Failed(HelperProblem.OtherProtocol, "mine is 2"), await connection.ReadEventAsync(Cancel));
    }

    [Fact]
    public void Codes_and_logins_stay_out_of_texts()
    {
        Assert.DoesNotContain("one-time", new HelperEvent.Welcome(1, "one-time", State, new Leftovers(false, false, false, false)).ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("a1B2", Plans.Full.Apps[0].ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("c4D5", Plans.Full.ToString(), StringComparison.Ordinal);
    }

    private static string Written(HelperCommand? command) =>
        System.Text.Json.JsonSerializer.Serialize(command, HelperJson.Default.HelperCommand!);

    private static byte[] Framed(string json)
    {
        var text = Encoding.UTF8.GetBytes(json);
        var bytes = new byte[4 + text.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, text.Length);
        text.CopyTo(bytes, 4);
        return bytes;
    }

    private static async Task<HelperCommand?> ReadCommandAsync(byte[] bytes)
    {
        using var pipe = new MemoryStream(bytes);
        using var connection = new HelperConnection(pipe);
        return await connection.ReadCommandAsync(Cancel);
    }

    /// <summary>Takes nothing until it is closed, like a pipe whose other side does not read.</summary>
    private sealed class FullStream : MemoryStream
    {
        private readonly TaskCompletionSource _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => await _closed.Task;

        protected override void Dispose(bool disposing)
        {
            _closed.TrySetException(new IOException("closed"));
            base.Dispose(disposing);
        }
    }

    /// <summary>Lets go of the thread in the middle of a write, as a real pipe does.</summary>
    private sealed class SlowStream : MemoryStream
    {
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            foreach (var part in (ReadOnlyMemory<byte>[])[buffer[..2], buffer[2..]])
            {
                Write(part.Span);
                await Task.Yield();
            }
        }
    }
}
