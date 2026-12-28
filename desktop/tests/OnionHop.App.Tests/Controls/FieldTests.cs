using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Tests.Look;

namespace OnionHop.App.Tests.Controls;

public sealed class FieldTests
{
    /// <summary>#79: the buttons for one more and one less covered the port.</summary>
    [AvaloniaTheory]
    [InlineData("en", 100, 1000)]
    [InlineData("de", 150, 760)]
    [InlineData("fa", 150, 1000)]
    public void A_number_is_always_seen_completely(string language, int textSize, double width)
    {
        var box = new EntryBox { Value = "65535" };
        Stage.Show(() => new SettingRow { Title = "Port", Content = box }, language, textSize: textSize, width: width);

        var room = box.GetVisualDescendants().OfType<ScrollViewer>().Single().Viewport.Width;
        var digits = box.GetVisualDescendants().OfType<TextPresenter>().Single().TextLayout.WidthIncludingTrailingWhitespace;

        Assert.InRange(digits, 1, room);
    }

    /// <summary>With the keyboard only the field would come into view, and nobody would know which one it is.</summary>
    [AvaloniaFact]
    public void Whoever_comes_to_a_control_sees_its_whole_row()
    {
        var box = new EntryBox { Value = "9050" };
        var row = new SettingRow { Title = "Port", Hint = string.Join(' ', Enumerable.Repeat("What it does.", 40)), Content = box };
        var scroller = new ScrollViewer { Height = 200, Content = new StackPanel { Children = { new Border { Height = 600 }, row, new Border { Height = 600 } } } };
        Stage.Show(() => scroller, width: 600);
        Assert.True(row.Bounds.Height > box.Bounds.Height * 2, "A row that is no higher than its field shows nothing.");

        box.Focus();
        Stage.Settle();

        var top = row.TranslatePoint(default, scroller)!.Value.Y;
        Assert.InRange(top, 0, scroller.Bounds.Height - row.Bounds.Height);
    }

    [AvaloniaFact]
    public void A_field_counts_with_Enter_and_never_while_somebody_types()
    {
        var (box, taken) = EntryOf("9050");
        var stage = Stage.Show(() => box);
        box.Focus();

        box.Text = "91";
        box.Text = " 9150 ";
        Assert.Empty(taken);
        stage.Press(PhysicalKey.Enter);

        Assert.Equal([" 9150 "], taken);
        Assert.Equal("9150", box.Text);
    }

    [AvaloniaFact]
    public void A_field_counts_when_it_is_left_and_says_nothing_if_nobody_has_typed()
    {
        var (box, taken) = EntryOf("9050");
        var stage = Stage.Show(() => new StackPanel { Children = { box, new Button { Content = "Next" } } });

        box.Focus();
        stage.Press(PhysicalKey.Tab);
        Assert.Empty(taken);

        box.Focus();
        box.Text = "9150";
        stage.Press(PhysicalKey.Tab);
        Assert.Equal(["9150"], taken);
    }

    /// <summary>3.x put the old number back without a word, and people believed that theirs was saved.</summary>
    [AvaloniaFact]
    public void What_is_not_allowed_stays_in_the_field_until_Escape_takes_it_back()
    {
        var (box, taken) = EntryOf("9050");
        var stage = Stage.Show(() => box);
        box.Focus();

        box.Text = "ninety";
        stage.Press(PhysicalKey.Enter);
        Assert.Equal(("ninety", "wrong", true), (box.Text, box.Problem, box.Classes.Contains(":wrong")));

        stage.Press(PhysicalKey.Escape);
        Assert.Equal(("9050", null, false), (box.Text, box.Problem, box.Classes.Contains(":wrong")));
        Assert.Equal(["ninety", "9050"], taken);
    }

    /// <summary>In a sentence that is read from right to left, the parts of an address change their places.</summary>
    [AvaloniaFact]
    public void Addresses_ports_and_bridge_lines_stay_left_to_right_in_Persian()
    {
        var (bridge, port, words) = (new TextBox { Classes = { "address" } }, new EntryBox(), new TextBox());
        Stage.Show(() => new StackPanel { Children = { bridge, port, words } }, "fa");

        Assert.Equal(
            (FlowDirection.LeftToRight, FlowDirection.LeftToRight, FlowDirection.RightToLeft),
            (bridge.FlowDirection, port.FlowDirection, words.FlowDirection));
    }

    /// <summary>3.7.11: the menu was English in every language and could not delete.</summary>
    [AvaloniaFact]
    public void The_menu_of_a_text_field_is_translated_and_has_Delete()
    {
        var box = new TextBox { Text = "one two", SelectionStart = 3, SelectionEnd = 7 };
        Stage.Show(() => box, "de");

        box.ContextFlyout!.ShowAt(box);
        Stage.Settle();
        var items = ((MenuFlyout)box.ContextFlyout).Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Ausschneiden", "Kopieren", "Einfügen", "Löschen", "Alles auswählen"], items.Select(item => $"{item.Header}"));
        items[3].Command!.Execute(items[3].CommandParameter);

        Assert.Equal("one", box.Text);
    }

    [AvaloniaFact]
    public void Enter_takes_the_first_hit_of_a_search_and_a_button_clears_it()
    {
        var taken = 0;
        var search = new SearchBox { PlaceholderText = "Search for a country", TakeFirstCommand = new RelayCommand(() => taken++) };
        var stage = Stage.Show(() => search);
        search.Focus();

        stage.Press(PhysicalKey.Enter);
        Assert.Equal(0, taken);
        stage.KeyTextInput("ger");
        stage.Press(PhysicalKey.Enter);
        Assert.Equal((1, "ger"), (taken, search.Text));

        var clear = search.GetVisualDescendants().OfType<Button>().Single();
        Assert.Equal("Clear the search", AutomationProperties.GetName(clear));
        Stage.Click(stage, clear);
        Assert.True(string.IsNullOrEmpty(search.Text));
        Assert.False(clear.IsVisible);
    }

