using System.Net;

namespace OnionHop.Core.Net;

/// <summary>
/// How many connections the HTTP proxy keeps at the same time. One device at home cannot take the places of the others, and
/// all of them together cannot lock out the programs on this computer.
/// </summary>
/// <param name="forThisComputer">Normally <see cref="ForThisComputer"/>.</param>
internal sealed class Places(int forThisComputer)
{
    /// <summary>
    /// A browser needs about a hundred. But a connection that a program has closed can keep its place for another minute,
    /// see <see cref="TcpRelay"/>, and all programs here share these. With 200 no page opened after a while.
    /// </summary>
    internal const int ForThisComputer = 1000;

    internal const int ForOneDevice = 200;
    internal const int ForAllDevices = 500;

    private readonly Lock _lock = new();
    private readonly List<IPAddress> _taken = [];

    /// <summary>False: there is no place left for this one.</summary>
    public bool TryTake(IPAddress device)
    {
        lock (_lock)
        {
            var isFull = IPAddress.IsLoopback(device)
                ? _taken.Count(IPAddress.IsLoopback) >= forThisComputer
                : _taken.Count(device.Equals) >= ForOneDevice || _taken.Count(other => !IPAddress.IsLoopback(other)) >= ForAllDevices;
            if (!isFull) _taken.Add(device);
            return !isFull;
        }
    }

    public void Free(IPAddress device)
    {
        lock (_lock) _taken.Remove(device);
    }
}
