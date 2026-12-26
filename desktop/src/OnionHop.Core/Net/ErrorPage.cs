using System.Text;

namespace OnionHop.Core.Net;

/// <summary>
/// What a program gets when its request cannot be passed on. It names no site and no address, because people post such
/// pages when they ask for help.
/// </summary>
internal sealed record ErrorPage(int Code, string Phrase, string Text)
{
    public static ErrorPage NotUnderstood { get; } =
        new(400, "Bad Request", "The HTTP proxy of OnionHop did not understand this request.");

    /// <summary>Somebody opened the address of the proxy like a website.</summary>
    public static ErrorPage NotAWebsite { get; } =
        new(400, "Bad Request", "This is the HTTP proxy of OnionHop and not a website. Enter this address in the proxy settings of a program.");

    public static ErrorPage AtHome { get; } =
        new(403, "Forbidden", "This address is on this computer or in your own network, and Tor cannot reach it. OnionHop opens it past Tor only if "
            + "\"Only my browser\" is chosen, your home network is allowed, and the device is written as an address and not as a name.");

    public static ErrorPage NobodyAtHome { get; } =
        new(502, "Bad Gateway", "The device in your own network does not answer.");

    public static ErrorPage TooSlow { get; } =
        new(408, "Request Timeout", "The request did not arrive in time.");

    public static ErrorPage TooLong { get; } =
        new(431, "Request Header Fields Too Large", "The request is too long.");

    public static ErrorPage NotReached { get; } =
        new(502, "Bad Gateway", "Tor could not reach this site.");

    public static ErrorPage NoTor { get; } =
        new(503, "Service Unavailable", "Tor is not ready. OnionHop shows the reason.");

    public static ErrorPage NoAnswer { get; } =
        new(504, "Gateway Timeout", "The site did not answer in time.");

    public byte[] ToBytes() => Encoding.ASCII.GetBytes(
        $"HTTP/1.1 {Code} {Phrase}\r\nContent-Type: text/plain\r\nContent-Length: {Text.Length + 1}\r\nConnection: close\r\n\r\n{Text}\n");
}

/// <summary>Ends the work on a request. The program gets the page.</summary>
internal sealed class RefusedException(ErrorPage page) : Exception(page.Phrase)
{
    public ErrorPage Page { get; } = page;
}
