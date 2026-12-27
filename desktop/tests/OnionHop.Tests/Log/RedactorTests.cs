using System.Diagnostics;
using OnionHop.Core.Log;
using OnionHop.Tests.Bridges;

namespace OnionHop.Tests.Log;

/// <summary>
/// People paste their logs into public reports (#81, #98). Most cases stand in LogRedactorTest.kt of the Android app too, the
/// rest comes from 3.13 and from what only a computer has.
/// </summary>
public sealed class RedactorTests
{
    private const string Print = Sample.Fingerprint;
    private const string HalfCert = "a+/0Za+/0Za+/0Za+/0Za+/0Za+/0Z";
    private const string OnionName = "2gzyxa5ihm7nsggfxnu52rck2vv4rvmdlkiu3zzui5du4xyclen53wid";

    private static readonly Redactor Redactor = new(null);

    [Theory]
    [InlineData($"Bridge obfs4 192.0.2.1:443 {Print} cert=abc+/D iat-mode=0", "Bridge obfs4 [ip] [relay] cert=[hidden] iat-mode=0")]
    [InlineData($"webtunnel [2001:db8::7]:443 {Print} sni-imitation=a.example,b.example url=https://secret.example/path ver=0.0.3", "webtunnel [ip] [relay] sni-imitation=[hidden] url=[hidden] ver=0.0.3")]
    [InlineData($"snowflake 192.0.2.5:80 {Print} fingerprint={Print} sqsqueue=https://sqs.example/1 sqscreds=abc ice=stun:a.example:3478 utls-imitate=hello",
        "snowflake [ip] [relay] fingerprint=[hidden] sqsqueue=[hidden] sqscreds=[hidden] ice=[hidden] utls-imitate=hello")]
    [InlineData("args cert=abc;iat-mode=0", "args cert=[hidden]")]
    [InlineData($"203.0.113.15:6889 {Print}", "[ip] [relay]")]
    public void Bridge_lines_keep_only_their_kind_81_98(string line, string clean) => Assert.Equal(clean, Clean(line));

    /// <summary>3.13: such a line was refused by Tor and stood in the log as it was.</summary>
    [Theory]
    [InlineData($"203.0.113.15.6889 {Print}")]
    [InlineData($"obfs4 {Print} 203.0.113.15:6889 cert={Sample.Cert} iat-mode=0")]
    [InlineData($"{Print} 203.0.113.15:6889")]
    [InlineData($"obfs4 {Sample.Cert} 203.0.113.15:6889")]
    [InlineData($"'{HalfCert}' is not a k=v item, from 203.0.113.15:6889 {Print}")]
    [InlineData($"Cannot parse \"203.0.113.15:x\", found \"{Print}\", at \"cert={HalfCert} x\"")]
    [InlineData($"Transport name is not a C identifier (cert {HalfCert}).")]
    [InlineData($"Error parsing Bridge address '203.0.113.15.99 {HalfCert}'")]
    public void A_line_with_its_words_in_the_wrong_place_shows_none_of_them_81(string line)
    {
        var clean = Clean(line);
        Assert.DoesNotContain("0123456789", clean, StringComparison.Ordinal);
        Assert.DoesNotContain(HalfCert[..20], clean, StringComparison.Ordinal);
        Assert.DoesNotContain("203.0.113", clean, StringComparison.Ordinal);
    }

    [Fact]
    public void All_kinds_of_bridges_lose_everything_that_finds_them()
    {
        foreach (var line in new[] { Sample.Obfs4(), Sample.WebTunnel(), Sample.Snowflake(), Sample.Meek(), Sample.Plain(), Sample.Dnstt() })
        {
            var clean = Clean(line);
            Assert.DoesNotContain("example", clean, StringComparison.Ordinal);
            Assert.DoesNotContain("0123456789", clean, StringComparison.Ordinal);
            Assert.DoesNotContain("Za+/", clean, StringComparison.Ordinal);
            Assert.DoesNotContain("aaaa", clean, StringComparison.Ordinal);
            Assert.DoesNotMatch(@"\d\.\d+\.\d+\.\d|2001", clean);
        }
    }

