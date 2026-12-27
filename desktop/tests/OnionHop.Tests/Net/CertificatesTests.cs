using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using OnionHop.Core.Net;
using OnionHop.Tests.Bridges;

namespace OnionHop.Tests.Net;

public sealed partial class CertificatesTests
{
    /// <summary>Only that the system does not know an included authority is forgiven. Here it does not say what is wrong.</summary>
    [Fact]
    public void A_fault_that_nobody_can_name_is_a_fault()
    {
        using var empty = new X509Chain();
        Assert.False(TlsSite.Trusted.IsGood(empty, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.False(TlsSite.Trusted.IsGood(null, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.False(TlsSite.Trusted.IsGood(null, SslPolicyErrors.RemoteCertificateNotAvailable));
    }

    [Theory]
    [InlineData(-1, 30, true, false)]
    [InlineData(-30, -1, false, true)]
    [InlineData(1, 30, false, true)]
    public void An_included_authority_counts_and_the_date_still_does_too(int startsInDays, int endsInDays, bool isGood, bool isOnlyDateWrong)
    {
        using var site = TlsSite.For("site.example", startsInDays, endsInDays);
        using var chain = new X509Chain { ChainPolicy = TlsSite.Trusted.Policy };
        Assert.False(chain.Build(site));
        Assert.Equal((isGood, isOnlyDateWrong), (TlsSite.Trusted.IsGood(chain, SslPolicyErrors.RemoteCertificateChainErrors), TlsSite.Trusted.IsOnlyDateWrong(chain)));
        Assert.False(Certificates.Usual.IsGood(chain, SslPolicyErrors.RemoteCertificateChainErrors));

        // For somebody who does not know the authority, the date is not the only fault.
        Assert.False(Certificates.Usual.IsOnlyDateWrong(chain));
    }

    /// <summary>The numbers in the file can be compared with those that the authorities show on their pages.</summary>
    [Fact]
    public void The_included_authorities_are_those_that_the_file_names()
    {
        var file = Data.Read("authorities.pem");
        var named = Named().Matches(file).Select(match => (match.Groups[1].Value, match.Groups[2].Value)).ToList();
        var authorities = new X509Certificate2Collection();
        authorities.ImportFromPem(file);
        Assert.Equal(6, named.Count);
        Assert.Equal(named, authorities.Select(authority => (authority.GetNameInfo(X509NameType.SimpleName, false), authority.GetCertHashString(HashAlgorithmName.SHA256))));
        Assert.Equal(named.Select(name => name.Item2), Certificates.Usual.Policy.ExtraStore.Select(authority => authority.GetCertHashString(HashAlgorithmName.SHA256)));
    }

    [GeneratedRegex("^(.+)\nSHA-256 ([0-9A-F]{64})$", RegexOptions.Multiline)]
    private static partial Regex Named();
}