    /// <summary>3.8.3: a switch that did nothing looked like every other one.</summary>
    [AvaloniaFact]
    public void A_row_without_effect_looks_like_it_and_says_why()
    {
        var toggle = new Switch();
        var row = new SettingRow { Title = "Block everything", Hint = "Nothing gets past Tor.", Content = toggle };
        Stage.Show(() => row);
        Assert.Equal(("Block everything", "Nothing gets past Tor.", true), Spoken());

        row.WhyNot = "Only counts for the whole computer.";
        Stage.Settle();

        Assert.Equal(("Block everything", "Only counts for the whole computer.", false), Spoken());
        Assert.Contains(row.GetVisualDescendants().OfType<TextBlock>(), text => text is { Text: "Only counts for the whole computer.", IsEffectivelyVisible: true });

        (string?, string?, bool) Spoken() => (AutomationProperties.GetName(toggle), AutomationProperties.GetHelpText(toggle), toggle.IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void What_is_wrong_in_a_row_is_warm_and_not_soft_like_a_hint()
    {
        var row = new SettingRow { Title = "Websites of your country go direct", Hint = "Germany.", Content = new Switch() };
        Stage.Show(() => row);
        Assert.Equal(Colour("SoftBrush"), ColourOfHint());

        row.Problem = "This list is missing.";
        Stage.Settle();
        Assert.Equal(Colour("WarmTextBrush"), ColourOfHint());

        Color ColourOfHint() => ((ISolidColorBrush)row.GetVisualDescendants().OfType<TextBlock>().Single(text => text.Name == "Hint").Foreground!).Color;
        Color Colour(string name) => ((ISolidColorBrush)row.FindResource(row.ActualThemeVariant, name)!).Color;
    }

    /// <summary>3.8.4 and 3.8.5: long words pushed the button out of the window.</summary>
    [AvaloniaTheory]
    [InlineData(100)]
    [InlineData(150)]
    public void A_long_text_never_pushes_the_control_out_of_its_row(int textSize)
    {
        var box = new ChoiceBox { ItemsSource = new Choice[] { new(1, "Eine sehr lange Auswahl, die in kein Feld der Welt passt") }, Value = 1 };
        var row = new SettingRow { Title = string.Join(' ', Enumerable.Repeat("Donaudampfschifffahrt", 20)), Hint = string.Join(' ', Enumerable.Repeat("Gesellschaft", 40)), Content = box };
        var stage = Stage.Show(() => row, "de", textSize: textSize, width: 760);

        var end = box.TranslatePoint(new Point(box.Bounds.Width, 0), stage)!.Value.X;

        // The places are rounded to whole pixels, before the letters make them larger.
        Assert.InRange(end, 1, stage.ClientSize.Width + 1);
        Assert.All(row.GetVisualDescendants().OfType<TextBlock>(), text => Assert.True(text.TextWrapping == TextWrapping.Wrap || text.TextTrimming != TextTrimming.None));
    }

    [AvaloniaFact]
    public void A_sheet_takes_the_focus_and_Escape_leads_back()
    {
        var closed = 0;
        var field = new TextBox();
        var stage = Stage.Show(() => new Sheet { Title = "Add bridges", CloseCommand = new RelayCommand(() => closed++), Content = field });

        Assert.True(field.IsFocused);
        stage.Press(PhysicalKey.Escape);
        Assert.Equal(1, closed);
    }

    /// <summary>A button is off while its work runs. Escape did nothing after the report was copied and another program had the clipboard.</summary>
    [AvaloniaFact]
    public void Escape_leads_back_also_after_the_button_with_the_focus_was_switched_off()
    {
        var closed = 0;
        var copy = new Button { Content = "Copy" };
        var stage = Stage.Show(() => new Sheet { Title = "Report", CloseCommand = new RelayCommand(() => closed++), Content = copy });
        Assert.True(copy.IsFocused);

        copy.IsEnabled = false;
        Stage.Settle();
        copy.IsEnabled = true;
        stage.Press(PhysicalKey.Escape);

        Assert.Equal(1, closed);
    }

    /// <summary>Somebody who has gone on to the menu does not want to be fetched back.</summary>
    [AvaloniaFact]
    public void A_sheet_leaves_the_focus_where_the_user_has_put_it()
    {
        var other = new Button { Content = "Home" };
        Stage.Show(() => new StackPanel { Children = { other, new Sheet { Title = "Report", Content = new Button { Content = "Copy" } } } });

        other.Focus();
        Stage.Settle();

        Assert.True(other.IsFocused);
    }

    [AvaloniaFact]
    public void The_button_with_the_arrow_closes_a_sheet_too()
    {
        var closed = 0;
        var sheet = new Sheet { Title = "Add bridges", CloseCommand = new RelayCommand(() => closed++), HorizontalAlignment = HorizontalAlignment.Left };
        var stage = Stage.Show(() => sheet);

        Stage.Click(stage, sheet.GetVisualDescendants().OfType<Button>().First());

        Assert.Equal(1, closed);
    }

    /// <summary>Takes only numbers, as the row of a port does.</summary>
    private static (EntryBox Box, List<string> Taken) EntryOf(string value)
    {
        var (box, taken) = (new EntryBox { Value = value }, new List<string>());
        box.EnterCommand = new RelayCommand<string>(text =>
        {
            taken.Add(text!);
            box.Problem = int.TryParse(text, out _) ? null : "wrong";
            if (box.Problem is null) box.Value = text!.Trim();
        });
        return (box, taken);
    }
}