    [Theory]
    [InlineData($"[notice] new bridge descriptor 'mybridge' (fresh): ${Print}~mybridge [AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA] at 192.0.2.1",
        "[notice] new bridge descriptor '[hidden]' (fresh): [relay] at [ip]")]
    [InlineData($"[warn] Problem bootstrapping. Stuck at 5% (conn): Connecting to a relay. (Connection refused; CONNECTREFUSED; count 10; recommendation warn; host {Print} at 192.0.2.1:443)",
        "[warn] Problem bootstrapping. Stuck at 5% (conn): Connecting to a relay. (Connection refused; CONNECTREFUSED; count 10; recommendation warn; host [relay] at [ip])")]
    [InlineData("[notice] Bridge 'mybridge' has both an IPv4 and an IPv6 address.  Will prefer using its IPv6 address ([2001:db8::1]:443) based on the configured Bridge address.",
        "[notice] Bridge '[hidden]' has both an IPv4 and an IPv6 address.  Will prefer using its IPv6 address ([ip]) based on the configured Bridge address.")]
    [InlineData("Using TLS SNI: www.example.com", "Using TLS SNI: [host]")]
    [InlineData("Using TLS SNI: intranet", "Using TLS SNI: [host]")]
    [InlineData("Error dialing: dial tcp: lookup front.example.net: no such host", "Error dialing: dial tcp: lookup [host]: no such host")]
    [InlineData("broker failure Post \"https://broker.example/client?x=1\": EOF", "broker failure Post \"https://[host]\": EOF")]
    public void The_words_of_the_engines_stay_readable(string line, string clean) => Assert.Equal(clean, Clean(line));

    [Theory]
    [InlineData("connecting to www.bbc.co.uk:443", "connecting to [host]:443")]
    [InlineData("connecting to xn--e1afmkfd.xn--p1ai", "connecting to [host]")]
    [InlineData("connecting to \u043f\u0440\u0438\u043c\u0435\u0440.\u0440\u0444 now.", "connecting to [host] now.")]
    [InlineData("failed to connect to example.com/192.0.2.44 (port 443)", "failed to connect to [host]/[ip] (port 443)")]
    [InlineData("Visit example.com.", "Visit [host].")]
    [InlineData("the site web.app and files.zip", "the site [host] and [host]")]
    [InlineData($"open www.{OnionName}.onion:80", "open [onion]:80")]
    [InlineData($"REND_QUERY={OnionName} X", "REND_QUERY=[onion] X")]
    [InlineData($"http://{OnionName}.onion/page", "http://[host]")]
    [InlineData("socks5://jane:swordfish@proxy.example:1080 refused", "socks5://[host] refused")]
    [InlineData("http://jane:swordfish@127.0.0.1:1080/x", "http://[host]")]
    [InlineData("GET http://127.0.0.1:9080/secret/page", "GET http://127.0.0.1:9080")]
    [InlineData(@"{""link"":""https:\/\/secret.example\/path""}", @"{""link"":""https://[host]""}")]
    [InlineData("rule .example.com matched, and *.secret.example.co.uk", "rule .[host] matched, and *.[host]")]
    [InlineData("connecting to -secret.example.com", "connecting to -[host]")]
    [InlineData("connecting to nottorproject.org", "connecting to [host]")]
    [InlineData("connecting to \u0909\u0926\u093e\u0939\u0930\u0923.\u092a\u0930\u0940\u0915\u094d\u0937\u093e:443", "connecting to [host]:443")]
    [InlineData("connecting to \u0646\u0627\u0645\u0647\u200c\u0627\u06cc.example now", "connecting to [host] now")]
    public void Sites_that_people_visit_are_hidden(string line, string clean) => Assert.Equal(clean, Clean(line));

    [Theory]
    [InlineData("2001:db8::1")]
    [InlineData("[2001:db8::1]")]
    [InlineData("[2001:db8::1]:443")]
    [InlineData("2001:db8:1:2:3:4:5:6")]
    [InlineData("fe80::1%wlan0")]
    [InlineData("::ffff:192.0.2.1")]
    [InlineData("2001:db8::")]
    [InlineData("192.0.2.1")]
    [InlineData("192.0.2.1:443")]
    [InlineData("192.0.2.300")]
    public void Every_form_of_an_address_is_hidden(string address) => Assert.Equal("from [ip] to", Clean($"from {address} to"));

    [Theory]
    [InlineData("00:00:5e:00:53:01")]
    [InlineData("00-00-5E-00-53-01")]
    public void The_number_of_a_network_adapter_is_hidden(string address) => Assert.Equal("router [hidden] found", Clean($"router {address} found"));

