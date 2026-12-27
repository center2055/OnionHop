using System.Net;
using OnionHop.Core.Connecting;

namespace OnionHop.Core.Net;

/// <summary>
/// Which address websites see while there is no connection to Tor. Only after a click, because a server then learns that
/// somebody asks (3.13).
/// </summary>
public static class OwnAddress
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    /// <summary>Those of the check that say it. Not the ones of Tor: here the provider sees the name, and it says what somebody is about to do.</summary>
    private static readonly IReadOnlyList<CheckPage> Pages = [.. TrafficCheck.Pages.Where(page => !page.Address.Host.EndsWith("torproject.org", StringComparison.Ordinal))];

    /// <summary>The first one that answers is enough. Null: none has said an address.</summary>
    /// <param name="ask">Sends the questions.</param>
    /// <param name="proxy">The one of the user. Then the address is that of the proxy.</param>
    /// <param name="cancel">Nobody wants to know it any more.</param>
    public static async Task<IPAddress?> FindAsync(AskWeb ask, UpstreamProxy? proxy, CancellationToken cancel)
    {
        foreach (var page in Pages)
        {
            try
            {
                var answer = await ask(WebWay.WithoutTor(proxy), new WebQuestion(page.Address) { Limit = Patience }, cancel).ConfigureAwait(false);
                if (page.Read(answer.Text) is { Visitor: { } address }) return address;
            }
            catch (WebFailure)
            {
                // The next one knows it too.
            }
        }

        return null;
    }
}
