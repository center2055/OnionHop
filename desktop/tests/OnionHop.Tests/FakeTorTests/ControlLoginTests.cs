using System.Security.Cryptography;
using System.Text;
using FakeTor.Scripts;

namespace OnionHop.Tests.FakeTorTests;

/// <summary>The four ways to log in to the control port, and what Tor says if it goes wrong.</summary>
public sealed class ControlLoginTests : IAsyncDisposable
{
    private const string WithCookie = "CookieAuthentication 1";

    /// <summary>"swordfish" as "tor --hash-password" writes it: a salt of AA bytes and 65536 bytes to hash.</summary>
    private static readonly string WithPassword = "HashedControlPassword " + HashOf("swordfish");

    private readonly FakeTorLab _lab = new();

    [Theory]
    [InlineData("METHODS=NULL")]
    [InlineData("METHODS=COOKIE,SAFECOOKIE", WithCookie)]
    [InlineData("METHODS=HASHEDPASSWORD", "password")]
    [InlineData("METHODS=COOKIE,SAFECOOKIE,HASHEDPASSWORD", WithCookie, "password")]
    public async Task Tells_which_logins_it_takes(string methods, params string[] lines)
    {
        var tor = _lab.Start(new TorScript(), [.. lines.Select(line => line == "password" ? WithPassword : line)]);
        using var control = await RawControl.ConnectAsync(tor.ControlPort);
        string file = lines.Contains(WithCookie) ? $" COOKIEFILE=\"{CookieFile.Replace(@"\", @"\\", StringComparison.Ordinal)}\"" : "";
        Assert.Equal(
            $"250-PROTOCOLINFO 1\r\n250-AUTH {methods}{file}\r\n250-VERSION Tor=\"0.4.9.18\"\r\n250 OK\r\n",
            await control.AskAsync("PROTOCOLINFO 1"));
        Assert.Equal("514 Authentication required.\r\n", await control.AskAsync("PROTOCOLINFO 1"));
        Assert.Null(await control.ReadMessageAsync());
    }