    [Theory]
    [InlineData("--SocksPort 127.0.0.1:9050 --Socks5ProxyUsername alice --Socks5ProxyPassword s3cret --ClientOnly 1",
        "--SocksPort 127.0.0.1:9050 --Socks5ProxyUsername [hidden] --Socks5ProxyPassword [hidden] --ClientOnly 1")]
    [InlineData("--HTTPSProxy proxy:8080 --HTTPSProxyAuthenticator user:pass", "--HTTPSProxy [hidden] --HTTPSProxyAuthenticator [hidden]")]
    [InlineData("""Socks5ProxyPassword "sword \"fish\" x" and more""", "Socks5ProxyPassword [hidden] and more")]
    [InlineData("Proxy-Authorization: Basic amFuZTpzd29yZGZpc2g=", "Proxy-Authorization: [hidden]")]
    [InlineData("password=swordfish, user: jane", "password=[hidden] user: [hidden]")]
    [InlineData("""{"password": "sword fish","port":1080}""", """{"password": [hidden],"port":1080}""")]
    [InlineData("SOCKS_USERNAME=\"jane\" SOCKS_PASSWORD=\"swordfish\"", "SOCKS_USERNAME=[hidden] SOCKS_PASSWORD=[hidden]")]
    [InlineData("jane:swordfish@proxy.example:1080 refused", "[hidden] refused")]
    [InlineData("jane:swordfish@proxy:1080 refused", "[hidden] refused")]
    [InlineData("jane:swordfish@[2001:db8::1]:1080 refused", "[hidden] refused")]
    [InlineData("jane:sword@fish@proxy.example:1080 refused", "[hidden] refused")]
    [InlineData("SETCONF Socks5ProxyUsername=\"jane\" Socks5ProxyPassword=\"s3 cret\"", "SETCONF Socks5ProxyUsername=[hidden] Socks5ProxyPassword=[hidden]")]
    [InlineData("--HTTPSProxy=proxy:8080 --HTTPSProxyAuthenticator=\"jane:sword fish\"", "--HTTPSProxy=[hidden] --HTTPSProxyAuthenticator=[hidden]")]
    [InlineData("proxyPassword: swordfish and proxy_user=jane", "proxyPassword: [hidden] and proxy_user=[hidden]")]
    [InlineData("password='sword fish' next", "password=[hidden] next")]
    [InlineData("password=\"sword fi", "password=[hidden]")]
    [InlineData(@"{\""password\"":\""sword fish\"",\""port\"":1080}", @"{\""password\"":[hidden],\""port\"":1080}")]
    [InlineData("mail to jane.doe@mail.example now", "mail to [hidden] now")]
    [InlineData("ADD_ONION ED25519-V3:aGVsbG8gd29ybGQ= Port=80", "ADD_ONION ED25519-V3:[hidden] Port=80")]
    public void Logins_and_keys_are_hidden(string line, string clean) => Assert.Equal(clean, Clean(line));

    [Theory]
    [InlineData(@"Paths: baseDir=C:\Users\Jane Doe\AppData\Local\OnionHop", @"Paths: baseDir=~\AppData\Local\OnionHop")]
    [InlineData(@"exec C:\\Users\\Jane Doe\\AppData\\lyrebird.exe", @"exec ~\\AppData\\lyrebird.exe")]
    [InlineData("config at C:/Users/Jane Doe/AppData/x.json", "config at ~/AppData/x.json")]
    [InlineData(@"c:\users\jane doe\tor", @"~\tor")]
    [InlineData(@"C:\Users\Jane Doel\tor", @"C:\Users\[hidden]\tor")]
    public void The_folder_of_the_user_loses_the_name_81(string line, string clean) => Assert.Equal(clean, new Redactor(@"C:\Users\Jane Doe").Clean(line));

    [Theory]
    [InlineData("data in /home/jane/.local/share/OnionHop", "data in ~/.local/share/OnionHop")]
    [InlineData("data in /home/janet/x", "data in /home/[hidden]/x")]
    [InlineData("data in /home/jane", "data in ~")]
    public void On_Linux_too(string line, string clean) => Assert.Equal(clean, new Redactor("/home/jane").Clean(line));

    /// <summary>A report can speak about another account, and a service has a home somewhere else.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("C:")]
    [InlineData("/")]
    [InlineData("/srv/onionhop")]
    public void Without_a_usable_folder_the_usual_places_are_known(string? home)
    {
        var redactor = new Redactor(home);
        Assert.Equal(@"at C:\Users\[hidden]\tor", redactor.Clean(@"at C:\Users\Jane O'Doe\tor"));
        Assert.Equal("at /Users/[hidden]/Library, /var/home/[hidden]/x", redactor.Clean("at /Users/jane/Library, /var/home/jane/x"));
        Assert.Equal(@"at \\PC\c$\Users\[hidden]\tor", redactor.Clean(@"at \\PC\c$\Users\Jane Doe\tor"));
        Assert.Equal(@"at \Device\HarddiskVolume3\Users\[hidden]\tor", redactor.Clean(@"at \Device\HarddiskVolume3\Users\Jane Doe\tor"));
        Assert.Equal(@"at C:\Users\Public\x and 12:30 / 5", redactor.Clean(@"at C:\Users\Public\x and 12:30 / 5"));
    }

    /// <summary>A log in which everything is hidden helps nobody.</summary>
    [Theory]
    [InlineData("Dec 22 23:01:25.302 [notice] Tor 0.4.9.18 (git-5c3821948ec0b73c) running on Linux with Libevent 2.1.13-stable, OpenSSL 3.5.10, Zlib 1.4")]
    [InlineData("[notice] Opening Socks listener on 127.0.0.1:54458")]
    [InlineData("[warn] Could not bind to 127.0.0.1:54458: Address already in use. Is Tor already running?")]
    [InlineData("[notice] Bootstrapped 25% (requesting_status): Asking for networkstatus consensus")]
    [InlineData("Learn how to be safe at https://support.torproject.org/faq/staying-anonymous/")]
    [InlineData("listening on [::1]:80 and ::")]
    [InlineData("java.net.SocketTimeoutException: timeout")]
    [InlineData("INFO arti_client::status: 36%: connecting to the internet; directory is fetching")]
    [InlineData("System.IO.IOException: The process cannot access the file 'preferences.json'")]
    [InlineData("   at OnionHop.Core.Connecting.ConnectionRun.RunAsync(CancellationToken stop) in Run.cs:line 41")]
    [InlineData("lyrebird.exe is in use and stays as it is for now")]
    [InlineData("libssl.so.3: cannot open shared object file")]
    [InlineData("route.exitCountry and proxy.scope do not count")]
    [InlineData("OnionHop 3.99.0 on Windows 10.0.26300, .NET 10.0.1, sing-box 1.14.9")]
    [InlineData("iat-mode=0 ver=0.0.1")]
    [InlineData("the files are in /Users/shared/x")]
    [InlineData("bypass: on, onionhop.service: Main process exited, No such schema org.gnome.system.proxy")]
    public void What_helps_to_find_a_fault_stays(string line) => Assert.Equal(line, Clean(line));

    [Fact]
    public void Lines_that_are_clean_already_do_not_change()
    {
        string[] lines =
        [
            Sample.Obfs4(), Sample.WebTunnel(), Sample.Snowflake(), Sample.Meek(), Sample.Dnstt(),
            $"https://a.example/x b.example {OnionName}.onion user: jane --HTTPSProxy proxy:8080", @"C:\Users\Jane Doe\x C:\Users\Jane", "/home/jane",
            "Authorization: Basic abc", """{"password": "a b","port":1080}""", "jane:swordfish@proxy:1080", "SNI: a.example", "bridge descriptor 'x'", "x@y.example 00:00:5e:00:53:01",
        ];
        Assert.All(lines, line => Assert.Equal(Clean(line), Clean(Clean(line))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Nothing_gives_nothing(string? text) => Assert.Equal("", Clean(text));

    /// <summary>Long lines without a blank are where such rules get stuck.</summary>
    [Fact]
    public void Any_text_goes_in_and_no_rule_gets_stuck()
    {
        string[] pieces =
        [
            "a", "a.", "a-", "1.", "1:", ":", "::", "/", @"\", "\"", "'", "=", "@", "a@", "a.a@", "[", "0", "f", "ff:", "$", "~", "%", "://", "user:", "cert=\"", "C:\\Users\\", "/home/",
            "\ud800", "\0", "\r\n", "\u043f.", "authorization: ", "a b ",
        ];
        var random = new Random(11);
        var began = Stopwatch.GetTimestamp();
        Assert.All(pieces, piece => Assert.NotEqual(Redactor.NotReadable, Clean(string.Concat(Enumerable.Repeat(piece, 20_000)))));
        for (var i = 0; i < 2_000; i++) Assert.NotNull(Clean(string.Concat(Enumerable.Range(0, 40).Select(_ => pieces[random.Next(pieces.Length)]))));
        Assert.True(Stopwatch.GetElapsedTime(began) < TimeSpan.FromSeconds(30));
    }

    private static string Clean(string? text) => Redactor.Clean(text);
}
