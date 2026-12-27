using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using OnionHop.App.Shell;
using OnionHop.App.Tests.Controls;
using OnionHop.App.Tests.Shell;
using OnionHop.App.Tests.Start;
using Colours = OnionHop.Core.Settings.Theme;

namespace OnionHop.App.Tests.Look;

/// <summary>
/// All controls and the empty window as they looked when somebody has last looked at them. Every language, both colours and
/// both text sizes are there, each pair of them at least once. After a change that is wanted, run the tests with
/// ONIONHOP_NEW_PICTURES=1, look at every picture that git shows as changed, and commit them.
/// </summary>
public sealed class StoredPicturesTests
{
    public static TheoryData<string, string, Colours, int> All
    {
        get
        {
            (string, Colours, int)[] looks =
            [
                ("en", Colours.Dark, 100), ("en", Colours.Light, 150), ("de", Colours.Light, 100), ("de", Colours.Dark, 150), ("fa", Colours.Dark, 100), ("fa", Colours.Light, 150),
            ];
            return [.. from page in Gallery.Pages.Append("window") from look in looks select (page, look.Item1, look.Item2, look.Item3)];
        }
    }

    [AvaloniaTheory]
    [MemberData(nameof(All))]
    public async Task It_looks_as_it_did(string page, string language, Colours theme, int textSize)
    {
        var now = page == "window"
            ? await WindowAsync(language, theme, textSize)
            : Stage.Show(() => Gallery.Page(page, language), language, theme, textSize, height: Gallery.HeightOf(page) * textSize / 100).Picture();

        StoredPicture.Compare($"{page}-{language}-{theme}-{textSize}".ToLowerInvariant(), now);
    }

    private static async Task<WriteableBitmap> WindowAsync(string language, Colours theme, int textSize)
    {
        await using var bench = await AppBench.OpenAsync(Stage.Settings(language, theme, textSize));

        // On every system the same: the real one has this bar only on Windows.
        bench.Window.HasOwnBar = true;
        bench.Window.Show();
        bench.Window.Model.Page = PageKind.Settings;
        bench.Tell(Snapshots.Connected);
        return bench.Picture();
    }
}
