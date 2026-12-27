using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using OnionHop.Core.Net;

namespace OnionHop.Tests.Net;

/// <summary>One visitor of a website with https.</summary>
/// <param name="Stream">What it says and gets.</param>
/// <param name="ShownName">The name that the provider could see too.</param>
internal sealed record TlsVisit(SslStream Stream, string ShownName)
{
    /// <summary>The request up to the empty line.</summary>
    public async Task<string> ReadHeadAsync()
    {
        var head = new StringBuilder();
        var next = new byte[1];
        while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            await Stream.ReadExactlyAsync(next);
            head.Append((char)next[0]);
        }

        return head.ToString();
    }

    public Task SendAsync(string text) => Stream.WriteAsync(Encoding.UTF8.GetBytes(text)).AsTask();
}

/// <summary>Websites with https on this computer. Whoever visits them needs <see cref="Trusted"/>.</summary>
internal static class TlsSite
{
    /// <summary>An authority that only the tests know.</summary>
    public static X509Certificate2 Root { get; } = MakeRoot();

    /// <summary>For whoever visits these websites.</summary>
    public static Certificates Trusted { get; } = new([Root]);

    /// <summary>Signed by nobody but itself, as relays do it.</summary>
    public static X509Certificate2 Stranger { get; } = MakeRoot();

    public static LocalService Start(X509Certificate2 certificate, Func<TlsVisit, Task> serve) => new(async (visitor, over) =>
    {
        await using var secure = new SslStream(visitor);

        // Offline, or .NET would look for the parts that a test has left out on purpose.
        await secure.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificateContext = SslStreamCertificateContext.Create(certificate, null, offline: true) }, over);
        await serve(new TlsVisit(secure, secure.TargetHostName));
    });

    /// <summary>Answers every request for a page in the same way and notes it.</summary>
    public static LocalService Page(string name, string body, List<string>? requests = null, string more = "") => Start(For(name), async visit =>
    {
        var head = await visit.ReadHeadAsync();
        if (requests is not null) lock (requests) requests.Add(head);
        await visit.SendAsync($"HTTP/1.1 200 OK\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n{more}\r\n{body}");
    });

    /// <summary>A certificate for this name, by <see cref="Root"/>.</summary>
    public static X509Certificate2 For(string name, int startsInDays = -1, int endsInDays = 30) => Signed(Root, name, startsInDays, endsInDays);

    /// <summary>A certificate for this name that nobody has signed but the website itself.</summary>
    public static X509Certificate2 SelfSignedFor(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        return Usable(request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30)));
    }

    /// <summary>A certificate by <see cref="Root"/> in which the list of names is no list.</summary>
    public static X509Certificate2 DamagedFor(string name) => Signed(Root, name, -1, 30, damagedNames: true);

    /// <summary>A certificate for this name, by somebody whom nobody trusts.</summary>
    public static X509Certificate2 StrangerFor(string name, int startsInDays = -1, int endsInDays = 30) => Signed(Stranger, name, startsInDays, endsInDays);

    /// <summary>
    /// A certificate by somebody whom <see cref="Root"/> trusts, but the website does not say who that is. It only names the
    /// address where that could be read.
    /// </summary>
    /// <param name="name">Of the website.</param>
    /// <param name="address">Where to find out more.</param>
    /// <param name="issuer">What would have to be there.</param>
    public static X509Certificate2 Incomplete(string name, Uri address, out byte[] issuer)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Somebody in between", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var signed = request.Create(Root, DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(40), RandomNumberGenerator.GetBytes(8));
        issuer = signed.Export(X509ContentType.Cert);
        using var between = signed.CopyWithPrivateKey(key);
        return Signed(between, name, -1, 30, new X509AuthorityInformationAccessExtension(null, [address.AbsoluteUri]));
    }

    private static X509Certificate2 Signed(X509Certificate2 issuer, string name, int startsInDays, int endsInDays, X509Extension? more = null, bool damagedNames = false)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(damagedNames ? new X509Extension("2.5.29.17", [1, 2, 3], critical: false) : names.Build());
        if (more is not null) request.CertificateExtensions.Add(more);
        var now = DateTimeOffset.UtcNow;
        using var signed = request.Create(issuer, now.AddDays(startsInDays), now.AddDays(endsInDays), RandomNumberGenerator.GetBytes(8));
        return Usable(signed.CopyWithPrivateKey(key));
    }

    private static X509Certificate2 MakeRoot()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Root of the tests", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        return Usable(request.CreateSelfSigned(DateTimeOffset.UtcNow.AddYears(-2), DateTimeOffset.UtcNow.AddYears(2)));
    }

    /// <summary>Windows takes a key for a server only out of a file.</summary>
    private static X509Certificate2 Usable(X509Certificate2 made)
    {
        using (made) return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
    }
}
