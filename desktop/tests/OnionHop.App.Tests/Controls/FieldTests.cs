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
        var box = new NumberBox { Number = 65535, Largest = 65535 };
        Stage.Show(() => new SettingRow { Title = "Port", Content = box }, language, textSize: textSize, width: width);

        var room = box.GetVisualDescendants().OfType<ScrollViewer>().Single().Viewport.Width;
        var digits = box.GetVisualDescendants().OfType<TextPresenter>().Single().TextLayout.WidthIncludingTrailingWhitespace;

        Assert.InRange(digits, 1, room);
    }

    [AvaloniaTheory]
    [InlineData("9150", 9150)]
    [InlineData(" 9150 ", 9150)]
    [InlineData("۹۱۵۰", 9150)]
    [InlineData("0", 9050)]
    [InlineData("65536", 9050)]
    [InlineData("99999999999999", 9050)]
    [InlineData("-1", 9050)]
    [InlineData("ninety", 9050)]
    [InlineData("", 9050)]
    public void A_field_for_a_number_takes_only_what_counts_and_shows_it(string typed, int number)
    {
        var box = new NumberBox { Number = 9050, Smallest = 1, Largest = 65535 };
        var stage = Stage.Show(() => box);
        box.Focus();

        box.Text = typed;
        Assert.Equal(9050, box.Number);
        stage.Press(PhysicalKey.Enter);

        Assert.Equal((number, $"{number}"), (box.Number!.Value, box.Text));
    }

    [AvaloniaFact]
    public void A_field_for_a_number_counts_when_it_is_left_and_Escape_takes_it_back()
    {
        var box = new NumberBox { Number = 9050, Largest = 65535, MayBeEmpty = true };
        var stage = Stage.Show(() => new StackPanel { Children = { box, new Button { Content = "Next" } } });
        box.Focus();

        box.Text = "1";
        stage.Press(PhysicalKey.Escape);
        Assert.Equal((9050, "9050"), (box.Number!.Value, box.Text));

        box.Text = "";
        stage.Press(PhysicalKey.Tab);
        Assert.Null(box.Number);
    }

    /// <summary>In a sentence that is read from right to left, the parts of an address change their places.</summary>
    [AvaloniaFact]
    public void Addresses_ports_and_bridge_lines_stay_left_to_right_in_Persian()
    {
        var (bridge, port, words) = (new TextBox { Classes = { "address" } }, new NumberBox(), new TextBox());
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

    [AvaloniaFact]
    public void The_button_with_the_arrow_closes_a_sheet_too()
    {
        var closed = 0;
        var sheet = new Sheet { Title = "Add bridges", CloseCommand = new RelayCommand(() => closed++), HorizontalAlignment = HorizontalAlignment.Left };
        var stage = Stage.Show(() => sheet);

        Stage.Click(stage, sheet.GetVisualDescendants().OfType<Button>().First());

        Assert.Equal(1, closed);
    }
}
