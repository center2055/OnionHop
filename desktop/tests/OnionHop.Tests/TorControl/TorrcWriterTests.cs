using System.Globalization;
using System.Net;
using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Tests.Engines;

namespace OnionHop.Tests.TorControl;

public sealed class TorrcWriterTests
{
    private static readonly RelayPin Relay = new RelayPin.Relay("$" + Starts.Print.ToLowerInvariant());

    /// <summary>Line by line as it was tried with a real Tor.</summary>
    [Fact]
    public void Windows_gets_the_text_that_was_measured() => Assert.Equal(
        $"""
        DisableNetwork 1
        UseBridges 1
        __OwningControllerProcess 4711
        __ReloadTorrcOnSIGHUP 0
        ControlPort 127.0.0.1:auto
        HashedControlPassword 16:HASH
        SocksPort 127.0.0.1:9050
        ClientOnly 1
        AvoidDiskWrites 1
        DormantCanceledByStartup 1
        Log notice stdout
        DataDirectory .
        GeoIPFile "..\\tor\\geoip"
        GeoIPv6File "..\\tor\\geoip6"
        ClientTransportPlugin meek_lite,obfs4,snowflake,webtunnel exec pluggable_transports\lyrebird.exe
        Bridge obfs4 192.0.2.7:443 {Starts.Print} cert=SECRETCERT/abc+def iat-mode=0
        Bridge webtunnel [2001:db8::7]:443 {Starts.Print} url=https://front.example.org/SecretPath ver=0.0.1

        """.ReplaceLineEndings("\n"),
        Starts.Direct().With(Starts.Obfs4, Starts.WebTunnel).Torrc(SystemKind.Windows, @"C:\Users\Jane Doe\AppData\Local\OnionHop"));

    /// <summary>The name of the user can have a blank or any letter. The bridge program has no full path, so none can be cut (#51).</summary>
    [Theory]
    [InlineData(SystemKind.Linux)]
    [InlineData(SystemKind.MacOS)]
    public void Elsewhere_the_data_folder_is_a_quoted_full_path_51(SystemKind system)
    {
        var lines = Starts.Direct().With(Starts.Obfs4).Torrc(system, "/home/J\u00e4ne \"D\" Doe").Split('\n');
        Assert.Contains(lines, line => line.StartsWith("DataDirectory \"/home/J\\303\\244ne \\\"D\\\" Doe", StringComparison.Ordinal) && line.EndsWith("tor-data-4\"", StringComparison.Ordinal));
        Assert.Contains("GeoIPFile geoip", lines);
        Assert.Contains("ClientTransportPlugin meek_lite,obfs4,snowflake,webtunnel exec pluggable_transports/lyrebird", lines);
    }

