using Microsoft.Extensions.Time.Testing;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Start;
using OnionHop.Core.Connecting;

namespace OnionHop.App.Tests.Shell;

public sealed class SnapshotSourceTests : IDisposable
{
    private readonly FakeTimeProvider _time = new();
    private readonly Queue<Action> _window = new();
    private readonly List<long> _shown = [];
    private readonly SnapshotSource _source;

    public SnapshotSourceTests()
    {
        _source = new SnapshotSource(Version(0), _time, _window.Enqueue);
        _source.Changed += now => _shown.Add(now.Version);
    }

    public void Dispose() => _source.Dispose();

    [Fact]
    public void The_first_change_is_shown_at_once_but_on_the_thread_of_the_window()
    {
        _source.Take(Version(1));
        Assert.Equal((0, 1), (_source.Current.Version, _window.Count));

        LetWindowWork();
        Assert.Equal([1], _shown);
    }

    [Fact]
    public void At_most_eight_in_a_second_and_always_the_last_one()
    {
        for (var i = 1; i <= 1000; i++)
        {
            _source.Take(Version(i));
            LetWindowWork();
            _time.Advance(TimeSpan.FromMilliseconds(1));
        }

        _time.Advance(SnapshotSource.Pause);
        LetWindowWork();

        Assert.InRange(_shown.Count, 7, 9);
        Assert.Equal((1000, 1000), (_shown[^1], _source.Current.Version));
    }

    /// <summary>The window is busy. Whatever comes meanwhile must not lie there waiting for it.</summary>
    [Fact]
    public void A_window_that_hangs_gets_only_the_last_one_later()
    {
        for (var i = 1; i <= 50; i++)
        {
            _source.Take(Version(i));
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Single(_window);
        LetWindowWork();
        Assert.Equal([50], _shown);
    }

    /// <summary>Two threads of the connection tell at the same moment, and the slower one has the older state.</summary>
    [Fact]
    public void An_older_state_does_not_take_the_place_of_a_newer_one()
    {
        _source.Take(Version(2));
        _source.Take(Version(1));
        LetWindowWork();

        Assert.Equal([2], _shown);
    }

    /// <summary>The user clicks a moment after the connection has told something, and the wish is refused at once.</summary>
    [Fact]
    public void A_refusal_is_shown_also_if_newer_news_are_on_their_way()
    {
        _source.Take(Version(1));
        LetWindowWork();
        _source.Take(Version(2) with { CleanUpNeeded = true });
        _source.Take(Snapshots.Failed.State);
        _time.Advance(SnapshotSource.Pause);
        LetWindowWork();

        Assert.IsType<ConnectionState.Failed>(_source.Current.State);
        Assert.Equal((2, true), (_source.Current.Version, _source.Current.CleanUpNeeded));
    }

    /// <summary>The clean up at the start can end in just that moment, and nobody would tell the window of it again.</summary>
    [Fact]
    public void Nothing_is_lost_between_the_first_look_and_the_first_news()
    {
        var connection = new FakeConnection();
        connection.BeforeSomeoneListens = () => connection.Tell(Snapshots.Connected);

        using var source = SnapshotSource.Of(connection, _time, _window.Enqueue);
        LetWindowWork();

        Assert.IsType<ConnectionState.Connected>(source.Current.State);
    }

    [Fact]
    public void Nothing_comes_twice()
    {
        _source.Take(Version(1));
        LetWindowWork();
        _time.Advance(TimeSpan.FromMinutes(1));
        LetWindowWork();

        Assert.Equal([1], _shown);
    }

    private static Snapshot Version(int number) => Snapshot.Off with { Version = number };

    private void LetWindowWork()
    {
        while (_window.TryDequeue(out var work)) work();
    }
}
