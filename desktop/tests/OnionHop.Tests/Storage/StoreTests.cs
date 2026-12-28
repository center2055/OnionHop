using System.Collections.Concurrent;
using Microsoft.Extensions.Time.Testing;
using OnionHop.Core.Storage;

namespace OnionHop.Tests.Storage;

/// <summary>The disk is a variable here, so that a test can break it. Every letter is one change.</summary>
public sealed class StoreTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("onionhop-test-");
    private readonly ConcurrentQueue<string> _log = new();
    private readonly ConcurrentQueue<string> _changes = new();
    private volatile string? _disk = "a";
    private volatile bool _isFull;
    private volatile bool _isLocked;
    private readonly FolderLock _turns;
    private Action _whileSaving = () => { };

    public StoreTests() => _turns = new FolderLock(_folder.FullName, TimeProvider.System);

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task A_change_counts_at_once_and_is_saved_behind_it()
    {
        var store = Open();

        store.Update(text => text + "b");
        Assert.Equal("ab", store.Current);
        store.Update(text => text);
        Assert.True(await store.SavedAsync());

        Assert.Equal("ab", _disk);
        Assert.Equal(["ab"], _changes);
    }

    [Fact]
    public async Task The_last_change_is_never_lost_since_2_4_4()
    {
        await using (var store = Open())
        {
            Parallel.For(0, 200, _ => store.Update(text => text + "b"));
            store.Update(text => text + "c");
        }

        Assert.Equal('a' + new string('b', 200) + 'c', _disk);
    }

    [Fact]
    public async Task A_change_during_a_save_is_neither_lost_nor_undone_for_a_moment()
    {
        var store = Open();
        _whileSaving = () =>
        {
            _whileSaving = () => { };
            store.Update(text => text + "c");
        };

        store.Update(text => text + "b");
        await store.SavedAsync();

        // The second change comes in the middle of the first save, so only now it is certainly saved too.
        Assert.True(await store.SavedAsync());
        Assert.Equal("abc", _disk);
        Assert.Equal("abc", store.Current);
        Assert.Equal(2, _changes.Count);
        Assert.DoesNotContain("ab", _changes.Skip(1));
    }

    [Fact]
    public async Task What_another_program_has_saved_meanwhile_stays()
    {
        var store = Open();
        _disk = "ax";

        store.Update(text => text + "b");
        await store.SavedAsync();

        Assert.Equal("axb", _disk);
        Assert.Equal("axb", store.Current);
        Assert.Equal(2, _changes.Count);
        Assert.Equal("axb", _changes.Last());
    }

    [Fact]
    public async Task A_full_disk_costs_nothing_but_time()
    {
        var store = Open();
        _isFull = true;
        store.Update(text => text + "b");
        Assert.False(await store.SavedAsync());
        Assert.Equal("ab", store.Current);
        Assert.Equal("a", _disk);

        _isFull = false;
        store.Update(text => text + "c");
        Assert.True(await store.SavedAsync());
        Assert.Equal("abc", _disk);
        Assert.All(_log, line => Assert.Contains("IOException", line, StringComparison.Ordinal));
    }

    /// <summary>A full disk must not hold up the end of the program once for each change.</summary>
    [Fact]
    public async Task Many_changes_at_once_are_tried_together()
    {
        var store = Open();
        _isFull = true;
        using (await _turns.EnterAsync())
        {
            for (var i = 0; i < 100; i++) store.Update(text => text + "b");
        }

        Assert.False(await store.SavedAsync());
        Assert.InRange(_log.Count, 1, 3);

        _isFull = false;
        Assert.True(await store.SavedAsync());
        Assert.Equal('a' + new string('b', 100), _disk);
    }

    /// <summary>A virus scanner looks into a file right after it was written. The last save has no next one that could try it again.</summary>
    [Fact]
    public async Task A_file_that_is_held_for_a_moment_costs_no_change()
    {
        var tries = 0;
        _whileSaving = () =>
        {
            if (++tries < 4) throw new UnauthorizedAccessException();
        };

        await using (var store = Open()) store.Update(text => text + "b");

        Assert.Equal("ab", _disk);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_does_not_stop_the_start_and_is_not_overwritten()
    {
        _isLocked = true;
        var store = Open();
        Assert.Equal("", store.Current);

        store.Update(text => text + "b");
        Assert.False(await store.SavedAsync());
        _isLocked = false;
        Assert.True(await store.SavedAsync());

        Assert.Equal("ab", _disk);
        Assert.Equal("ab", store.Current);
    }

    [Fact]
    public async Task A_file_that_is_lost_while_OnionHop_runs_is_written_again()
    {
        var store = Open();
        store.Update(text => text + "b");
        await store.SavedAsync();
        _disk = null;

        store.Update(text => text + "c");
        await store.SavedAsync();

        Assert.Equal("abc", _disk);
    }

    [Fact]
    public async Task A_listener_that_throws_does_not_stop_the_saving()
    {
        var store = Open();
        store.Changed += () => throw new InvalidOperationException();
        _disk = "ax";

        Assert.Throws<InvalidOperationException>(() => store.Update(text => text + "b"));
        Assert.True(await store.SavedAsync());
        Assert.Equal("axb", _disk);
    }

    [Fact]
    public async Task Only_one_program_writes_at_a_time()
    {
        var time = new FakeTimeProvider();
        var folder = new FolderLock(_folder.FullName, time);
        var first = await folder.EnterAsync();
        var second = new FolderLock(_folder.FullName, time).EnterAsync();
        Assert.False(second.IsCompleted);

        first.Dispose();
        time.Advance(TimeSpan.FromSeconds(1));
        using (await second.InTimeAsync())
        {
            var third = folder.EnterAsync();
            time.Advance(TimeSpan.FromSeconds(6));
            await Assert.ThrowsAsync<IOException>(() => third);
        }
    }

    private Store<string> Open()
    {
        var store = new Store<string>(
            _turns,
            "",
            () => _isLocked ? throw new IOException() : _disk,
            text =>
            {
                _whileSaving();
                _disk = _isFull ? throw new IOException() : text;
            },
            _log.Enqueue);
        store.Changed += () => _changes.Enqueue(store.Current);
        return store;
    }
}
