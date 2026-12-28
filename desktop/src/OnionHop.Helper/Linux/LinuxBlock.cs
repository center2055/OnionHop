using System.Text.Json;
using System.Text.Json.Serialization;
using OnionHop.Tunnel;

namespace OnionHop.Helper.Linux;

/// <summary>
/// The block of Linux: the whole computer, because no firewall here knows the program behind a packet. The tunnel program is
/// known by its group, and the adapter by its name.
/// </summary>
/// <param name="firewalls">The better one first.</param>
/// <param name="noteFile">Tells the next helper, and everybody who is not root, that the block stands and how.</param>
/// <param name="isOurs">Whether this helper is the one that may change something. The block of another one is only looked at.</param>
internal sealed class LinuxBlock(IReadOnlyList<IFirewall> firewalls, string noteFile, Func<bool> isOurs) : IBlock, IDisposable
{
    /// <summary>The rules hold the name of the adapter, so every number is as good.</summary>
    private const ulong KnownByName = 1;

    private readonly Lock _oneAtATime = new();
    private bool _isWatched;
    private IDisposable? _watch;
    private string? _touched;

    public void Set(BlockRequest request)
    {
        if (request.Only is not null) throw new HelperException(HelperProblem.BlockNotConfirmed, "Linux has no block for only some apps.");
        lock (_oneAtATime)
        {
            var firewall = firewalls.FirstOrDefault(firewall => firewall.Works())
                ?? throw new HelperException(HelperProblem.NoFirewallTool, "Neither nftables nor iptables works on this computer.");

            // First, or a helper that is ended right here would leave a block of which nobody knows.
            Write(new BlockNote(firewall.Name, request, ""));
            Put(firewall, request);

            // One of the other kind, from before that tool was there or gone.
            foreach (var other in firewalls.Where(other => other != firewall && other.Works() && other.ReadBlock() is not null)) other.RemoveBlock();
            Watch(firewall);
        }
    }

    /// <summary>Also says once that somebody had taken it away, if it was put back at once.</summary>
    public BlockReport Read()
    {
        lock (_oneAtATime)
        {
            var note = ReadNote();
            foreach (var firewall in firewalls.Where(firewall => firewall.Works()))
            {
                if (firewall.ReadBlock() is not { } now) continue;
                var problems = new List<string>(now.Problems);
                if (note is null) problems.Add("Nobody has written down what it should be.");
                else if (note.Listing != now.Text) problems.Add("Its rules are not those that were put up.");
                if (_touched is { } touched) problems.Add(touched);
                _touched = null;
                if (problems.Count == 0 && isOurs()) Watch(firewall);
                return new(problems.Count == 0 ? BlockState.On : BlockState.Damaged, note?.Request, problems);
            }

            return BlockReport.None;
        }
    }

    public void Remove()
    {
        lock (_oneAtATime)
        {
            StopWatching();
            foreach (var firewall in firewalls.Where(firewall => firewall.Works())) firewall.RemoveBlock();
            File.Delete(noteFile);
        }
    }

    public ulong FindAdapter(string name) => Directory.Exists($"/sys/class/net/{name}") ? KnownByName : 0;

    /// <summary>The block closes what this computer passes on. A machine that sits directly on the network adapter is a computer of its own.</summary>
    public Task<bool> CloseHomeOfMachinesAsync(CancellationToken cancel) => Task.FromResult(false);

    public Task OpenHomeOfMachinesAsync() => Task.CompletedTask;

    /// <summary>Ends the watching. The block stays.</summary>
    public void Dispose()
    {
        lock (_oneAtATime) StopWatching();
    }

    private void Watch(IFirewall firewall)
    {
        if (_isWatched) return;
        _isWatched = true;
        _watch = firewall.Watch(() => Touched(firewall));
    }

    private void StopWatching()
    {
        (_isWatched, _touched) = (false, null);
        _watch?.Dispose();
        _watch = null;
    }

    /// <summary>Other programs empty the whole firewall, such as the service of nftables when it starts. So it comes back at once.</summary>
    private void Touched(IFirewall firewall)
    {
        lock (_oneAtATime)
        {
            if (!_isWatched || ReadNote() is not { } note) return;
            try
            {
                if (firewall.ReadBlock() is { Problems.Count: 0 } now && now.Text == note.Listing) return;
                _touched = "Another program had changed it. It was put back at once.";
                Put(firewall, note.Request);
            }
            catch (IOException)
            {
                // The next look finds it and says so.
            }
        }
    }

    private void Put(IFirewall firewall, BlockRequest request)
    {
        firewall.PutBlock(request.AllowLocalNetwork);
        if (firewall.ReadBlock() is not { Problems.Count: 0 } listing) throw new IOException($"{firewall.Name} has taken the rules, but they do not stand.");
        Write(new BlockNote(firewall.Name, request, listing.Text));
    }

    private void Write(BlockNote note)
    {
        var copy = noteFile + ".new";
        File.WriteAllText(copy, JsonSerializer.Serialize(note, BlockNoteJson.Default.BlockNote));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(copy, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        File.Move(copy, noteFile, overwrite: true);
    }

    private BlockNote? ReadNote()
    {
        try
        {
            return File.Exists(noteFile) ? JsonSerializer.Deserialize(File.ReadAllText(noteFile), BlockNoteJson.Default.BlockNote) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <param name="Firewall">Only for people who read the file.</param>
/// <param name="Request">What was asked for.</param>
/// <param name="Listing">How the firewall lists it when it is whole. Empty: it was just being put up.</param>
internal sealed record BlockNote(string Firewall, BlockRequest Request, string Listing);

[JsonSerializable(typeof(BlockNote))]
internal sealed partial class BlockNoteJson : JsonSerializerContext;
