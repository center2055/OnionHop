using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using OnionHop.Core;
using OnionHop.Core.Storage;

namespace OnionHop.Platform;

/// <summary>
/// On Windows a secret is encrypted for the user who is logged in, in the same way as in 3.x. Linux and macOS have nothing
/// that is there on every computer, also on a server, so the secret stays as it is in a file that only the user can read.
/// </summary>
public sealed class SecretProtection : ISecretProtection
{
    private const string Prefix = Contracts.OldVersion.SecretPrefix;

    public string? Protect(string secret) => OperatingSystem.IsWindows() ? Encrypt(secret) : secret;

    public string? Unprotect(string stored)
    {
        if (!stored.StartsWith(Prefix, StringComparison.Ordinal)) return stored;
        return OperatingSystem.IsWindows() ? Decrypt(stored[Prefix.Length..]) : null;
    }

    [SupportedOSPlatform("windows")]
    private static string? Encrypt(string secret)
    {
        try
        {
            return Prefix + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? Decrypt(string encrypted)
    {
        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(encrypted), null, DataProtectionScope.CurrentUser));
        }
        catch (Exception error) when (error is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
