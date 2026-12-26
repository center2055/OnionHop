using System.Text;
using OnionHop.Core;
using OnionHop.Core.Storage;

namespace OnionHop.Tests.Fakes;

/// <summary>Turns a secret into another text and back, so that a test sees where a plain one is left. The sample files of 3.x have the same texts.</summary>
internal sealed class FakeSecretProtection : ISecretProtection
{
    private const string Prefix = Contracts.OldVersion.SecretPrefix;
    private const string Sealed = "sealed ";

    /// <summary>As if the system refused.</summary>
    public bool Refuses { get; set; }

    public string? Protect(string secret) => Refuses ? null : Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(Sealed + secret));

    public string? Unprotect(string stored)
    {
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
        var bytes = new byte[stored.Length];
        return !Refuses && Convert.TryFromBase64String(stored[Prefix.Length..], bytes, out var length)
            && Encoding.UTF8.GetString(bytes, 0, length) is var text && text.StartsWith(Sealed, StringComparison.Ordinal)
            ? text[Sealed.Length..]
            : null;
    }
}
