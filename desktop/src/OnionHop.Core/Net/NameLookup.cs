using System.Net;

namespace OnionHop.Core.Net;

internal static class NameLookup
{
    /// <summary>
    /// The addresses of a name, those of the older kind first: many computers have one of the newer kind that leads nowhere.
    /// </summary>
    /// <param name="ask">Asks the system.</param>
    /// <param name="name">Can also be an address, which is only read then.</param>
    /// <param name="cancel">Ends the wait at once. Linux itself cannot end such a question, and it can take half a minute.</param>
    public static async Task<IPAddress[]> FindAsync(Func<string, CancellationToken, Task<IPAddress[]>> ask, string name, CancellationToken cancel) =>
        [.. (await ask(name, cancel).WaitAsync(cancel).ConfigureAwait(false)).OrderBy(address => address.AddressFamily)];
}
