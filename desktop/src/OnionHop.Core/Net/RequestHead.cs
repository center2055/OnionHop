using System.Buffers;
using System.Collections.Immutable;
using System.IO.Pipelines;
using System.Text;

namespace OnionHop.Core.Net;

internal readonly record struct Header(string Name, string Value)
{
    public bool Is(string name) => Name.Equals(name, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The lines before the body of a request, in their order and with everything that appears twice.</summary>
internal sealed record RequestHead(string Method, string Target, string Version, ImmutableArray<Header> Headers)
{
    /// <summary>Browsers with many cookies need a lot of it.</summary>
    internal const int MostBytes = 64 * 1024;

    private static readonly SearchValues<char> TokenLetters =
        SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!#$%&'*+-.^_`|~");

    /// <summary>Null: the program hung up before it asked for anything.</summary>
    public static async Task<RequestHead?> ReadAsync(PipeReader client, CancellationToken cancel)
    {
        while (true)
        {
            var read = await client.ReadAsync(cancel).ConfigureAwait(false);
            if (Find(read.Buffer, out var end) is { } text)
            {
                client.AdvanceTo(end);
                return Parse(text);
            }

            var isTooLong = read.Buffer.Length > MostBytes;
            client.AdvanceTo(read.Buffer.Start, read.Buffer.End);
            if (isTooLong) throw new RefusedException(ErrorPage.TooLong);
            if (read.IsCompleted) return null;
        }
    }

    /// <summary>
    /// Strict, because every line goes on to the site: if the site reads it in another way than we do, one request can
    /// hide another.
    /// </summary>
    internal static RequestHead Parse(string text)
    {
        var lines = text.Split("\r\n");
        if (lines[0].Split(' ') is not [var method, { Length: > 0 } target, ("HTTP/1.0" or "HTTP/1.1") and var version]
            || !IsToken(method) || target.Any(IsControl))
        {
            throw new RefusedException(ErrorPage.NotUnderstood);
        }

        return new RequestHead(method, target, version, [.. lines.Skip(1).Select(ParseHeader)]);
    }

    public IEnumerable<string> ValuesOf(string name) => Headers.Where(header => header.Is(name)).Select(header => header.Value);

    private static string? Find(ReadOnlySequence<byte> buffer, out SequencePosition end)
    {
        var reader = new SequenceReader<byte>(buffer);
        var found = reader.TryReadTo(out ReadOnlySequence<byte> head, "\r\n\r\n"u8);
        end = reader.Position;

        // Latin1 keeps every byte as it is, whatever a program means by it.
        return found ? Encoding.Latin1.GetString(head) : null;
    }

    private static Header ParseHeader(string line)
    {
        var colon = line.IndexOf(':');
        if (colon < 0 || !IsToken(line[..colon]) || line.Any(IsControl)) throw new RefusedException(ErrorPage.NotUnderstood);
        return new Header(line[..colon], line[(colon + 1)..].Trim(' ', '\t'));
    }

    private static bool IsToken(string text) => text.Length > 0 && !text.AsSpan().ContainsAnyExcept(TokenLetters);

    private static bool IsControl(char letter) => letter is (< ' ' and not '\t') or '\u007f';
}
