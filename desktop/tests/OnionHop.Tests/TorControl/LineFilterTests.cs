using OnionHop.Core.Connecting;
using OnionHop.Core.Runtime;
using OnionHop.Core.TorControl;
using OnionHop.Tests.Bridges;
using OnionHop.Tests.Engines;

namespace OnionHop.Tests.TorControl;

/// <summary>People post their logs in public (#81, #98). Most lines here are Tor's own words, seen in reports to 3.x.</summary>
public sealed class LineFilterTests
{
    private const string Root = @"C:\Users\Jane Doe\AppData\Local\OnionHop";
    private static readonly UpstreamProxy Proxy = new(UpstreamProxyKind.Socks5, "proxy.example.org", 1080, "janedoe", "swordfish");

    [Theory]
    [InlineData($"Problem bootstrapping. Stuck at 10% (conn_done): Connected to a relay. (DONE; DONE; count 1; recommendation warn; host {Starts.Print} at 192.0.2.10:443)",
        "Problem bootstrapping. Stuck at 10% (conn_done): Connected to a relay. (DONE; DONE; count 1; recommendation warn; host [relay] at [ip])")]
    [InlineData($"Proxy Client: unable to connect OR connection (handshaking (proxy)) with [2001:db8::10]:443 ID=<none> RSA_ID={Starts.Print} (\"general SOCKS server failure\")",
        "Proxy Client: unable to connect OR connection (handshaking (proxy)) with [ip] ID=<none> RSA_ID=[hidden] (\"general SOCKS server failure\")")]
    [InlineData($"new bridge descriptor 'Example' (fresh): ${Starts.Print}~Example [oH5HnQlSnNlBuHuO+FBcrKeDJZFmSqPwRmCCFnbPg0o] at 192.0.2.10",
        "new bridge descriptor '[hidden]' (fresh): [relay] at [ip]")]
    [InlineData("Error parsing Bridge address '198.51.100.1:99999'", "Error parsing Bridge address '[hidden]'")]
    [InlineData("Transport name is not a C identifier (cert=OTHERCERT).", "Transport name is not a C identifier ([hidden]")]
    [InlineData("Unable to parse url=\"https://other.example.com/hidden path\" now", "Unable to parse url=[hidden] now")]
    [InlineData("Could not reach https://other.example.com/x (timeout)", "Could not reach https://[host] (timeout)")]
    [InlineData("Have tried resolving or connecting to address 'news.example.com:443' at 3 different places. Giving up.",
        "Have tried resolving or connecting to address '[host]' at 3 different places. Giving up.")]
    [InlineData("The connection to the SOCKS5 proxy server at 203.0.113.5:1080 just failed. Make sure that the proxy server is up and running.",
        "The connection to the SOCKS5 proxy server at [ip] just failed. Make sure that the proxy server is up and running.")]
    public void What_names_a_bridge_or_a_site_is_hidden_81_98(string line, string clean) => Assert.Equal(clean, Filter().Clean(line));

    /// <summary>Pieces of the lines of this start, however Tor has cut them.</summary>
    [Theory]
    [InlineData("'\"SECRETCERT/abc+def\"' is not a k=v item.", "'[hidden]' is not a k=v item.")]
    [InlineData("Resolving front.example.org failed", "Resolving [hidden] failed")]
    [InlineData("Looking up TWO.example.com", "Looking up [hidden]")]
    // As Tor writes an address of the newer kind that this start knows.
    [InlineData("Will prefer using its IPv6 address ([2001:db8::44]:8443) based on", "Will prefer using its IPv6 address ([hidden]) based on")]
    [InlineData("ice server stun:stun.example.org:3478 is dead", "ice server [hidden] is dead")]
    [InlineData("Login janedoe with swordfish at proxy.example.org refused", "Login [hidden] with [hidden] at [hidden] refused")]
    [InlineData(@"Couldn't open ""C:\Users\Jane Doe\AppData\Local\OnionHop\tor-data-4\state"" for writing", @"Couldn't open ""[hidden]\tor-data-4\state"" for writing")]
    [InlineData(@"Couldn't open C:\\Users\\Jane Doe\\AppData\\Local\\OnionHop\\tor-data-4\\state", @"Couldn't open [hidden]\\tor-data-4\\state")]
    public void What_this_start_knows_is_hidden_wherever_it_stands_81(string line, string clean) => Assert.Equal(clean, Filter().Clean(line));

    /// <summary>A log in which everything is hidden helps nobody.</summary>
    [Theory]
    [InlineData("Dec 24 18:00:00.000 [notice] Tor 0.4.9.18 (git-0123456789abcdef) running on Windows 11 with Libevent 2.1.12-stable, OpenSSL 3.5.4, Zlib 1.3.1.")]
    [InlineData("Dec 24 18:00:00.000 [notice] Bootstrapped 45% (requesting_descriptors): Asking for relay descriptors")]
    [InlineData("[warn] Could not bind to 127.0.0.1:9050: Address already in use. Is Tor already running?")]
    [InlineData("[notice] Opened Socks listener connection (ready) on [::1]:9050")]
    [InlineData("[warn] Our clock is 3 hours, 5 minutes behind the time published in the consensus network status document (2026-12-24 18:00:00 UTC).")]
    [InlineData("INFO arti_client::status: 36%: connecting to the internet; directory is fetching")]
    [InlineData("iat-mode=0 ver=0.0.1")]
    public void Other_lines_stay_as_they_are(string line) => Assert.Equal(line, Filter().Clean(line));

    [Fact]
    public void Bridges_that_come_later_are_hidden_too()
    {
        var filter = new LineFilter(new EngineFolders("/srv/onionhop"), null, []);
        Assert.Contains("SECRETCERT", filter.Clean("x SECRETCERT/abc+def y"), StringComparison.Ordinal);
        filter.Hide([Starts.Obfs4]);
        Assert.Equal("x [hidden] y", filter.Clean("x SECRETCERT/abc+def y"));
    }

    private static LineFilter Filter() => new(
        new EngineFolders(Root), Proxy, [Starts.Obfs4, Starts.WebTunnel, Starts.Snowflake, Sample.Line($"obfs4 [2001:db8::44]:8443 {Starts.Print} cert=OTHER iat-mode=0")]);
}
