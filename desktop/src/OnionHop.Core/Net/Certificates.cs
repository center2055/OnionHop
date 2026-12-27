using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace OnionHop.Core.Net;

/// <summary>
/// How every certificate of a website is judged: as the system does it, but nothing is fetched for it. .NET would get
/// missing parts by itself, past Tor and without protection, so the provider could see which site it is.
/// </summary>
/// <param name="included">
/// Authorities to trust as well. A new Windows does not have most of them, and gets one from Microsoft when it is needed
/// first, which is such a fetch too.
/// </param>
internal sealed class Certificates(X509Certificate2Collection included)
{
    /// <summary>With the authorities of Tor's service, of the lists and of the WebTunnel bridges.</summary>
    public static Certificates Usual { get; } = new(ReadIncluded());

    public X509ChainPolicy Policy
    {
        get
        {
            var policy = new X509ChainPolicy { RevocationMode = X509RevocationMode.NoCheck, DisableCertificateDownloads = true };
            policy.ExtraStore.AddRange(included);
            return policy;
        }
    }

    /// <summary>Whether a known authority has signed it for today. Whose certificate it is still has to be asked.</summary>
    public bool IsGood(X509Chain? chain, SslPolicyErrors errors) => (errors & ~SslPolicyErrors.RemoteCertificateNameMismatch) switch
    {
        SslPolicyErrors.None => true,

        // The only thing that the system may complain about is that it does not know one of ours.
        SslPolicyErrors.RemoteCertificateChainErrors => chain is not null && EndsAtIncluded(chain) && !ProblemsOf(chain).Any(),
        _ => false,
    };

    /// <summary>Whether it would be good on another day.</summary>
    public bool IsOnlyDateWrong(X509Chain? chain) => chain is not null && ProblemsOf(chain).ToList() is { Count: > 0 } problems && problems.TrueForAll(problem => problem == X509ChainStatusFlags.NotTimeValid);

    private IEnumerable<X509ChainStatusFlags> ProblemsOf(X509Chain chain)
    {
        var isIncluded = EndsAtIncluded(chain);
        return chain.ChainStatus.Select(problem => problem.Status).Where(problem => !isIncluded || problem != X509ChainStatusFlags.UntrustedRoot);
    }

    private bool EndsAtIncluded(X509Chain chain) => chain.ChainElements.LastOrDefault()?.Certificate is { } last && included.Any(authority => authority.RawDataMemory.Span.SequenceEqual(last.RawDataMemory.Span));

    private static X509Certificate2Collection ReadIncluded()
    {
        using var file = new StreamReader(typeof(Certificates).Assembly.GetManifestResourceStream("authorities.pem")!);
        var authorities = new X509Certificate2Collection();
        authorities.ImportFromPem(file.ReadToEnd());
        return authorities;
    }
}
