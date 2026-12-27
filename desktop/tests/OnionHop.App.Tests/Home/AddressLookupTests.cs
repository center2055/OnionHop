using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Time.Testing;
using OnionHop.App.Home;
using OnionHop.App.Start;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Tests.Home;

/// <summary>What stands behind the card with the address and behind the speed.</summary>
public sealed class AddressLookupTests
{
    private static readonly DateTimeOffset Noon = Homes.Noon;

    private readonly FakeOutside _outside = new("", new FirstOpening(IsNew: false, Taken: null));
    private readonly FakeTimeProvider _time = new();

    [Theory]
    [InlineData("""{"IsTor":true,"IP":"192.0.2.44"}""", "192.0.2.44")]
    [InlineData("192.0.2.44\n", "192.0.2.44")]
    [InlineData("2001:DB8::1", "2001:db8::1")]
    [InlineData("<html>Please sign in to the network of this hotel</html>", null)]
    [InlineData("""{"IP":7}""", null)]
    [InlineData("""{"IP":""", null)]
    [InlineData("44", null)]
    [InlineData("", null)]
    public void Only_a_real_address_counts(string answer, string? address) => Assert.Equal(address, AddressLookup.AddressIn(answer));

    [Fact]
    public async Task The_next_server_is_asked_when_one_does_not_answer()
    {
        _outside.Answer = server => server.Host == "icanhazip.com" ? HomeViewModelTests.Says("192.0.2.44") : new HttpResponseMessage(HttpStatusCode.Forbidden);

        Assert.Equal("192.0.2.44", await Look().FindAsync(9050, TestContext.Current.CancellationToken));
        Assert.Equal(["9050 https://check.torproject.org/api/ip", "9050 https://api.ipify.org/", "9050 https://icanhazip.com/"], _outside.Asked);
    }

    [Fact]
    public async Task A_server_that_says_nothing_is_not_waited_for_forever()
    {
        _outside.Thinking = new TaskCompletionSource().Task;

        var looking = Look().FindAsync(null, TestContext.Current.CancellationToken);
        for (var i = 0; i < 3; i++)
        {
            Assert.False(looking.IsCompleted);
            _time.Advance(AddressLookup.Patience);
        }

        Assert.Null(await looking);
    }

    [Fact]
    public async Task Nobody_is_asked_any_more_when_nobody_wants_to_know()
    {
        _outside.Thinking = new TaskCompletionSource().Task;
        using var stop = new CancellationTokenSource();
        var looking = Look().FindAsync(null, stop.Token);

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => looking);
        Assert.Single(_outside.Asked);
    }

    /// <summary>
    /// When Tor stops, its port is gone and nobody wants the answer any more, both at once. The first news waits for the
    /// thread of the window and arrives there after the second. The app ended because of it.
    /// </summary>
    [Fact]
    public async Task A_question_that_breaks_off_with_the_connection_is_only_forgotten()
    {
        var thinking = new TaskCompletionSource();
        _outside.Thinking = thinking.Task;
        using var stop = new CancellationTokenSource();
        var window = new BusyWindow();
        var looking = window.Begin(() => Look().FindAsync(9050, stop.Token));

        await Task.Run(() => thinking.SetException(new HttpRequestException("The proxy is gone.")), TestContext.Current.CancellationToken);
        await stop.CancelAsync();
        window.GoOn();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => looking);
        Assert.Single(_outside.Asked);
    }

    [Fact]
    public void The_speed_is_that_of_the_last_seconds()
    {
        var meter = new SpeedMeter();
        Assert.Equal((0, 0), meter.Take(new TrafficCount(5_000_000, 0), Noon));
        Assert.Equal((1000, 10), meter.Take(new TrafficCount(5_001_000, 10), Noon.AddSeconds(1)));

        // The engine tells the same number twice and then more. Without the few seconds the speed would jump to zero.
        Assert.Equal((500, 5), meter.Take(new TrafficCount(5_001_000, 10), Noon.AddSeconds(2)));
        for (var second = 3; second < 9; second++) meter.Take(new TrafficCount(5_001_000, 10), Noon.AddSeconds(second));
        Assert.Equal((0, 0), meter.Take(new TrafficCount(5_001_000, 10), Noon.AddSeconds(9)));
    }

    [Fact]
    public void An_engine_that_starts_again_has_no_speed_below_zero()
    {
        var meter = new SpeedMeter();
        meter.Take(new TrafficCount(5_000_000, 900), Noon);

        Assert.Equal((0, 0), meter.Take(new TrafficCount(10, 10), Noon.AddSeconds(1)));
        Assert.Equal((990, 0), meter.Take(new TrafficCount(1000, 10), Noon.AddSeconds(2)));
        Assert.Equal((0, 0), meter.Take(null, Noon.AddSeconds(3)));
    }

    [Fact]
    public void The_list_of_the_countries_holds_only_those_with_exits()
    {
        var exits = ExitCountries.Read();

        Assert.True(exits.Count > 30);
        Assert.All(exits, country => Assert.True(country is { Value: > 0, Key: [>= 'A' and <= 'Z', >= 'A' and <= 'Z'] }));
        Assert.Contains("DE", exits.Keys);
    }

    private AddressLookup Look() => new(_outside.Parts.Web, _time);

    /// <summary>What comes back to the thread of the window waits until the test lets it go on.</summary>
    private sealed class BusyWindow : SynchronizationContext
    {
        private readonly ConcurrentQueue<Action> _waiting = new();

        public Task<string?> Begin(Func<Task<string?>> work) => On(work);

        public void GoOn() => On(() =>
        {
            while (_waiting.TryDequeue(out var next)) next();
            return true;
        });

        public override void Post(SendOrPostCallback d, object? state) => _waiting.Enqueue(() => d(state));

        private T On<T>(Func<T> work)
        {
            var before = Current;
            SetSynchronizationContext(this);
            try
            {
                return work();
            }
            finally
            {
                SetSynchronizationContext(before);
            }
        }
    }
}
