using System.Security.Cryptography.X509Certificates;

namespace OnionHop.Core.Net;

internal static class Certificates
{
    /// <summary>
    /// How every certificate of a website is judged. If a website does not send a part of its certificate, .NET would fetch
    /// it by itself: past Tor and without protection, so the provider could see which site it is.
    /// </summary>
    /// <param name="root">Null: the authorities of the system, as everywhere. A test has its own, and only that one counts then.</param>
    public static X509ChainPolicy PolicyFor(X509Certificate2? root)
    {
        var policy = new X509ChainPolicy { RevocationMode = X509RevocationMode.NoCheck, DisableCertificateDownloads = true };
        if (root is null) return policy;
        policy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        policy.CustomTrustStore.Add(root);
        return policy;
    }
}
