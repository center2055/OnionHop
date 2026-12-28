using Avalonia;
using Avalonia.Headless.XUnit;
using OnionHop.App.Bridges;
using OnionHop.App.Look;
using OnionHop.App.Tests.Look;
using OnionHop.Core.Bridges;
using OnionHop.Core.Settings;

namespace OnionHop.App.Tests.Bridges;

/// <summary>The box for new lines and the one that changes a line.</summary>
public sealed class BoxTests
{
    private static readonly string Good = BridgeSamples.Obfs4("198.51.100.61:443", 6);

    /// <summary>People copy a whole message, and a text out of a picture comes with quotes.</summary>
    [AvaloniaTheory]
    [InlineData("{0}")]
    [InlineData("Bridge {0}")]
    [InlineData("  {0}  \r\n\r\n")]
    [InlineData("[\"{0}\"]")]
    [InlineData("['{0}']")]
    public void It_finds_the_bridge_in_what_people_paste(string text)
    {
        var (box, added) = Paste(string.Format(System.Globalization.CultureInfo.InvariantCulture, text, Good));

        box.AddCommand.Execute(null);

        Assert.Equal([Good], added.Select(bridge => bridge.Text));
        Assert.Equal("", box.Text);
    }

    [AvaloniaTheory]
    [InlineData("Hello", "Line 1 is not a bridge.")]
    [InlineData("obfs4 192.0.2.77 0000000000000000000000000000000000000007 cert=x iat-mode=0", "Line 1: the address is not right.")]
    [InlineData("obfs4 192.0.2.77:443 0000000000000000000000000000000000000007 iat-mode=0", "Line 1: the key (cert) is missing or cut off.")]
    [InlineData("conjure 192.0.2.77:443 0000000000000000000000000000000000000007", "Line 1: this kind of bridge does not work any more.")]
    [InlineData("newkind 192.0.2.77:443 0000000000000000000000000000000000000007", "Line 1: OnionHop does not know this kind of bridge.")]
    [InlineData("webtunnel 192.0.2.77:443 0000000000000000000000000000000000000007", "Line 1: the web address is missing or cut off.")]
    [InlineData("dnstt 192.0.2.4:80 0000000000000000000000000000000000000001 doh=https://dns.example.org/dns-query pubkey=0000000000000000000000000000000000000000000000000000000000000001 domain=t.example.org", "Line 1: this version cannot use dnstt yet.")]
    public void It_says_in_plain_words_what_is_wrong_with_a_line_and_keeps_it(string line, string problem)
    {
        var (box, added) = Paste(line);

        Assert.Equal([$"{problem} This line stays here, so that you can fix it."], box.Problems);
        Assert.False(box.AddCommand.CanExecute(null));
        Assert.Equal((line, 0), (box.Text, added.Count));
    }

    [AvaloniaFact]
    public void The_bad_lines_of_a_long_letter_are_not_all_named()
    {
        var (box, _) = Paste($"Hello Jane\nhow are you?\n{Good}\nThis one works\nfor me\nBye");

        Assert.Equal(["Line 1 is not a bridge.", "Line 2 is not a bridge.", "Line 4 is not a bridge.", "2 more lines cannot be used. These lines stay here, so that you can fix them."], box.Problems);
        box.AddCommand.Execute(null);
        Assert.Equal(("Hello Jane\nhow are you?\nThis one works\nfor me\nBye", "1 bridge is now in your list."), (box.Text, box.Found));
    }

    [AvaloniaFact]
    public void The_same_bridge_twice_is_one()
    {
        var (box, added) = Paste($"{Good}\n{Good}");

        Assert.Equal("1 bridge found.", box.Found);
        box.AddCommand.Execute(null);
        Assert.Single(added);
    }

    [AvaloniaFact]
    public void A_broken_line_of_the_list_can_be_mended()
    {
        var saved = new List<OwnBridge>();
        var broken = new OwnBridge("obfs4 192.0.2.77");
        var box = new ChangeBox(Words(), broken, () => BridgeSamples.Five.Add([broken]), saved.Add);
        Assert.False(box.CanSave);
        Assert.NotEqual("", box.Problem);

        box.Line = $"{Good}\n{BridgeSamples.Obfs4("198.51.100.62:443", 8)}";
        Assert.Equal((false, "Only one bridge fits here. “Add bridges” takes the others."), (box.CanSave, box.Problem));

        // The button is named as it is in the language of the page.
        box = new ChangeBox(new AppLook(Application.Current!, Stage.Settings().With(SettingsRegistry.Language, "de")), broken, () => BridgeSamples.Five, saved.Add) { Line = $"{Good}\n{BridgeSamples.Obfs4("198.51.100.62:443", 8)}" };
        Assert.EndsWith("„Brücken eingeben“ nimmt die anderen.", box.Problem, StringComparison.Ordinal);

        box.Line = Good;
        box.SaveCommand.Execute(null);
        Assert.Equal([new OwnBridge(Good)], saved);
    }

    private static AppLook Words() => new(Application.Current!, Stage.Settings());

    private static (PasteBox Box, List<OwnBridge> Added) Paste(string text)
    {
        var added = new List<OwnBridge>();
        return (new PasteBox(Words(), () => BridgeSamples.Five, bridges => added.AddRange(bridges), () => { }) { Text = text }, added);
    }
}
