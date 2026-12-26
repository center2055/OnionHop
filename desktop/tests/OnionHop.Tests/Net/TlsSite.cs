using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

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

/// <summary>Websites with https on this computer. Whoever visits them has to trust <see cref="Root"/>.</summary>
internal static class TlsSite
{
    /// <summary>An authority that only the tests know.</summary>
    public static X509Certificate2 Root { get; } = MakeRoot();

    /// <summary>Signed by nobody but itself, as relays do it.</summary>
    public static X509Certificate2 Stranger { get; } = MakeRoot();

    public static LocalService Start(X509Certificate2 certificate, Func<TlsVisit, Task> serve) => new(async (visitor, over) =>
    {
        await using var secure = new SslStream(visitor);
        await secure.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, over);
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
    public static X509Certificate2 For(string name, int startsInDays = -1, int endsInDays = 30)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(name);
        request.CertificateExtensions.Add(names.Build());
        var now = DateTimeOffset.UtcNow;
        using var signed = request.Create(Root, now.AddDays(startsInDays), now.AddDays(endsInDays), RandomNumberGenerator.GetBytes(8));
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
