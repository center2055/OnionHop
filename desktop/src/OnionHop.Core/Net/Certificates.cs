using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace OnionHop.Core.Net;

/// <summary>
/// How every certificate of a website is judged: as the system does it, but nothing is fetched for it. .NET would get
/// missing parts by itself, past Tor and without protection, so the provider could see which site it is.
/// </summary>
/// <param name="included">
/// An authority to trust as well. A new Windows does not have most of them, and gets one from Microsoft when it is needed
/// first, which is such a fetch too.
/// </param>
internal sealed class Certificates(X509Certificate2 included)
{
    /// <summary>With the authority of Tor's service, of the lists and of most WebTunnel bridges.</summary>
    public static Certificates Usual { get; } = new(ReadIncluded());

    public X509ChainPolicy Policy => new() { RevocationMode = X509RevocationMode.NoCheck, DisableCertificateDownloads = true, ExtraStore = { included } };

    /// <summary>Whether a known authority has signed it for today. Whose certificate it is still has to be asked.</summary>
    public bool IsGood(X509Chain? chain, SslPolicyErrors errors) => (errors & ~SslPolicyErrors.RemoteCertificateNameMismatch) switch
    {
        SslPolicyErrors.None => true,
        SslPolicyErrors.RemoteCertificateChainErrors => chain is not null && !ProblemsOf(chain).Any(),
        _ => false,
    };

    /// <summary>Whether it would be good on another day.</summary>
    public bool IsOnlyDateWrong(X509Chain? chain) => chain is not null && ProblemsOf(chain).ToList() is { Count: > 0 } problems && problems.TrueForAll(problem => problem == X509ChainStatusFlags.NotTimeValid);

    private IEnumerable<X509ChainStatusFlags> ProblemsOf(X509Chain chain)
    {
        var isIncluded = chain.ChainElements.LastOrDefault()?.Certificate.RawDataMemory.Span.SequenceEqual(included.RawDataMemory.Span) == true;
        return chain.ChainStatus.Select(problem => problem.Status).Where(problem => !isIncluded || problem != X509ChainStatusFlags.UntrustedRoot);
    }

    private static X509Certificate2 ReadIncluded()
    {
        using var file = new StreamReader(typeof(Certificates).Assembly.GetManifestResourceStream("isrg-root-x1.pem")!);
        return X509Certificate2.CreateFromPem(file.ReadToEnd());
    }
}
