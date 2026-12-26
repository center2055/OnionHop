using System.Globalization;
using System.Net.Http.Headers;
using System.Text;

namespace OnionHop.Tunnel.SingBox;

/// <summary>
/// How the running tunnel program hears whether Tor can answer: over a port on this computer. Port and secret are new at
/// every start. It begins with "Tor cannot answer" and forgets everything when it ends, so the helper tells it again.
/// </summary>
public sealed record TorReadySwitch(int Port, string Secret)
{
    internal const string Ready = "ready";
    internal const string Waiting = "waiting";

    internal string Address => string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{Port}");

    /// <summary>The answer is 204 without content. Anything else means that nothing was switched.</summary>
    public HttpRequestMessage Request(bool ready) => new(HttpMethod.Patch, $"http://{Address}/configs")
    {
        Headers = { Authorization = new AuthenticationHeaderValue("Bearer", Secret) },
        Content = new StringContent($$"""{"mode":"{{(ready ? Ready : Waiting)}}"}""", Encoding.UTF8, "application/json"),
    };

    // Whoever knows the secret can change the running tunnel.
    public override string ToString() => Address;
}
