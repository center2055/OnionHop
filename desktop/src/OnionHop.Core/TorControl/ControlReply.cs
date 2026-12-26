using System.Collections.Immutable;

namespace OnionHop.Core.TorControl;

/// <summary>An answer of Tor or something that it tells by itself. The code is that of the last line.</summary>
internal sealed record ControlReply(int Code, ImmutableArray<ControlLine> Lines)
{
    public bool IsOk => Code == 250;

    /// <summary>Tor was not asked.</summary>
    public bool IsEvent => Code is >= 600 and < 700;

    /// <summary>For reasons and the log. Not cleaned: a refused line can still name a bridge.</summary>
    public string Text => string.Join("; ", Lines.Select(line => line.Text));

    /// <summary>What GETINFO found for this key. Null if the answer does not have it.</summary>
    public string? Value(string key) => Lines
        .Where(line => line.Text.StartsWith(key, StringComparison.Ordinal) && line.Text.AsSpan(key.Length) is ['=', ..])
        .Select(line => line.Data ?? line.Text[(key.Length + 1)..])
        .FirstOrDefault();
}

/// <summary>One line without its code. The data is the block of more lines that can follow it.</summary>
internal sealed record ControlLine(string Text, string? Data = null);
