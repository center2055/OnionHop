using System.Reflection;
using OnionHop.Core.Bridges;
using OnionHop.Core.Connecting;

namespace OnionHop.Tests.Bridges;

public sealed class BridgeLineTests
{
    private const string Fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567";

    [Fact]
    public void Is_written_as_tor_wants_it()
    {
        Assert.Equal(
            $"obfs4 192.0.2.1:443 {Fingerprint} cert=abc iat-mode=0",
            Line(Transport.Obfs4, "192.0.2.1", ("cert", "abc"), ("iat-mode", "0")).Raw);
        Assert.Equal($"[2001:db8::1]:443 {Fingerprint}", Line(Transport.Plain, "2001:db8::1").Raw);
        Assert.StartsWith("meek_lite ", Line(Transport.Meek, "192.0.2.1").Raw, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a\nExitNodes evil")]
    [InlineData("a#b")]
    [InlineData("a\\")]
    [InlineData("a\"b")]
    [InlineData("a\u00e4b")]
    public void Can_never_add_an_option_to_the_configuration_of_tor(string value) =>
        Assert.Throws<ArgumentException>(() => Line(Transport.Obfs4, "192.0.2.1", ("cert", value)));

    [Fact]
    public void Says_nothing_about_the_bridge_in_a_text() // (#81, #98)
    {
        var line = Line(Transport.WebTunnel, "192.0.2.1", ("url", "https://hidden.example/path"));

        Assert.Equal("WebTunnel bridge", $"{line}");
        Assert.Equal("Valid { Line = WebTunnel bridge }", $"{new BridgeCheck.Valid(line)}");
        Assert.DoesNotContain("secret", new UpstreamProxy(UpstreamProxyKind.Socks5, "host.secret", 1080, "user.secret", "secret").ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Two_lines_with_the_same_text_are_equal() =>
        Assert.Single(new HashSet<BridgeLine> { Line(Transport.Plain, "192.0.2.1"), Line(Transport.Plain, "192.0.2.1") });

    [Fact]
    public void A_webtunnel_bridge_is_the_same_one_with_another_made_up_address()
    {
        var one = Line(Transport.WebTunnel, "2001:db8::1", ("url", "https://hidden.example/path"), ("ver", "0.0.1"));
        var same = Line(Transport.WebTunnel, "2001:db8::2", ("url", "https://hidden.example/path"), ("ver", "0.0.3"));
        var other = Line(Transport.WebTunnel, "2001:db8::1", ("url", "https://hidden.example/other"));

        Assert.Equal(one.Identity, same.Identity);
        Assert.Equal(one.Identity, new BridgeLine(Transport.WebTunnel, "2001:db8::1", 443, Fingerprint.ToLowerInvariant(), one.Args).Identity);
        Assert.NotEqual(one.Identity, other.Identity);
        Assert.NotEqual(Line(Transport.Plain, "192.0.2.1").Identity, Line(Transport.Plain, "192.0.2.2").Identity);
    }

    [Fact]
    public void Only_the_validator_creates_lines()
    {
        Assert.Contains("ReasonTable", CreatorsOf(typeof(ReasonRow))); // The search does find somebody.
        Assert.Empty(CreatorsOf(typeof(BridgeLine)).Except(["BridgeValidator"]));
    }

    /// <summary>The classes that call the constructor, read from the compiled code: the source can also say only "new(".</summary>
    private static IEnumerable<string> CreatorsOf(Type created)
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        const byte NewObject = 0x73;
        byte[][] calls = [.. created.GetConstructors(Any).Select(constructor => (byte[])[NewObject, .. BitConverter.GetBytes(constructor.MetadataToken)])];

        return created.Assembly.GetTypes()
            .Where(type => type.GetMethods(Any).Concat<MethodBase>(type.GetConstructors(Any))
                .Any(method => method.GetMethodBody()?.GetILAsByteArray() is { } code && calls.Any(call => code.AsSpan().IndexOf(call) >= 0)))
            .Select(type => (type.DeclaringType ?? type).Name);
    }

    private static BridgeLine Line(Transport transport, string host, params (string Key, string Value)[] args) =>
        new(transport, host, 443, Fingerprint, [.. args.Select(arg => KeyValuePair.Create(arg.Key, arg.Value))]);
}
