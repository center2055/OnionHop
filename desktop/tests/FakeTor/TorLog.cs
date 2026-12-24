using System.Globalization;
using FakeTor.Scripts;

namespace FakeTor;

/// <summary>Writes the lines that Tor prints, and sends them to controllers that asked for NOTICE, WARN or ERR.</summary>
internal sealed class TorLog(TextWriter output, TimeProvider time, Action<string, string> raise)
{
    private readonly Lock _gate = new();
    private readonly List<string> _lines = [];

    /// <summary>The lowest level that is printed. Null prints nothing.</summary>
    public LogLevel? Threshold { get; set; } = LogLevel.Notice;

    public IReadOnlyList<string> Lines
    {
        get
        {
            lock (_gate)
                return [.. _lines];
        }
    }

    public void Notice(string text) => Write(LogLevel.Notice, text);

    public void Warn(string text) => Write(LogLevel.Warn, text);

    public void Error(string text) => Write(LogLevel.Err, text);

    public void Write(LogLevel level, string text)
    {
        if (level >= Threshold)
        {
            string line = $"{time.GetLocalNow().ToString("MMM dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} [{level.ToString().ToLowerInvariant()}] {text}";
            lock (_gate)
            {
                _lines.Add(line);
                output.WriteLine(line);
            }
        }
        raise(level.ToString().ToUpperInvariant(), text);
    }
}
