using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnionHop.Core.Storage;

/// <summary>
/// All secrets by name, apart from everything that somebody could post or export. On Windows they are encrypted for the
/// user, elsewhere only the user can read the file.
/// </summary>
internal sealed partial class SecretsFile(SafeFile file, ISecretProtection protection, Action<string> log)
{
    /// <summary>Those that can be opened.</summary>
    public ImmutableDictionary<string, string> Read() =>
        ReadStored().Select(entry => (entry.Key, Secret: protection.Unprotect(entry.Value)))
            .Where(entry => entry.Secret is not null).ToImmutableDictionary(entry => entry.Key, entry => entry.Secret!);

    /// <summary>Names of secrets that are there and cannot be opened, for example after a new Windows password.</summary>
    public ImmutableArray<string> Unreadable() => [.. ReadStored().Where(entry => protection.Unprotect(entry.Value) is null).Select(entry => entry.Key)];

    /// <summary>
    /// Everything that belongs to one part of the program. What it does not name any more is removed. A null does not remove
    /// a secret that cannot be opened: it may work again one day.
    /// </summary>
    public void Write(Func<string, bool> isPart, IReadOnlyDictionary<string, string?> secrets)
    {
        var before = ReadStored();
        var after = before.RemoveRange(before.Keys.Where(name => isPart(name) && !secrets.ContainsKey(name)));
        foreach (var (name, secret) in secrets)
        {
            // Encrypted twice the same secret looks different, so an unchanged one keeps its text.
            var known = before.TryGetValue(name, out var stored) ? protection.Unprotect(stored) : null;
            if (secret == known) continue;
            if (secret is null) after = after.Remove(name);
            else if (protection.Protect(secret) is { } safe) after = after.SetItem(name, safe);
            else log("The system could not encrypt a secret, so it was not saved.");
        }

        if (after != before) file.Write(JsonSerializer.Serialize(after.ToImmutableSortedDictionary(StringComparer.Ordinal), SecretsJson.Default.ImmutableSortedDictionaryStringString));
    }

    private ImmutableDictionary<string, string> ReadStored() => file.Read(Parse) ?? ImmutableDictionary<string, string>.Empty;

    private static ImmutableDictionary<string, string>? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, SecretsJson.Default.ImmutableSortedDictionaryStringString)
                ?.Where(entry => entry.Value is not null).ToImmutableDictionary();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(ImmutableSortedDictionary<string, string>))]
    private sealed partial class SecretsJson : JsonSerializerContext;
}
