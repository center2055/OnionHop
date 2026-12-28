using System.Collections.Immutable;
using System.Text.Json.Nodes;
using OnionHop.Core.Import;
using OnionHop.Core.Runtime;
using OnionHop.Core.Settings;
using OnionHop.Core.Storage;
using OnionHop.Tests.Fakes;
using OnionHop.Tests.Guards;

namespace OnionHop.Tests.Import;

/// <summary>
/// The folder of 3.x and an empty one for V4. The sample files were written by the code of the old versions, with values
/// that a user could have.
/// </summary>
internal sealed class ImportLab(SystemKind system = SystemKind.Windows) : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("onionhop-import-");

    public static IReadOnlyList<string> Versions { get; } = ["3.0", "3.9", "3.12.2", "3.13"];

    public string OldFolder => Path.Combine(_root.FullName, "old");

    /// <summary>4.0 uses the folder of 3.x, a preview has its own.</summary>
    public bool IsPreview { get; init; } = true;

    public List<string> Log { get; } = [];

    public ImmutableArray<string> Installed { get; set; } = [];

    /// <summary>Somebody wanted to know what is installed.</summary>
    public bool WasAskedForPrograms { get; private set; }

    public Task<ImmutableArray<string>> ListAsync()
    {
        WasAskedForPrograms = true;
        return Task.FromResult(Installed);
    }

    public static string Sample(string version) => File.ReadAllText(Path.Combine(SourceTree.Desktop, "tests", "OnionHop.Tests", "Import", "Samples", $"settings-{version}.json"));

    public void Write(string file, string text)
    {
        Directory.CreateDirectory(OldFolder);
        File.WriteAllText(Path.Combine(OldFolder, file), text);
    }

    /// <summary>The sample of this version with some other values.</summary>
    public ImportLab WithSettings(string version, params (string Name, JsonNode? Value)[] changes)
    {
        var settings = JsonNode.Parse(Sample(version))!.AsObject();
        foreach (var (name, value) in changes) settings[name] = value;
        Write("settings.json", settings.ToJsonString());
        return this;
    }

    public Task<UserData> OpenAsync() => UserData.OpenAsync(IsPreview ? Path.Combine(_root.FullName, "new") : OldFolder, system, new FakeSecretProtection(), TimeProvider.System, Log.Add);

    public V3Import Import() => new(OldFolder, system, new FakeSecretProtection(), Log.Add);

    /// <summary>The import at the first start, and what is on the disk afterwards.</summary>
    public async Task<(ImportReport Report, AppSettings Settings)> RunAsync()
    {
        ImportReport? report;
        await using (var data = await OpenAsync()) report = await Import().AtFirstStartAsync(data, ListAsync);
        await using var saved = await OpenAsync();
        return (Assert.IsType<ImportReport>(report), saved.Settings.Current);
    }

    public void Dispose() => _root.Delete(recursive: true);
}
