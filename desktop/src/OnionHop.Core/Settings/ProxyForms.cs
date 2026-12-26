using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using OnionHop.Core.Bridges;

namespace OnionHop.Core.Settings;

/// <summary>Where the proxy is that Tor has to go through. The host is without brackets.</summary>
public sealed record ProxyAddress(string Host, int Port);

/// <summary>The login at that proxy. Without a password some proxies only want the name.</summary>
public sealed record ProxyLogin(string User, string? Password)
{
    public override string ToString() => "Login";
}

internal static class ProxyForms
{
    /// <summary>proxy.example:1080 or [2001:db8::1]:1080.</summary>
    public static ValueForm<ProxyAddress> Address { get; } = new(
        address => string.Create(CultureInfo.InvariantCulture, $"{(address.Host.Contains(':', StringComparison.Ordinal) ? $"[{address.Host}]" : address.Host)}:{address.Port}"),
        (string text, [MaybeNullWhen(false)] out ProxyAddress address) =>
        {
            var colon = text.LastIndexOf(':');
            address = colon > 0 && HostIn(text[..colon].Trim()) is { } host && Forms.Port.TryRead(text[(colon + 1)..], out var port) ? new ProxyAddress(host, port) : null;
            return address is not null;
        });

    /// <summary>name:password. The first colon counts, because a password can have one and a name cannot.</summary>
    public static ValueForm<ProxyLogin> Login { get; } = new(
        login => login.Password is null ? login.User : $"{login.User}:{login.Password}",
        (string text, [MaybeNullWhen(false)] out ProxyLogin login) =>
        {
            var colon = text.IndexOf(':', StringComparison.Ordinal);
            var (user, password) = colon < 0 ? (text, null) : (text[..colon], text[(colon + 1)..]);
            login = user.Length > 0 && !text.Any(char.IsControl) ? new ProxyLogin(user, password) : null;
            return login is not null;
        });

    private static string? HostIn(string text)
    {
        if (text is ['[', .. var inside, ']']) return IPAddress.TryParse(inside, out var six) && six.AddressFamily == AddressFamily.InterNetworkV6 ? inside : null;
        return WebAddress.IsHostName(text) ? text : null;
    }
}
