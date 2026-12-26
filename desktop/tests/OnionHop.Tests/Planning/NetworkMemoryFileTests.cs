using OnionHop.Core.Bridges;
using OnionHop.Core.Planning;

namespace OnionHop.Tests.Planning;

public sealed class NetworkMemoryFileTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("onionhop-test-");

    private string FilePath => Path.Combine(_folder.FullName, "new \u0646\u0648 \u0131\u0130", "networks.json");

    private static NetworkMemory Memory { get; } = NetworkMemory.Empty.WithSuccess("DE/gw:192.0.2.1", Transport.Obfs4, PlanningSamples.Now);

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public void Comes_back_from_the_disk()
    {
        var file = new NetworkMemoryFile(FilePath);

        Assert.Equal(NetworkMemory.Empty.ToJson(), file.Load().ToJson());
        Assert.True(file.Save(NetworkMemory.Empty));
        Assert.True(file.Save(Memory));
        Assert.Equal(Memory.ToJson(), file.Load().ToJson());
        Assert.Equal(["networks.json"], Directory.GetFiles(Path.GetDirectoryName(FilePath)!).Select(Path.GetFileName));
    }

    [Fact]
    public void A_damaged_file_is_set_aside_and_a_new_one_begins()
    {
        var file = new NetworkMemoryFile(FilePath);
        file.Save(Memory);
        File.WriteAllText(FilePath, "{\"worked\": [");

        Assert.Equal(NetworkMemory.Empty.ToJson(), file.Load().ToJson());
        Assert.Equal("{\"worked\": [", File.ReadAllText(FilePath + ".broken"));
        Assert.True(file.Save(Memory));
        Assert.Equal(Memory.ToJson(), file.Load().ToJson());
    }

    /// <summary>What a power cut in the middle of a save leaves behind.</summary>
    [Fact]
    public void Half_a_save_does_not_harm_the_last_one()
    {
        var file = new NetworkMemoryFile(FilePath);
        file.Save(Memory);
        File.WriteAllText(FilePath + ".new", "{\"wor");

        Assert.Equal(Memory.ToJson(), file.Load().ToJson());
        Assert.True(file.Save(NetworkMemory.Empty));
        Assert.Equal(NetworkMemory.Empty.ToJson(), file.Load().ToJson());
    }

    /// <summary>Else a power cut in the middle would cost both.</summary>
    [Fact]
    public void A_save_that_does_not_come_to_its_end_leaves_the_last_one_alone()
    {
        var file = new NetworkMemoryFile(FilePath);
        file.Save(Memory);
        Directory.CreateDirectory(FilePath + ".new");

        Assert.False(file.Save(NetworkMemory.Empty));
        Assert.Equal(Memory.ToJson(), file.Load().ToJson());
    }

    [Fact]
    public void A_place_that_cannot_be_written_costs_only_the_memory()
    {
        Directory.CreateDirectory(FilePath);
        var file = new NetworkMemoryFile(FilePath);

        Assert.False(file.Save(Memory));
        Assert.Equal(NetworkMemory.Empty.ToJson(), file.Load().ToJson());
    }
}
