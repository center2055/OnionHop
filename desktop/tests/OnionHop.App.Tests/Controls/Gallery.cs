using System.Collections.Immutable;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;

namespace OnionHop.App.Tests.Controls;

/// <summary>Every control that OnionHop has, in all of its states. The words are examples, from the drawing where it has them.</summary>
internal static class Gallery
{
    public static IReadOnlyList<string> Pages { get; } = ["start", "route", "rows", "fields"];

    /// <summary>The window that shows all of it with small letters.</summary>
    public static double HeightOf(string name) => name == "route" ? 1240 : 680;

    public static Control Page(string name, string language) => name switch
    {
        "start" => Start(),
        "route" => Routes(Words.In(language)),
        "rows" => Rows(Words.In(language)),
        "fields" => Fields(Words.In(language)),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static StackPanel Start()
    {
        return Below(
            Beside(
                Button("start.connect", StartLook.Ready),
                Button("start.cancel", StartLook.Working, 48),
                Button("start.disconnect", StartLook.Protected),
                Button("start.disconnect", StartLook.Trouble)),
            Beside(
                Button("start.cancel", StartLook.Working),
                Button("start.disconnect", StartLook.Ready, isEnabled: false)));

        static StartButton Button(string word, StartLook look, double percent = 0, bool isEnabled = true) =>
            new() { [!ContentControl.ContentProperty] = Text(word), Look = look, Percent = percent, IsEnabled = isEnabled };
    }

    private static ScrollViewer Routes(Words words)
    {
        return new ScrollViewer
        {
            Classes = { "page" },
            Content = Below(
                Line(new RouteDrawing(RouteDrawing.Everything, RouteTone.Protected), Stops()),
                Line(new RouteDrawing(2.4), Stops()),
                Line(new RouteDrawing(0, BrokenAt: 1, IsShut: true), Stops(brokenAt: 1)),
                Line(new RouteDrawing(RouteDrawing.Everything, RouteTone.Protected, HasDirectLine: true, HidesRelays: true), Hidden(), words.Direct),
                Line(new RouteDrawing(0), Stops(isPlan: true))),
        };

        ImmutableArray<RouteStop> Stops(int? brokenAt = null, bool isPlan = false) =>
        [
            .. Enumerable.Range(0, 5).Select(place => new RouteStop(
                place, words.Stops[place], words.Values[place], words.Tips[place], CanChoose: place is > 0 and < 4, isPlan, IsWarm: place == brokenAt)),
        ];

        ImmutableArray<RouteStop> Hidden() =>
            [new(0, words.Stops[0], words.Values[0]), new(1, words.Hidden, words.HiddenValue) { Width = 3 }, new(4, words.Stops[4], words.Values[4])];

        static Border Line(RouteDrawing drawing, ImmutableArray<RouteStop> stops, string note = "") =>
            Card(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                Children =
                {
                    new StartButton { [!ContentControl.ContentProperty] = Text("start.connect") },
                    new RouteLine { Route = new RouteView(drawing, stops, note), StopCommand = Nothing, [Grid.ColumnProperty] = 1 },
                },
            });
    }

    private static StackPanel Rows(Words words)
    {
        var (on, off, stuck) = (new Switch { IsChecked = true }, new Switch(), new Switch());
        return Below(
            Card(
                new TextBlock { Classes = { "heading" }, Text = words.Heading },
                new SettingRow { Classes = { "first" }, Title = words.Rows[0], Hint = words.Hints[0], Content = on },
                new SettingRow { Title = words.Rows[1], Content = off },
                new SettingRow { Title = words.Rows[2], Hint = words.Hints[0], WhyNot = words.WhyNot, Content = stuck },
                new SettingRow { Title = words.Rows[3], Content = new ChoiceBox { ItemsSource = words.Choices, Value = 1 } },
                new SettingRow { Title = words.Rows[4], Content = new NumberBox { Number = 65535, Smallest = 1, Largest = 65535 } },
                new SettingRow { Title = words.Rows[6], Content = new TextBox { Classes = { "address" }, Text = "192.0.2.7:8080" } },
                new LinkRow { Title = words.Rows[5], Hint = words.Hints[1], Value = words.Choices[0].Text, Command = Nothing },
                new Notice { Text = words.Hints[1], Margin = new Thickness(0, 8, 0, 0) }),
            new Sheet
            {
                Title = words.Heading,
                Text = words.Hints[1],
                CloseCommand = Nothing,
                Content = Beside(
                    new Button { Classes = { "go" }, Content = words.Buttons[0] },
                    new Button { Classes = { "next" }, Content = words.Buttons[1] },
                    new Button { Content = words.Buttons[2] },
                    new Button { Content = words.Buttons[2], IsEnabled = false },
                    new Button { Classes = { "link" }, Content = words.Buttons[3], VerticalAlignment = VerticalAlignment.Center }),
            });
    }

    private static StackPanel Fields(Words words)
    {
        var bridge = new TextBox { Classes = { "address" }, Text = "obfs4 192.0.2.7:443 0123456789ABCDEF0123456789ABCDEF01234567 iat-mode=0", AcceptsReturn = true, Height = 64 };
        var empty = new TextBox { PlaceholderText = words.Hints[1], IsEnabled = false };
        AutomationProperties.SetName(bridge, words.Rows[4]);
        AutomationProperties.SetName(empty, words.Rows[4]);
        var list = new ChoiceList { ItemsSource = words.Choices, Value = 2 };
        AutomationProperties.SetName(list, words.Heading);
        var segments = new Segments { ItemsSource = words.Choices.Take(3), Value = 1 };
        AutomationProperties.SetName(segments, words.Rows[3]);
        return Below(
            Card(
                Spaced(segments, new SearchBox { PlaceholderText = words.Search }, new SearchBox { PlaceholderText = words.Search, Text = words.Stops[2] }, bridge, empty)),
            Card(list),
            Card(new TextBlock { Classes = { "empty" }, Text = words.Empty }));
    }

    private static RelayCommand Nothing => new(() => { });

    private static DynamicResourceExtension Text(string key) => new(key);

    private static StackPanel Below(params Control[] parts) => Stack(12, parts);

    private static StackPanel Spaced(params Control[] parts) => Stack(8, parts);

    private static WrapPanel Beside(params Control[] parts)
    {
        var panel = new WrapPanel { ItemSpacing = 12, LineSpacing = 12 };
        panel.Children.AddRange(parts);
        return panel;
    }

    private static StackPanel Stack(double gap, Control[] parts)
    {
        var panel = new StackPanel { Spacing = gap };
        panel.Children.AddRange(parts);
        return panel;
    }

    private static Border Card(params Control[] parts) => new() { Classes = { "card" }, Child = Stack(0, parts) };
}
