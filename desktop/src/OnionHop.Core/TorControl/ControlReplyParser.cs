using System.Globalization;

namespace OnionHop.Core.TorControl;

/// <summary>
/// Puts the lines of the control port together to whole replies. The sign behind the code says how it goes on: a blank is
/// the last line, a minus is followed by more, and behind a plus comes a block of data that ends with a line of one dot. In
/// that block a line can look like the end of a reply, so nothing else tells where a reply ends.
/// </summary>
internal sealed class ControlReplyParser
{
    // Apart, so that an event never gets into an answer.
    private readonly List<ControlLine> _answer = [];
    private readonly List<ControlLine> _event = [];
    private List<ControlLine>? _blockOf;
    private string _blockTitle = "";
    private List<string> _block = [];

    /// <summary>Takes the next line. Gives the reply that ends with it, or null.</summary>
    /// <exception cref="FormatException">This is not Tor, or a line is lost. There is no way back into step.</exception>
    public ControlReply? Take(string line)
    {
        if (_blockOf is { } owner)
        {
            if (line != ".")
            {
                // Tor doubles a dot at the beginning of a line.
                _block.Add(line.StartsWith('.') ? line[1..] : line);
                return null;
            }

            owner.Add(new ControlLine(_blockTitle, string.Join('\n', _block)));
            (_blockOf, _block) = (null, []);
            return null;
        }

        if (line.Length < 4 || !int.TryParse(line.AsSpan(0, 3), NumberStyles.None, CultureInfo.InvariantCulture, out var code))
        {
            throw new FormatException("A line without a code on the control port.");
        }

        var parts = code >= 600 ? _event : _answer;
        var text = line[4..];
        switch (line[3])
        {
            case '-':
                parts.Add(new ControlLine(text));
                return null;
            case '+':
                (_blockOf, _blockTitle) = (parts, text);
                return null;
            case ' ':
                var reply = new ControlReply(code, [.. parts, new ControlLine(text)]);
                parts.Clear();
                return reply;
            default:
                throw new FormatException("An unknown sign behind a code on the control port.");
        }
    }
}
