using System.Collections.Frozen;
using System.Text;

namespace OnionHop.Core.Net;

/// <summary>A request without encryption, as the site gets it. The site must not see that a proxy was in between.</summary>
internal sealed record SiteRequest(Destination Site, byte[] Head, RequestBody Body)
{
    private const string Scheme = "http://";

    private static readonly FrozenSet<string> ForTheProxy = FrozenSet.Create(
        StringComparer.OrdinalIgnoreCase, "Connection", "Proxy-Connection", "Keep-Alive", "Proxy-Authorization", "Proxy-Authenticate", "TE", "Upgrade", "Host");

    /// <summary>Without them the site would see another end of the request than we do, so a program cannot take them out.</summary>
    private static readonly FrozenSet<string> ForTheBody = FrozenSet.Create(StringComparer.OrdinalIgnoreCase, "Content-Length", "Transfer-Encoding");

    public static SiteRequest From(RequestHead head)
    {
        if (head.Target.StartsWith('/')) throw new RefusedException(ErrorPage.NotAWebsite);
        if (!head.Target.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)) throw new RefusedException(ErrorPage.NotUnderstood);

        // Cut by hand and not with Uri, which writes some paths in another way, and then a signed link is wrong.
        var rest = head.Target[Scheme.Length..];
        var endOfHost = rest.IndexOfAny(['/', '?', '#']);
        var host = endOfHost < 0 ? rest : rest[..endOfHost];
        var path = endOfHost < 0 ? "/" : rest[endOfHost..].Split('#')[0];
        host = host[(host.LastIndexOf('@') + 1)..];
        if (!path.StartsWith('/')) path = "/" + path;

        // Such a connection serves one request: the next one of the program can be for another site.
        var lines = new StringBuilder($"{head.Method} {path} {head.Version}\r\nHost: {host}\r\n");
        var named = head.ValuesOf("Connection").SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var header in head.Headers.Where(header => ForTheBody.Contains(header.Name) || !(ForTheProxy.Contains(header.Name) || named.Contains(header.Name))))
        {
            lines.Append(header.Name).Append(": ").Append(header.Value).Append("\r\n");
        }

        lines.Append("Connection: close\r\n\r\n");
        return new SiteRequest(Destination.Parse(host, usualPort: 80), Encoding.Latin1.GetBytes(lines.ToString()), RequestBody.Of(head));
    }
}
