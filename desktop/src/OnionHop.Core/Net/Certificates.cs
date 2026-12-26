using System.Security.Cryptography.X509Certificates;

namespace OnionHop.Core.Net;

internal static class Certificates
{
    /// <summary>Null: the authorities of the system, as everywhere. A test has a root of its own, and only that counts then.</summary>
    public static X509ChainPolicy? PolicyFor(X509Certificate2? root)
    {
        if (root is null) return null;
        var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
        policy.CustomTrustStore.Add(root);
        return policy;
    }
}
