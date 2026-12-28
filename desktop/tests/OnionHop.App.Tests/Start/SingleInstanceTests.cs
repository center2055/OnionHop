using System.Collections.Concurrent;
using System.IO.Pipes;
using OnionHop.App.Start;
using OnionHop.Tests;

namespace OnionHop.App.Tests.Start;

/// <summary>
/// Not beside the tests that calculate for a long time. On a busy computer they take every thread, and then the first
/// OnionHop does not get one to answer with.
/// </summary>
[CollectionDefinition(nameof(AfterTheOthers), DisableParallelization = true)]
public sealed class AfterTheOthers;

/// <summary>
/// With names that nobody else has, so that no test ever talks to an OnionHop that really runs. A mutex belongs to a
/// thread, so every OnionHop here has its own.
/// </summary>
[Collection(nameof(AfterTheOthers))]
public sealed class SingleInstanceTests
{
    private static readonly TimeSpan ShortPatience = TimeSpan.FromMilliseconds(100);

    private readonly string _name = $"OnionHop.Test.{Guid.NewGuid():N}";
    private readonly BlockingCollection<string> _heard = [];

    /// <summary>In 3.13 it opened a second window when the first one was busy.</summary>
    [Fact]
    public void A_second_start_shows_the_window_of_the_first()
    {
        using var first = new Running(this);
        Assert.Equal(Entry.First, first.Entry);

        Assert.Equal(Entry.Done, Start(instance => instance.Open()));

        Assert.True(_heard.TryTake(out var message, Patience.Limit));
        Assert.Equal("show", message);
    }

    /// <summary>At the logon, or from a shortcut of an older version. The window would jump in front of what the user does.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_second_start_without_a_window_leaves_the_first_alone_and_ends(bool listens)
    {
        using (new Running(this, listens))
        {
            Assert.Equal(Entry.Done, Start(instance => instance.Open(isInTray: true), listens ? Patience.Limit : ShortPatience));
            Assert.Empty(_heard);
        }

        Assert.Equal(Entry.First, Start(instance => instance.Open(isInTray: true)));
    }

    [Fact]
    public void Every_later_start_is_heard()
    {
        using var first = new Running(this);

        for (var i = 0; i < 5; i++) Assert.Equal(Entry.Done, Start(instance => instance.Open()));

        for (var i = 0; i < 5; i++) Assert.True(_heard.TryTake(out _, Patience.Limit));
    }

