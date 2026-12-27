using System.Net;
using System.Net.Sockets;

namespace OnionHop.Core.Net;

internal static class NameLookup
{
    /// <summary>
    /// The addresses of a name, those of the older kind first: many computers have one of the newer kind that leads nowhere.
    /// </summary>
    /// <param name="ask">Asks the system.</param>
    /// <param name="name">Can also be an address, which is only read then.</param>
    /// <param name="cancel">Ends the wait at once. Linux itself cannot end such a question, and it can take half a minute.</param>
    /// <exception cref="SocketException">There is none.</exception>
    public static async Task<IPAddress[]> FindAsync(Func<string, CancellationToken, Task<IPAddress[]>> ask, string name, CancellationToken cancel)
    {
        try
        {
            return [.. (await ask(name, cancel).WaitAsync(cancel).ConfigureAwait(false)).OrderBy(address => address.AddressFamily)];
        }
        catch (ArgumentException)
        {
            // .NET does not even ask for 0.0.0.0 or for a name that is too long.
            throw new SocketException((int)SocketError.HostNotFound);
        }
    }
}