    [Theory]
    [InlineData("PROTOCOLINFO", "250-PROTOCOLINFO 1\r\n")]
    [InlineData("PROTOCOLINFO 1 2", "250-PROTOCOLINFO 1\r\n")]
    [InlineData("PROTOCOLINFO one", "513 No such version \"one\"\r\n")]
    public async Task Takes_every_number_of_a_version(string command, string start)
    {
        using var control = await RawControl.ConnectAsync(_lab.Start(new TorScript()).ControlPort);
        Assert.StartsWith(start, await control.AskAsync(command), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GETINFO version")]
    [InlineData("SETEVENTS BW")]
    [InlineData("nonsense")]
    public async Task Nothing_works_before_the_login(string command)
    {
        using var control = await RawControl.ConnectAsync(_lab.Start(new TorScript()).ControlPort);
        Assert.Equal("514 Authentication required.\r\n", await control.AskAsync(command));
        Assert.Null(await control.ReadMessageAsync());
    }

    [Fact]
    public async Task The_cookie_from_the_file_opens_the_door()
    {
        using var control = await RawControl.ConnectAsync(_lab.Start(new TorScript(), WithCookie).ControlPort);
        Assert.Equal("250 OK\r\n", await control.AskAsync("authenticate " + Convert.ToHexString(Cookie)));
        Assert.Equal("0.4.9.18", await control.InfoAsync("version"));
    }

    /// <summary>A cookie has bytes that are no letters. In quotes Tor takes them as numbers.</summary>
    [Fact]
    public async Task The_cookie_works_in_quotes_too()
    {
        using var control = await RawControl.ConnectAsync(_lab.Start(new TorScript(), WithCookie).ControlPort);
        string quoted = string.Concat(Cookie.Select(b => "\\" + Convert.ToString(b, 8).PadLeft(3, '0')));
        Assert.Equal("250 OK\r\n", await control.AskAsync($"AUTHENTICATE \"{quoted}\""));
    }

    [Fact]
    public async Task Every_byte_of_the_cookie_counts()
    {
        var tor = _lab.Start(new TorScript(), WithCookie);
        byte[] wrong = Cookie;
        wrong[^1] ^= 1;
        using var first = await RawControl.ConnectAsync(tor.ControlPort);
        Assert.Equal(
            "515 Authentication failed: Authentication cookie did not match expected value.\r\n",
            await first.AskAsync("AUTHENTICATE " + Convert.ToHexString(wrong)));
        using var second = await RawControl.ConnectAsync(tor.ControlPort);
        Assert.Equal(
            "515 Authentication failed: Wrong length on authentication cookie.\r\n",
            await second.AskAsync("AUTHENTICATE " + Convert.ToHexString(Cookie[..^1])));
    }

    [Fact]
    public async Task Every_start_has_a_new_cookie()
    {
        await _lab.Start(new TorScript(), WithCookie).DisposeAsync();
        byte[] old = Cookie;
        using var control = await RawControl.ConnectAsync(_lab.Start(new TorScript(), WithCookie).ControlPort);
        Assert.Equal(
            "515 Authentication failed: Authentication cookie did not match expected value.\r\n",
            await control.AskAsync("AUTHENTICATE " + Convert.ToHexString(old)));
    }

    /// <summary>The first line is recorded from Tor 0.4.9.18.</summary>
    [Theory]
    [InlineData("AUTHENTICATE", "515 Authentication failed: Wrong length on authentication cookie.")]
    [InlineData("AUTHENTICATE \"swordfish\"", "515 Authentication failed: Wrong length on authentication cookie.")]
    [InlineData("AUTHENTICATE swordfish", "551 Invalid hexadecimal encoding.  Maybe you tried a plain text password?  If so, the standard requires that you put it in double quotes.")]
    [InlineData("AUTHCHALLENGE COOKIE 00", "513 AUTHCHALLENGE only supports SAFECOOKIE authentication")]
    [InlineData("AUTHCHALLENGE SAFECOOKIE", "512 Wrong number of arguments for AUTHCHALLENGE")]
    [InlineData("AUTHCHALLENGE SAFECOOKIE xy", "513 Invalid base16 client nonce")]
    public async Task A_wrong_login_ends_the_connection(string command, string reply)
    {
        using var control = await RawControl.ConnectAsync(_lab.Start(new TorScript(), WithCookie).ControlPort);
        Assert.Equal(reply + "\r\n", await control.AskAsync(command));
        Assert.Null(await control.ReadMessageAsync());
    }

    [Fact]
    public async Task Safecookie_proves_both_sides_without_showing_the_cookie()
    {
        using var control = await RawControl.ConnectAsync(_lab.Start(new TorScript(), WithCookie).ControlPort);
        byte[] response = await ChallengeAsync(control);
        Assert.Equal("250 OK\r\n", await control.AskAsync("AUTHENTICATE " + Convert.ToHexString(response)));
    }

    [Fact]
    public async Task Safecookie_with_a_wrong_answer_fails()
    {
        using var control = await RawControl.ConnectAsync(_lab.Start(new TorScript(), WithCookie).ControlPort);
        byte[] response = await ChallengeAsync(control);
        response[0] ^= 1;
        Assert.Equal(
            "515 Authentication failed: Safe cookie response did not match expected value.\r\n",
            await control.AskAsync("AUTHENTICATE " + Convert.ToHexString(response)));
    }

    [Theory]
    [InlineData("\"swordfish\"", "250 OK")]
    [InlineData("73776F726466697368", "250 OK")]
    [InlineData("\"sword\"", "515 Authentication failed: Password did not match HashedControlPassword value from configuration")]
    [InlineData("73", "515 Authentication failed: Password did not match HashedControlPassword value from configuration. "
        + "Maybe you tried a plain text password? If so, the standard requires that you put it in double quotes.")]
    public async Task A_password_works_in_quotes_and_in_hex(string password, string reply)
    {
        using var control = await RawControl.ConnectAsync(_lab.Start(new TorScript(), WithPassword).ControlPort);
        Assert.Equal(reply + "\r\n", await control.AskAsync("AUTHENTICATE " + password));
    }

    [Fact]
    public async Task With_both_ways_tor_does_not_say_which_one_was_wrong()
    {
        using var control = await RawControl.ConnectAsync(_lab.Start(new TorScript(), WithCookie, WithPassword).ControlPort);
        Assert.Equal(
            "515 Authentication failed: Password did not match HashedControlPassword *or* authentication cookie.\r\n",
            await control.AskAsync("AUTHENTICATE \"sword\""));
    }

    public ValueTask DisposeAsync() => _lab.DisposeAsync();

    private string CookieFile => Path.GetFullPath(Path.Combine(_lab.DataDirectory, "control_auth_cookie"));

    private byte[] Cookie => File.ReadAllBytes(CookieFile);

    /// <summary>The first half of SAFECOOKIE. Checks the hash of Tor and gives the answer of the controller.</summary>
    private async Task<byte[]> ChallengeAsync(RawControl control)
    {
        byte[] clientNonce = Encoding.ASCII.GetBytes("nonce of the controller");
        string reply = await control.AskAsync("AUTHCHALLENGE SAFECOOKIE " + Convert.ToHexString(clientNonce));
        string[] words = reply.TrimEnd().Split(' ');
        Assert.Equal(["250", "AUTHCHALLENGE"], words[..2]);
        byte[] serverNonce = Convert.FromHexString(words[3]["SERVERNONCE=".Length..]);
        byte[] message = [.. Cookie, .. clientNonce, .. serverNonce];
        Assert.Equal(HMACSHA256.HashData("Tor safe cookie authentication server-to-controller hash"u8, message), Convert.FromHexString(words[2]["SERVERHASH=".Length..]));
        return HMACSHA256.HashData("Tor safe cookie authentication controller-to-server hash"u8, message);
    }

    /// <summary>RFC 2440: the salt and the password again and again, until there are 65536 bytes.</summary>
    internal static string HashOf(string password)
    {
        byte[] salt = [.. Enumerable.Repeat((byte)0xAA, 8)];
        byte[] piece = [.. salt, .. Encoding.ASCII.GetBytes(password)];
#pragma warning disable CA5350 // Tor stores passwords this way.
        byte[] hash = SHA1.HashData([.. Enumerable.Range(0, 65536).Select(i => piece[i % piece.Length])]);
#pragma warning restore CA5350
        return $"16:{Convert.ToHexString(salt)}60{Convert.ToHexString(hash)}";
    }
}