    /// <summary>A double click on a file, or somebody who is impatient. On Linux only the first one was heard.</summary>
    [Fact]
    public async Task Starts_at_the_same_moment_are_all_heard()
    {
        using var first = new Running(this);

        var starts = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => Start(instance => instance.Open()))));

        Assert.All(starts, entry => Assert.Equal(Entry.Done, entry));
        for (var i = 0; i < 5; i++) Assert.True(_heard.TryTake(out _, Patience.Limit));
    }

    /// <summary>
    /// 3.13: the second start did nothing and ended. Mostly only the window hangs, and the program still takes the message.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_the_first_one_hangs_the_second_opens_a_window_of_its_own(bool listens)
    {
        using var first = new Running(this, listens, hangs: new TaskCompletionSource().Task);

        // A computer that is busy can need more than one try until the message is at the other side at all.
        var isHeard = false;
        for (var tries = 0; tries < (listens ? 50 : 1) && !isHeard; tries++)
        {
            Assert.Equal(Entry.NoAnswer, Start(instance => instance.Open(), ShortPatience));
            isHeard = _heard.TryTake(out _);
        }

        Assert.Equal(listens, isHeard);
    }

    /// <summary>The first start gets its answer from the test, because how long it waits is not what counts here.</summary>
    [Fact]
    public async Task A_window_that_hung_only_for_a_moment_hears_the_next_start()
    {
        using var first = new Running(this, patience: ShortPatience, hangs: new TaskCompletionSource().Task);
        await using var early = await ConnectAsync();
        await early.WriteAsync("show\n"u8.ToArray(), TestContext.Current.CancellationToken);
        Assert.True(_heard.TryTake(out _, Patience.Limit));

        first.Hangs = Task.CompletedTask;

        Assert.Equal(Entry.Done, Start(instance => instance.Open()));
    }

    [Fact]
    public void After_the_first_one_has_ended_or_crashed_the_next_is_the_first()
    {
        using (new Running(this))
        {
        }

        Assert.Equal(Entry.First, Start(instance => instance.Open()));

        // A thread that ends without giving it back is for the system the same as a program that has crashed.
        SingleInstance? lost = null;
        Run(() => lost = Make(Patience.Limit));
        Assert.Equal(Entry.First, Start(instance => instance.Open()));
        GC.KeepAlive(lost);
    }

    /// <summary>The installer replaces the files after that, so it must not hear "done" too early.</summary>
    [Fact]
    public async Task Ending_the_other_one_waits_until_it_is_gone()
    {
        using var first = new Running(this);
        var order = Task.Run(() => Start(instance => instance.ShutDownOther(Patience.Limit)), TestContext.Current.CancellationToken);

        Assert.True(_heard.TryTake(out var message, Patience.Limit));
        Assert.Equal("shutdown", message);
        Assert.False(order.IsCompleted);
        first.Dispose();

        Assert.Equal(Entry.Done, await order.InTimeAsync());
    }

    [Fact]
    public void Ending_the_other_one_fails_when_it_does_not_go_and_works_when_there_is_none()
    {
        Assert.Equal(Entry.First, Start(instance => instance.ShutDownOther(ShortPatience)));

        using var first = new Running(this);
        Assert.Equal(Entry.NoAnswer, Start(instance => instance.ShutDownOther(ShortPatience)));
    }

    /// <summary>Every program on the computer can write there.</summary>
    [Fact]
    public async Task Rubbish_in_the_pipe_and_whoever_says_nothing_do_no_harm()
    {
        using var first = new Running(this, patience: ShortPatience);
        await using (var rubbish = await ConnectAsync()) await rubbish.WriteAsync(new byte[5000], TestContext.Current.CancellationToken).AsTask().ContinueWith(_ => { }, TaskScheduler.Default);
        await using var silent = await ConnectAsync();

        Assert.Equal(Entry.Done, Start(instance => instance.Open()));

        string? message;
        while (_heard.TryTake(out message, Patience.Limit) && message != "show") Assert.True(message.Length <= 64);
        Assert.Equal("show", message);
    }

    private async Task<NamedPipeClientStream> ConnectAsync()
    {
        var pipe = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync((int)Patience.Limit.TotalMilliseconds, TestContext.Current.CancellationToken);
        return pipe;
    }

    private SingleInstance Make(TimeSpan patience) => new(OperatingSystem.IsWindows() ? $"Local\\{_name}" : _name, _name, patience);

    /// <summary>One start of the program that ends again at once.</summary>
    private Entry Start(Func<SingleInstance, Entry> order, TimeSpan? patience = null)
    {
        var entry = Entry.First;
        Run(() =>
        {
            using var instance = Make(patience ?? Patience.Limit);
            entry = order(instance);
        });
        return entry;
    }

    private static void Run(Action work)
    {
        var thread = new Thread(() => work());
        thread.Start();
        thread.Join();
    }

    /// <summary>An OnionHop that runs until it is disposed.</summary>
    private sealed class Running : IDisposable
    {
        private readonly ManualResetEventSlim _end = new();
        private readonly Thread _thread;

        public Running(SingleInstanceTests test, bool listens = true, TimeSpan? patience = null, Task? hangs = null)
        {
            Hangs = hangs ?? Task.CompletedTask;
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                using var instance = test.Make(patience ?? Patience.Limit);
                Entry = instance.Open();
                if (listens) instance.Listen(Take, _ => { });
                ready.Set();
                _end.Wait();
            });
            _thread.Start();
            ready.Wait();

            Task Take(string message)
            {
                // Whoever has heard it can already change what comes next.
                var hangs = Hangs;
                test._heard.Add(message);
                return hangs;
            }
        }

        public Entry Entry { get; private set; }

        /// <summary>Its window has done what the message says as soon as this is over.</summary>
        public Task Hangs { get; set; }

        public void Dispose()
        {
            _end.Set();
            _thread.Join();
        }
    }
}
