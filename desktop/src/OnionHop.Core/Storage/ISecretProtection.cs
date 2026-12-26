namespace OnionHop.Core.Storage;

/// <summary>What the system does for a secret before it goes to the disk. Only Windows has something for it.</summary>
public interface ISecretProtection
{
    /// <summary>What may stand in the file. Null: the system refused, and then the secret is not saved at all.</summary>
    string? Protect(string secret);

    /// <summary>Also opens what 3.x has saved. Null: damaged, or from another user or computer.</summary>
    string? Unprotect(string stored);
}
