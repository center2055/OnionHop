using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using OnionHop.App.Controls;
using OnionHop.App.Tests.Look;

namespace OnionHop.App.Tests.Controls;

public sealed class ChoiceTests
{
    private static readonly IReadOnlyList<Choice> Exits = [new("any", "Automatic"), new("de", "Germany"), new("nl", "Netherlands"), new("is", "Iceland")];

    public static TheoryData<string> Kinds => ["list", "segments", "box"];

    /// <summary>#57: the list of countries was filled again and the saved exit was gone.</summary>
    [AvaloniaTheory]
    [MemberData(nameof(Kinds))]
    public void A_list_that_is_filled_again_never_overwrites_the_saved_choice(string kind)
    {
        var (list, value) = Make(kind);
        Stage.Show(() => list);
        list.SetValue(value, "nl");

        list.ItemsSource = null;
        Assert.Equal("nl", list.GetValue(value));
        list.ItemsSource = Exits.Take(2).ToList();
        Assert.Equal(("nl", -1), (list.GetValue(value), list.SelectedIndex));
        list.ItemsSource = Exits.Reverse().ToList();

        Assert.Equal(("nl", 1), (list.GetValue(value), list.SelectedIndex));
    }

    [AvaloniaTheory]
    [MemberData(nameof(Kinds))]
    public void What_the_user_chooses_is_the_new_value(string kind)
    {
        var (list, value) = Make(kind);
        Stage.Show(() => list);

        list.SelectedIndex = 3;

        Assert.Equal("is", list.GetValue(value));
    }

    [AvaloniaFact]
    public void The_arrow_keys_only_move_and_Enter_chooses()
    {
        var list = new ChoiceList { ItemsSource = Exits, Value = "de" };
        var stage = Stage.Show(() => list);
        stage.Press(PhysicalKey.Tab);

        stage.Press(PhysicalKey.ArrowDown);
        Assert.Equal("de", list.Value);
        stage.Press(PhysicalKey.Enter);
        Assert.Equal("nl", list.Value);

        stage.Press(PhysicalKey.ArrowUp);
        stage.Press(PhysicalKey.ArrowUp);
        stage.Press(PhysicalKey.ArrowUp);
        stage.Press(PhysicalKey.Space);
        Assert.Equal("is", list.Value);
    }

    [AvaloniaTheory]
    [InlineData("de", PhysicalKey.ArrowRight)]
    [InlineData("fa", PhysicalKey.ArrowLeft)]
    public void The_arrow_that_points_onward_goes_on(string language, PhysicalKey onward)
    {
        var segments = new Segments { ItemsSource = Exits, Value = "any" };
        var stage = Stage.Show(() => segments, language);
        stage.Press(PhysicalKey.Tab);

        stage.Press(onward);
        stage.Press(PhysicalKey.Space);

        Assert.Equal("de", segments.Value);
    }

    /// <summary>A list that opens over something has to close, also when nothing changes.</summary>
    [AvaloniaFact]
    public void Taking_the_same_line_again_is_told_too()
    {
        var taken = 0;
        var list = new ChoiceList { ItemsSource = Exits, Value = "de", TakenCommand = new RelayCommand(() => taken++) };
        var stage = Stage.Show(() => list);

        Stage.Click(stage, list.ContainerFromIndex(1)!);

        Assert.Equal((1, "de"), (taken, list.Value));
    }

    [AvaloniaFact]
    public void Scrolling_past_a_field_does_not_change_it()
    {
        var box = new ChoiceBox { ItemsSource = Exits, Value = "de", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        var stage = Stage.Show(() => box);
        box.Focus();

        stage.MouseWheel(new Point(20, 340), new Vector(0, -1));
        Stage.Settle();

        Assert.Equal("de", box.Value);
    }

    [AvaloniaFact]
    public void A_field_opens_and_chooses_with_the_keyboard_alone()
    {
        var box = new ChoiceBox { ItemsSource = Exits, Value = "de" };
        var stage = Stage.Show(() => box);
        stage.Press(PhysicalKey.Tab);

        stage.Press(PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        Assert.True(box.IsDropDownOpen);
        stage.Press(PhysicalKey.ArrowDown);
        stage.Press(PhysicalKey.Enter);

        Assert.Equal((false, "nl"), (box.IsDropDownOpen, box.Value));
    }

    /// <summary>The list has no room around its lines, so a frame outside of a line was cut off on one side.</summary>
    [AvaloniaTheory]
    [InlineData("en", 100)]
    [InlineData("en", 150)]
    [InlineData("fa", 100)]
    [InlineData("fa", 150)]
    public void The_frame_around_a_line_has_all_four_sides(string language, int textSize)
    {
        var box = new ChoiceBox { ItemsSource = Exits, Value = "de" };
        var stage = Stage.Show(() => box, language, textSize: textSize);
        stage.Press(PhysicalKey.Tab);
        box.IsDropDownOpen = true;
        Stage.Settle();
        stage.Press(PhysicalKey.ArrowDown);
        var line = box.ContainerFromIndex(2)!;
        var place = line.Bounds.WithX(0).WithY(0).TransformToAABB(line.TransformToVisual(stage)!.Value).Deflate(1.5);
        var picture = stage.Picture();

        Assert.True(line.IsFocused);
        var frame = ColourAt(picture, new Point(place.Center.X, place.Top));
        Assert.NotEqual(frame, ColourAt(picture, new Point(place.Center.X, place.Top + 5)));
        Assert.Equal(frame, ColourAt(picture, new Point(place.Center.X, place.Bottom)));
        Assert.Equal(frame, ColourAt(picture, new Point(place.Left, place.Center.Y)));
        Assert.Equal(frame, ColourAt(picture, new Point(place.Right, place.Center.Y)));

        static uint ColourAt(WriteableBitmap picture, Point place) =>
            MemoryMarshal.Cast<byte, uint>(Pictures.Bytes(picture))[((int)place.Y * picture.PixelSize.Width) + (int)place.X];
    }

    private static (SelectingItemsControl List, AvaloniaProperty<object?> Value) Make(string kind) => kind switch
    {
        "list" => (new ChoiceList { ItemsSource = Exits }, ChoiceList.ValueProperty),
        "segments" => (new Segments { ItemsSource = Exits }, ChoiceList.ValueProperty),
        _ => (new ChoiceBox { ItemsSource = Exits }, ChoiceBox.ValueProperty),
    };
}
