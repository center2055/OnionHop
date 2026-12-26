using System.Buffers;
using System.Globalization;
using System.IO.Pipelines;
using System.Text;

namespace OnionHop.Core.Net;

/// <summary>
/// How long the body of a request is. Null: the program does not know it yet and sends the body in chunks, each with its
/// length in front.
/// </summary>
internal sealed record RequestBody(long? Length)
{
    private const int LongestLine = 4096;

    public static RequestBody Of(RequestHead head)
    {
        var codings = head.ValuesOf("Transfer-Encoding").ToList();
        var lengths = head.ValuesOf("Content-Length").ToList();
        if (codings.Count > 0)
        {
            // With both, two programs can read two different requests out of the same bytes.
            var isInChunks = codings[^1].Split(',', StringSplitOptions.TrimEntries)[^1].Equals("chunked", StringComparison.OrdinalIgnoreCase);
            if (lengths.Count > 0 || !isInChunks) throw new RefusedException(ErrorPage.NotUnderstood);
            return new RequestBody(Length: null);
        }

        if (lengths.Count == 0) return new RequestBody(0);
        if (lengths.Count > 1 || !long.TryParse(lengths[0], NumberStyles.None, CultureInfo.InvariantCulture, out var length))
        {
            throw new RefusedException(ErrorPage.NotUnderstood);
        }

        return new RequestBody(length);
    }

    /// <summary>Passes on exactly this body, byte by byte as it came. What follows stays in the reader.</summary>
    public async Task CopyAsync(PipeReader client, Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> send, CancellationToken cancel)
    {
        if (Length is { } length)
        {
            await CopyAsync(client, length, send, cancel).ConfigureAwait(false);
            return;
        }

        long chunk;
        do
        {
            var line = await CopyLineAsync(client, send, cancel).ConfigureAwait(false);
            chunk = SizeIn(line);
            if (chunk > 0) await CopyAsync(client, chunk + "\r\n".Length, send, cancel).ConfigureAwait(false);
        }
        while (chunk > 0);

        // Some programs add more headers at the very end. An empty line closes them.
        while (await CopyLineAsync(client, send, cancel).ConfigureAwait(false) != "")
        {
        }
    }

    private static async Task CopyAsync(PipeReader client, long left, Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> send, CancellationToken cancel)
    {
        while (left > 0)
        {
            var read = await client.ReadAsync(cancel).ConfigureAwait(false);
            var part = read.Buffer.Slice(0, Math.Min(left, read.Buffer.Length));
            left -= part.Length;
            foreach (var memory in part) await send(memory, cancel).ConfigureAwait(false);
            client.AdvanceTo(part.End);
            if (read.IsCompleted && left > 0) throw new EndOfStreamException("The program stopped in the middle of its request.");
        }
    }

    private static async Task<string> CopyLineAsync(PipeReader client, Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> send, CancellationToken cancel)
    {
        while (true)
        {
            var read = await client.ReadAsync(cancel).ConfigureAwait(false);
            if (Find(read.Buffer, out var end) is { } line)
            {
                client.AdvanceTo(end);
                await send(Encoding.Latin1.GetBytes(line + "\r\n"), cancel).ConfigureAwait(false);
                return line;
            }

            var isTooLong = read.Buffer.Length > LongestLine;
            client.AdvanceTo(read.Buffer.Start, read.Buffer.End);
            if (isTooLong || read.IsCompleted) throw new IOException("A chunk of the request has no good beginning.");
        }
    }

    private static string? Find(ReadOnlySequence<byte> buffer, out SequencePosition end)
    {
        var reader = new SequenceReader<byte>(buffer);
        var found = reader.TryReadTo(out ReadOnlySequence<byte> line, "\r\n"u8);
        end = reader.Position;
        return found ? Encoding.Latin1.GetString(line) : null;
    }

    /// <summary>The number is hexadecimal, and notes for the next program can follow it.</summary>
    private static long SizeIn(string line)
    {
        var digits = line.Split(';')[0].TrimEnd(' ', '\t');
        if (digits.Length is 0 or > 15 || !long.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var size))
        {
            throw new IOException("A chunk of the request has no good length.");
        }

        return size;
    }
}
