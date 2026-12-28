using OnionHop.Tunnel;

namespace OnionHop.Helper;

/// <summary>
/// The block of one system. It stands without a program of ours, so nothing that ends takes it away, and it is gone after a
/// restart of the computer. A call that fails throws an <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.
/// </summary>
internal interface IBlock
{
    /// <summary>Puts it up or replaces it. There is no moment without one in between.</summary>
    void Set(BlockRequest request);

    /// <summary>Asks the system and remembers nothing.</summary>
    BlockReport Read();

    /// <summary>Also one of another version, and also when there is none.</summary>
    void Remove();

    /// <summary>By this number the block knows it. 0: there is no such adapter.</summary>
    ulong FindAdapter(string name);

    /// <summary>
    /// Virtual machines get past the block to devices at home. This closes that way for them until it is opened again. False:
    /// there are no such machines on this computer.
    /// </summary>
    Task<bool> CloseHomeOfMachinesAsync(CancellationToken cancel);

    /// <summary>Also when it is open.</summary>
    Task OpenHomeOfMachinesAsync();
}

/// <summary>What the system says about the block.</summary>
/// <param name="State">On only if every part is there and says what it should.</param>
/// <param name="Request">What was asked for when it was put up. Null: there is no block, or nobody can read it any more.</param>
/// <param name="Problems">Which parts are wrong, in English and only for the log.</param>
internal sealed record BlockReport(BlockState State, BlockRequest? Request, IReadOnlyList<string> Problems)
{
    public static BlockReport None { get; } = new(BlockState.Off, null, []);
}
