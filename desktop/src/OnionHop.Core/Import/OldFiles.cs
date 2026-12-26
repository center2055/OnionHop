using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using OnionHop.Core.Bridges;
using OnionHop.Core.Onions;
using OnionHop.Core.Storage;

namespace OnionHop.Core.Import;

/// <summary>
/// The files of 3.x, only ever read. Going back to 3.x must stay possible.
/// </summary>
internal sealed class OldFiles(string folder)
{
    private readonly SortedSet<string> _damaged = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> Damaged => _damaged;

    /// <summary>Null: not there, or it cannot be read.</summary>
    public string? Text(string name)
    {
        try
        {
            var path = Path.Combine(folder, name);
            if (!File.Exists(path)) return null;

            // An open 3.x must be able to save meanwhile.
            using var file = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return file.ReadToEnd();
        }
        catch (Exception error) when (SafeFile.IsFromDisk(error))
        {
            _damaged.Add(name);
            return null;
        }
    }

    /// <summary>Null: not there or damaged.</summary>
    public T? Read<T>(string name, Func<string, T?> parse) where T : class
    {
        if (Text(name) is not { } text) return null;
        if (parse(text) is { } content) return content;
        _damaged.Add(name);
        return null;
    }

    public ImmutableArray<OldSavedBridge> SavedBridges() => List(Contracts.OldVersion.SavedBridgesFile, OldJson.Default.OldSavedBridgeArray);

    public ImmutableArray<OldOnionService> OnionServices() => List(Contracts.OldVersion.OnionServicesFile, OldJson.Default.OldOnionServiceArray);

    private ImmutableArray<T> List<T>(string name, JsonTypeInfo<T[]> type) => [.. Read(name, json => Parse(json, type))?.Where(entry => entry is not null) ?? []];

    private static T[]? Parse<T>(string json, JsonTypeInfo<T[]> type)
    {
        try
        {
            return JsonSerializer.Deserialize(json, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>One entry of saved-bridges.json: a bridge, or a front name. Its last status was only an open port, which proves nothing.</summary>
internal sealed record OldSavedBridge(string? Line = null, string? Kind = null, string? Label = null)
{
    public bool IsFront => Kind == Contracts.OldVersion.SavedFrontNameKind;

    public OwnBridge? ToOwnBridge() =>
        !IsFront && OwnBridges.Read(Line ?? "") is [var bridge, ..] ? bridge with { IsOn = false, Name = Label?.Trim() ?? "" } : null;
}

/// <summary>One entry of onion-services.json. The key can be encrypted.</summary>
internal sealed record OldOnionService(
    string? Id = null, string? Label = null, int OnionPort = 80, string? TargetHost = null, int TargetPort = 80, string? PrivateKey = null, string? Address = null, bool Enabled = true)
{
    public OnionAddress ToOnionAddress(ISecretProtection protection)
    {
        var target = TargetHost ?? "127.0.0.1";
        return new OnionAddress(string.IsNullOrWhiteSpace(Id) ? $"{target}:{TargetPort}-{OnionPort}" : Id, Label ?? "", OnionPort, target, TargetPort, Address ?? "", Enabled)
        {
            Key = string.IsNullOrEmpty(PrivateKey) ? null : protection.Unprotect(PrivateKey),
        };
    }
}

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(OldSavedBridge[]))]
[JsonSerializable(typeof(OldOnionService[]))]
internal sealed partial class OldJson : JsonSerializerContext;
