using System.IO;
using System.Linq;
using OnionHopV3.Core.Models;
using OnionHopV3.Core.Services;
using Xunit;

namespace OnionHopV3.Tests.Services;

public class SavedBridgeStoreTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "onionhop-savedtest-" + Path.GetRandomFileName());
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void AddRange_dedupes_by_normalized_line_and_persists()
    {
        var dir = TempDir();
        try
        {
            var store = new SavedBridgeStore(dir);
            var entry = new SavedBridge { Line = "obfs4 1.2.3.4:443 ABC cert=x", Kind = SavedBridgeKind.Bridge };

            var addedFirst = store.AddRange([entry]);
            // Same line (case/whitespace-insensitive) must not add a second copy.
            var addedSecond = store.AddRange([new SavedBridge { Line = "  OBFS4 1.2.3.4:443 ABC CERT=X  ", Kind = SavedBridgeKind.Bridge }]);

            Assert.Equal(1, addedFirst);
            Assert.Equal(0, addedSecond);

            // A fresh store instance reads what was persisted.
            var reloaded = new SavedBridgeStore(dir).Load();
            Assert.Single(reloaded);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void SetLabel_and_Remove_work()
    {
        var dir = TempDir();
        try
        {
            var store = new SavedBridgeStore(dir);
            var entry = new SavedBridge { Line = "cdn.example.com", Kind = SavedBridgeKind.Sni };
            store.AddRange([entry]);
            var id = store.Load().Single().Id;

            store.SetLabel(id, "my front");
            Assert.Equal("my front", store.Load().Single().Label);

            store.Remove(id);
            Assert.Empty(store.Load());
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Bridges_of_a_replaced_own_list_are_kept_in_the_library()
    {
        const string Obfs4 = "obfs4 192.0.2.10:443 A143C79FF77B4354E98907944F8B1966C30DBC58 cert=abc iat-mode=0";
        const string Snowflake = "snowflake 192.0.2.3:80 2B280B23E1107BB62ABFC40DDCC8824814F80A72 url=https://broker.test/ fronts=a.test,b.test";
        const string Mistyped = "obfs4 192.0.2.11.443 cert=def";
        const string Found = "obfs4 192.0.2.99:443 74FAD13168806246602538555B5521A0383A1875 cert=public iat-mode=0";
        var dir = TempDir();
        try
        {
            var store = new SavedBridgeStore(dir);
            var ownList = $"# from a friend\r\n{Obfs4}\r\n\r\n{Snowflake}\n{Mistyped}\n{Found}";

            Assert.Empty(store.KeepReplacedBridges(ownList, [Found], out var kept));

            Assert.Equal(3, kept);
            var saved = new SavedBridgeStore(dir).Load();
            Assert.Equal([Obfs4, Snowflake, Mistyped], saved.Select(entry => entry.Line));
            Assert.Equal("obfs4", saved[0].Transport);
            Assert.Equal("snowflake", saved[1].Transport);

            // Nothing is replaced when the new list is applied again, or over an empty one.
            store.KeepReplacedBridges(Found, [Found], out kept);
            Assert.Equal(0, kept);
            store.KeepReplacedBridges(null, [Found], out kept);
            Assert.Equal(0, kept);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void A_switched_off_bridge_is_kept_too_but_a_note_is_not()
    {
        const string Parked = "obfs4 203.0.113.15:443 A143C79FF77B4354E98907944F8B1966C30DBC58 cert=abc iat-mode=0";
        const string OwnList = "# from a friend, slow\n#" + Parked;
        var dir = TempDir();
        try
        {
            var store = new SavedBridgeStore(dir);

            Assert.Empty(store.KeepReplacedBridges(OwnList, [], out var kept));
            Assert.Equal(1, kept);
            Assert.Equal(Parked, Assert.Single(store.Load()).Line);

            // Where the library cannot be written it stays in the list, still switched off.
            File.Delete(store.StorePath);
            Directory.CreateDirectory(store.StorePath);
            Assert.Equal(["#" + Parked], store.KeepReplacedBridges(OwnList, [], out kept));
            Assert.Equal(0, kept);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Load_on_corrupt_file_returns_empty_and_quarantines()
    {
        var dir = TempDir();
        try
        {
            var store = new SavedBridgeStore(dir);
            File.WriteAllText(store.StorePath, "{ this is not valid json ][");

            Assert.Empty(store.Load());
            // The corrupt original was moved aside, not left in place to crash again.
            Assert.False(File.Exists(store.StorePath));
            Assert.NotEmpty(Directory.GetFiles(dir, "*.corrupt-*"));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
