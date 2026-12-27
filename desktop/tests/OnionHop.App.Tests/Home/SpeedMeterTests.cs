using OnionHop.App.Home;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Tests.Home;

/// <summary>The speed beside the amounts.</summary>
public sealed class SpeedMeterTests
{
    private static readonly DateTimeOffset Noon = Homes.Noon;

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
}
