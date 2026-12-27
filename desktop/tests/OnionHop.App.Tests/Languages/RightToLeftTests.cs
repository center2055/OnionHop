using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using OnionHop.App.Languages;
using OnionHop.App.Tests.Look;

namespace OnionHop.App.Tests.Languages;

/// <summary>What only the drawn text shows in the languages that are read from right to left.</summary>
public sealed partial class RightToLeftTests
{
    /// <summary>A full stop after a Latin word counts as a part of the word and stands on its wrong side without a sign after it.</summary>
    [AvaloniaTheory]
    [InlineData("fa")]
    [InlineData("azb")]
    [InlineData("ckb")]
    public void A_full_stop_after_a_Latin_word_stands_at_the_end(string language)
    {
        var texts = Texts.Of(Language.All.Single(one => one.Code == language));
        var block = new TextBlock { Width = 3000 };
        Stage.Show(() => block, language, width: 3000);

        var wrong = texts.Keys.Where(key => Ends().Match(texts.Say(key, "Tor", "Tor", "Tor")) is { Success: true } end && !IsAtTheEnd(texts.Say(key, "Tor", "Tor", "Tor"), end.Groups[1].Index));

        Assert.Empty(wrong);

        bool IsAtTheEnd(string text, int place)
        {
            block.Text = text;
            Stage.Settle();
            return block.TextLayout.HitTestTextPosition(place).Center.X < block.TextLayout.HitTestTextPosition(place - 1).Center.X;
        }
    }

    [GeneratedRegex(@"[\u0600-\u06FF].*[A-Za-z0-9]([.])\P{L}*$")]
    private static partial Regex Ends();
}
