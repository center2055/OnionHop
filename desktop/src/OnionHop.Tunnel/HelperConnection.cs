using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace OnionHop.Tunnel;

/// <summary>
/// The talk between app and helper over a pipe or socket: four bytes for the length, then one message as JSON. Whoever gets
/// something it does not understand ends the connection, because a helper that guesses is a danger.
/// </summary>
public sealed class HelperConnection(Stream stream) : IDisposable
{
    /// <summary>
    /// Goes up with every change of a message. Hello and Failed themselves never change, or two versions could not tell
    /// each other that they do not fit.
    /// </summary>
    public const int Protocol = 1;

    /// <summary>Room for a plan with all its site lists.</summary>
    public const int MaxMessageBytes = 16 * 1024 * 1024;

    private const int LengthBytes = sizeof(int);

    // The helper reports from several threads, and half a message inside another one would end the connection.
    // Never disposed: that would forget the threads that wait for their turn, and they would wait forever.
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    /// <summary>Once this was cancelled the connection is of no use any more: half a message may have left.</summary>
    public Task SendAsync(HelperCommand command, CancellationToken cancel) => WriteAsync(command, HelperJson.Default.HelperCommand, cancel);

    /// <inheritdoc cref="SendAsync(HelperCommand, CancellationToken)"/>
    public Task SendAsync(HelperEvent happened, CancellationToken cancel) => WriteAsync(happened, HelperJson.Default.HelperEvent, cancel);

    /// <summary>Null: the other side is gone. Once this was cancelled the connection is of no use any more: half a message may be read.</summary>
    /// <exception cref="InvalidDataException">The other side does not speak this language.</exception>
    public Task<HelperCommand?> ReadCommandAsync(CancellationToken cancel) => ReadAsync(HelperJson.Default.HelperCommand, cancel);

    /// <inheritdoc cref="ReadCommandAsync"/>
    public Task<HelperEvent?> ReadEventAsync(CancellationToken cancel) => ReadAsync(HelperJson.Default.HelperEvent, cancel);

    public void Dispose() => stream.Dispose();

    private async Task WriteAsync<T>(T message, JsonTypeInfo<T> kind, CancellationToken cancel)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(message, kind);
        if (json.Length > MaxMessageBytes) throw new InvalidDataException($"A message of {json.Length} bytes is too long.");

        var framed = new byte[LengthBytes + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(framed, json.Length);
        json.CopyTo(framed, LengthBytes);

        await _oneAtATime.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(framed, cancel).ConfigureAwait(false);
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    private async Task<T?> ReadAsync<T>(JsonTypeInfo<T> kind, CancellationToken cancel) where T : class
    {
        var length = new byte[LengthBytes];
        var read = await stream.ReadAtLeastAsync(length, LengthBytes, throwOnEndOfStream: false, cancel).ConfigureAwait(false);
        if (read == 0) return null;

        // Checked before a single byte is set aside for the message.
        var bytes = BinaryPrimitives.ReadInt32LittleEndian(length);
        if (read < LengthBytes || bytes is <= 0 or > MaxMessageBytes) throw new InvalidDataException("The other side sent no valid length.");

        try
        {
            var json = new byte[bytes];
            await stream.ReadExactlyAsync(json, cancel).ConfigureAwait(false);
            return JsonSerializer.Deserialize(json, kind) ?? throw new InvalidDataException("The other side sent an empty message.");
        }
        catch (Exception error) when (error is EndOfStreamException or JsonException or NotSupportedException)
        {
            throw new InvalidDataException("The other side sent a message that this version does not know.", error);
        }
    }
}