    [Theory]
    [InlineData(SystemKind.Windows, "lyrebird.exe")]
    [InlineData(SystemKind.Linux, "lyrebird")]
    [InlineData(SystemKind.MacOS, "lyrebird")]
    public void Program_names_fit_the_system_42_65(SystemKind system, string name)
    {
        Assert.Equal(name, system.ProgramFile("lyrebird"));
        Assert.EndsWith(name, Starts.Direct().With(Starts.Obfs4).Torrc(system).Split('\n').Single(line => line.StartsWith("ClientTransport", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    /// <summary>On Windows Tor reads bytes in the old code page of the system, so only ASCII means the same everywhere.</summary>
    [Fact]
    public void The_text_is_plain_ascii_whatever_the_user_is_called()
    {
        var start = Starts.Direct() with { UpstreamProxy = new UpstreamProxy(UpstreamProxyKind.Socks5, "192.0.2.1", 1080, "J\u00e4ne", "\u6d0b\u8471 #\\") };
        foreach (var system in Enum.GetValues<SystemKind>()) Assert.DoesNotContain(start.Torrc(system, "/home/\u6d0b\u8471"), c => c is not ('\n' or (>= ' ' and <= '~')));
        Assert.Contains("Socks5ProxyPassword \"\\346\\264\\213\\350\\221\\261 #\\\\\"\n", start.Torrc(), StringComparison.Ordinal);
    }

    /// <summary>Turkish has another small I, Persian another minus and comma. Tor has none of that.</summary>
    [Theory]
    [InlineData("tr-TR")]
    [InlineData("fa-IR")]
    public void The_text_is_the_same_in_every_language(string language)
    {
        var start = Starts.Direct().Exit("IE").Behind(UpstreamProxyKind.Https) with { Options = new TorOptions(false, true, 30, [80, 443]), Share = new LanShare(null) };
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var expected = start.Torrc();
        CultureInfo.CurrentCulture = new(language);
        Assert.Equal(expected, start.Torrc());
        Assert.Contains("ExitNodes {ie}\n", expected, StringComparison.Ordinal);
    }

    /// <summary>If the text is cut, Tor must not go out without the bridges.</summary>
    [Fact]
    public void The_network_is_off_and_bridges_are_wanted_before_anything_else()
    {
        Assert.StartsWith("DisableNetwork 1\nUseBridges 1\n", Starts.Direct().With(Starts.Obfs4).Torrc(), StringComparison.Ordinal);
        Assert.DoesNotContain("Bridge", Starts.Direct().Torrc(), StringComparison.Ordinal);
        Assert.DoesNotContain("ClientTransportPlugin", Starts.Direct().Torrc(), StringComparison.Ordinal);
    }

    /// <summary>Tor itself listens for the other devices, so each of them has routes of its own (#85, #89).</summary>
    [Fact]
    public void Shared_with_the_home_network_Tor_itself_listens_there_85()
    {
        Assert.Equal(["SocksPort 127.0.0.1:9050", "SocksPort 192.0.2.44:9050"], SocksLines(new LanShare(IPAddress.Parse("192.0.2.44"))));
        Assert.Equal(["SocksPort 0.0.0.0:9050"], SocksLines(new LanShare(null)));
        Assert.Equal(["SocksPort 127.0.0.1:9050", "SocksPort [2001:db8::44]:9050"], SocksLines(new LanShare(IPAddress.Parse("2001:db8::44"))));
        Assert.Equal(ReasonCode.ConfigRefused, (Starts.Direct() with { Share = new LanShare(IPAddress.Parse("fe80::1%4")) }).Refusal().Code);

        static string[] SocksLines(LanShare share) =>
            [.. (Starts.Direct() with { Share = share }).Torrc().Split('\n').Where(line => line.StartsWith("SocksPort", StringComparison.Ordinal))];
    }

    [Fact]
    public void A_chosen_exit_and_first_relay_are_written_as_Tor_wants_them()
    {
        var route = new RouteChoice(new RelayPin.Country("NL"), new RelayPin.Country("de"));
        Assert.Contains("EntryNodes {nl}\nConfluxEnabled 0\nExitNodes {de}\nStrictNodes 1\n", (Starts.Direct() with { Route = route }).Torrc(), StringComparison.Ordinal);
        Assert.Contains($"ExitNodes ${Starts.Print}\n", (Starts.Direct() with { Route = new RouteChoice(null, Relay) }).Torrc(), StringComparison.Ordinal);
    }

    /// <summary>Tor refuses the two together. 3.x left out the choice of the user without a word.</summary>
    [Fact]
    public void With_a_bridge_the_first_relay_cannot_be_chosen()
    {
        foreach (var first in new[] { Relay, new RelayPin.Country("nl") })
        {
            var start = Starts.Direct().With(Starts.Obfs4) with { Route = new RouteChoice(first, null) };
            Assert.Equal(ReasonCode.PinnedFirstRelayUnavailable, start.Refusal().Code);
        }
    }

    [Theory]
    [InlineData("deu")]
    [InlineData("d}")]
    [InlineData("")]
    public void What_is_no_country_is_refused(string code) => Assert.Equal(ReasonCode.ConfigRefused, Starts.Direct().Exit(code).Refusal().Code);

    [Fact]
    public void What_is_no_fingerprint_is_refused() =>
        Assert.Equal(ReasonCode.ConfigRefused, (Starts.Direct() with { Route = new RouteChoice(null, new RelayPin.Relay("{de}")) }).Refusal().Code);

    [Fact]
    public void Options_that_the_user_has_not_touched_are_left_to_Tor()
    {
        var untouched = Starts.Direct().Torrc();
        foreach (var name in new[] { "ClientUseIPv6", "ConnectionPadding", "MaxCircuitDirtiness", "ReachableAddresses", "ExitNodes", "Conflux", "Proxy" })
        {
            Assert.DoesNotContain(name, untouched, StringComparison.Ordinal);
        }

        var start = Starts.Direct() with { Options = new TorOptions(Ipv6: false, Padding: true, CircuitMinutes: 30, AllowedPorts: [80, 443, 80]) };
        Assert.Contains("ClientUseIPv6 0\nConnectionPadding 1\nMaxCircuitDirtiness 1800\nReachableAddresses *:80,*:443\n", start.Torrc(), StringComparison.Ordinal);
    }

    /// <summary>
    /// lyrebird ends if it hears of Snowflake and the proxy of the user takes no UDP, and then no other kind works either.
    /// </summary>
    [Fact]
    public void Behind_a_proxy_Snowflake_is_only_named_when_it_is_needed_88()
    {
        var start = Starts.Direct().Behind(UpstreamProxyKind.Socks5);
        Assert.Contains("\nClientTransportPlugin meek_lite,obfs4,webtunnel exec ", start.With(Starts.Obfs4).Torrc(), StringComparison.Ordinal);
        Assert.Contains("\nClientTransportPlugin meek_lite,obfs4,snowflake,webtunnel exec ", start.With(Starts.Snowflake).Torrc(), StringComparison.Ordinal);
        Assert.Equal(new Reason(ReasonCode.UpstreamProxyFailed, "Snowflake cannot go through an HTTPS proxy"), Starts.Direct().Behind(UpstreamProxyKind.Https).With(Starts.Snowflake).Refusal());
    }

    /// <summary>Snowflake and WebTunnel lines have a made-up address, and Tor would not go there.</summary>
    [Fact]
    public void Allowed_ports_do_not_forbid_a_bridge() => Assert.DoesNotContain(
        "ReachableAddresses", (Starts.Direct().With(Starts.Snowflake) with { Options = new TorOptions(null, null, 0, [443]) }).Torrc(), StringComparison.Ordinal);

    [Fact]
    public void An_upstream_proxy_is_written_with_its_login()
    {
        Assert.Contains("Socks5Proxy proxy.example.org:1080\nSocks5ProxyUsername \"jane\"\nSocks5ProxyPassword \"a b\"\n", Through(UpstreamProxyKind.Socks5, "jane", "a b"), StringComparison.Ordinal);
        Assert.Contains("HTTPSProxy proxy.example.org:1080\nHTTPSProxyAuthenticator \"jane:a:b\"\n", Through(UpstreamProxyKind.Https, "jane", "a:b"), StringComparison.Ordinal);
        Assert.Contains("HTTPSProxyAuthenticator \"jane:\"\n", Through(UpstreamProxyKind.Https, "jane", null), StringComparison.Ordinal);
        Assert.DoesNotContain("Username", Through(UpstreamProxyKind.Socks5, null, null), StringComparison.Ordinal);
        Assert.Contains("Socks5Proxy [2001:db8::1]:1080\n", (Starts.Direct() with { UpstreamProxy = new(UpstreamProxyKind.Socks5, "2001:db8::1", 1080, null, null) }).Torrc(), StringComparison.Ordinal);

        static string Through(UpstreamProxyKind kind, string? user, string? password) =>
            (Starts.Direct() with { UpstreamProxy = new(kind, "proxy.example.org", 1080, user, password) }).Torrc();
    }

    /// <summary>
    /// lyrebird gets the login as a part of an address and ends if a sign in it is not escaped. To a plain bridge, and
    /// without one, Tor sends the login itself, and there it has to stay as it is (#88).
    /// </summary>
    [Fact]
    public void For_the_bridge_program_the_login_of_a_proxy_is_escaped_88()
    {
        const string Escaped = "Socks5ProxyUsername \"Jane%20Doe\"\nSocks5ProxyPassword \"a%2Fb%3Ac%40d%23e%3Ff%25%C3%A4\"\n";
        const string AsItIs = "Socks5ProxyUsername \"Jane Doe\"\nSocks5ProxyPassword \"a/b:c@d#e?f%\\303\\244\"\n";
        Assert.Contains(Escaped, Behind(UpstreamProxyKind.Socks5).With(Starts.Obfs4).Torrc(), StringComparison.Ordinal);
        Assert.Contains(Escaped, Behind(UpstreamProxyKind.Socks5).With(Starts.Plain, Starts.Obfs4).Torrc(), StringComparison.Ordinal);
        Assert.Contains(AsItIs, Behind(UpstreamProxyKind.Socks5).With(Starts.Plain).Torrc(), StringComparison.Ordinal);
        Assert.Contains(AsItIs, Behind(UpstreamProxyKind.Socks5).Torrc(), StringComparison.Ordinal);
        Assert.Contains("HTTPSProxyAuthenticator \"Jane%20Doe:a%2Fb%3Ac%40d%23e%3Ff%25%C3%A4\"\n", Behind(UpstreamProxyKind.Https).With(Starts.Obfs4).Torrc(), StringComparison.Ordinal);

        static Core.Engines.EngineStart Behind(UpstreamProxyKind kind) =>
            Starts.Direct() with { UpstreamProxy = new(kind, "192.0.2.1", 1080, "Jane Doe", "a/b:c@d#e?f%\u00e4") };
    }

    [Theory]
    [InlineData(UpstreamProxyKind.Socks5, "", 1080, null, null)]
    [InlineData(UpstreamProxyKind.Socks5, "a b", 1080, null, null)]
    [InlineData(UpstreamProxyKind.Socks5, "proxy\nBridge x", 1080, null, null)]
    [InlineData(UpstreamProxyKind.Socks5, "192.0.2.1", 0, null, null)]
    [InlineData(UpstreamProxyKind.Socks5, "192.0.2.1", 1080, "jane", null)]
    [InlineData(UpstreamProxyKind.Socks5, "192.0.2.1", 1080, null, "secret")]
    [InlineData(UpstreamProxyKind.Https, "192.0.2.1", 1080, "ja:ne", "secret")]
    [InlineData(UpstreamProxyKind.Https, "192.0.2.1", 1080, "jane", "sec\nret")]
    public void A_proxy_that_Tor_would_refuse_is_refused_before(UpstreamProxyKind kind, string host, int port, string? user, string? password) =>
        Assert.Equal(ReasonCode.UpstreamProxyFailed, (Starts.Direct() with { UpstreamProxy = new(kind, host, port, user, password) }).Refusal().Code);

    [Fact]
    public void A_password_that_is_too_long_for_SOCKS_is_refused()
    {
        Assert.Contains("Socks5ProxyPassword", With(new string('x', 255)).Torrc(), StringComparison.Ordinal);
        Assert.Equal(ReasonCode.UpstreamProxyFailed, With(new string('\u00e4', 128)).Refusal().Code);
        // Escaped it is three times as long, and Tor counts that.
        Assert.Equal(ReasonCode.UpstreamProxyFailed, With(new string('/', 86)).With(Starts.Obfs4).Refusal().Code);

        static Core.Engines.EngineStart With(string password) => Starts.Direct() with { UpstreamProxy = new(UpstreamProxyKind.Socks5, "192.0.2.1", 1080, "jane", password) };
    }
}
