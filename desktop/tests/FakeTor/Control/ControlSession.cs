using System.Buffers;
using System.IO.Pipelines;
using System.Net.Sockets;
using System.Text;
using System.Threading.Channels;

namespace FakeTor.Control;

/// <summary>One controller. Replies and events leave in one row, so an event never lands inside of a reply.</summary>
internal sealed class ControlSession
{
    private readonly FakeTorProcess _tor;
    private readonly Socket _socket;
    private readonly ControlLogin _login;
    private readonly ControlCommands _commands;
    private readonly Channel<string> _out = Channel.CreateUnbounded<string>();
    private List<string>? _held;
    private bool _isOver;

    public ControlSession(FakeTorProcess tor, Socket socket)
    {
        _tor = tor;
        _socket = socket;
        _login = new(tor);
        _commands = new(tor, this);
    }

    /// <summary>Tor ends together with this connection.</summary>
    public bool IsOwner { get; set; }

    /// <summary>The events that this controller wants.</summary>
    public IReadOnlySet<string> Events { get; set; } = new HashSet<string>();

    public async Task RunAsync(CancellationToken cancel)
    {
        await using var stream = new NetworkStream(_socket, ownsSocket: true);
        var writing = WriteAsync(stream);
        _tor.Add(this);
        try
        {
            var reader = PipeReader.Create(stream);
            while (!_isOver && await ReadLineAsync(reader, cancel) is { } line)
            {
                if (line.StartsWith('+'))
                    while (await ReadLineAsync(reader, cancel) is not (null or "."))
                    {
                        // The body of a command with more lines. No command that FakeTor knows needs one.
                    }
                Run(line);
            }
        }
        finally
        {
            _tor.Remove(this);
            _out.Writer.Complete();
            await Task.WhenAny(writing, Task.Delay(LastWords.Patience, CancellationToken.None));
            await LastWords.CloseAsync(_socket, stream, cancel);
        }
    }

    public void Notify(string type, string text)
    {
        if (!Events.Contains(type))
            return;
        if (_held is null)
            _out.Writer.TryWrite(text);
        else
            _held.Add(text);
    }

    /// <summary>Everything that happens because of a command is told after its reply, as in Tor.</summary>
    private void Run(string line)
    {
        lock (_tor.Gate)
        {
            _held = [];
            _out.Writer.TryWrite(Answer(line));
            foreach (string text in _held)
                _out.Writer.TryWrite(text);
            _held = null;
        }
    }

    private string Answer(string line)
    {
        if (_tor.TakeScriptedAnswer(line) is { } scripted)
        {
            _isOver = scripted.ThenClose;
            return scripted.Reply;
        }

        string[] words = line.Split(' ', 2);
        string verb = words[0].ToUpperInvariant();
        string arguments = words.Length > 1 ? words[1].Trim() : "";
        string? reply = verb switch
        {
            "QUIT" => null,
            "PROTOCOLINFO" => _login.ProtocolInfo(arguments),
            "AUTHCHALLENGE" when !_login.IsDone => _login.Challenge(arguments),
            "AUTHENTICATE" => _login.Authenticate(arguments),
            _ => _login.IsDone ? _commands.Run(verb, arguments) : null,
        };
        // Before the login Tor forgives nothing: it closes after the first wrong word.
        _isOver = verb == "QUIT" || reply is null || (!_login.IsDone && !reply.StartsWith("250", StringComparison.Ordinal));
        return reply ?? (verb == "QUIT" ? ControlText.End(250, "closing connection") : ControlText.End(514, "Authentication required."));
    }

    private async Task WriteAsync(NetworkStream stream)
    {
        try
        {
            await foreach (string text in _out.Reader.ReadAllAsync())
                await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The controller is gone. The reading side sees the same.
        }
    }

    private static async Task<string?> ReadLineAsync(PipeReader reader, CancellationToken cancel)
    {
        while (true)
        {
            var read = await reader.ReadAsync(cancel);
            if (read.Buffer.PositionOf((byte)'\n') is { } end)
            {
                string line = Encoding.UTF8.GetString(read.Buffer.Slice(0, end));
                reader.AdvanceTo(read.Buffer.GetPosition(1, end));
                return line.EndsWith('\r') ? line[..^1] : line;
            }
            reader.AdvanceTo(read.Buffer.Start, read.Buffer.End);
            if (read.IsCompleted)
                return null;
        }
    }
}
