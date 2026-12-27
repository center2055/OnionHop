using Avalonia;
using Avalonia.Headless.XUnit;
using OnionHop.App.Controls;

namespace OnionHop.App.Tests.Look;

/// <summary>The comparison has to let through what nobody sees and find what somebody would.</summary>
public sealed class StoredPictureTests
{
    [AvaloniaFact]
    public void The_same_page_has_no_difference() => Assert.Null(Difference(Row("Language"), Row("Language")));

    [AvaloniaFact]
    public void Another_word_another_colour_and_a_shift_of_two_points_are_found()
    {
        Assert.NotNull(Difference(Row("Language"), Row("Languages")));
        Assert.NotNull(Difference(Row("Language"), Row("Language", shift: 2)));
        Assert.NotNull(Difference(Row("Language"), Row("Language", isOn: true)));
    }

    /// <summary>One point more or less at the edge of a letter is what two systems do differently.</summary>
    [AvaloniaFact]
    public void A_letter_with_slightly_other_edges_is_not_found()
    {
        var stored = Row("Language");
        var now = (byte[])stored.Clone();
        for (var i = 0; i < now.Length; i += 4 * 97) now[i] = (byte)Math.Min(255, now[i] + 60);

        Assert.Null(StoredPicture.Difference(stored, now, 600));
    }

    private static string? Difference(byte[] one, byte[] other) => StoredPicture.Difference(one, other, 600);

    private static byte[] Row(string title, double shift = 0, bool isOn = false) => Pictures.Bytes(
        Stage.Show(() => new SettingRow { Title = title, Margin = new Thickness(shift, 0, 0, 0), Content = new Switch { IsChecked = isOn } }, width: 600, height: 100).Picture());
}
