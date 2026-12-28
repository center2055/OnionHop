using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;

namespace OnionHop.App.Tests.Look;

public sealed class KeyboardReturnTests
{
    private readonly Button _button = new() { Content = "Test" }, _other = new() { Content = "Copy" };
    private readonly Border _page = new();

    [AvaloniaTheory]
    [InlineData(NavigationMethod.Tab, true)]
    [InlineData(NavigationMethod.Pointer, false)]
    public void A_button_that_was_off_while_it_worked_has_the_keyboard_again(NavigationMethod method, bool hasFrame)
    {
        var stage = Work(method);
        Assert.Null(stage.FocusManager!.GetFocusedElement());

        _button.IsEnabled = true;
        Stage.Settle();

        Assert.Equal((true, hasFrame), (_button.IsFocused, _button.Classes.Contains(":focus-visible")));
        stage.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Whoever_has_gone_on_meanwhile_stays_there(bool withKey)
    {
        var stage = Work(NavigationMethod.Tab);
        if (withKey) stage.Press(PhysicalKey.Tab);
        else Stage.Click(stage, _other);
        _other.Focus();

        _button.IsEnabled = true;
        Stage.Settle();

        Assert.True(_other.IsFocused);
        stage.Close();
    }

    /// <summary>As when a sheet has come up meanwhile.</summary>
    [AvaloniaFact]
    public void A_button_that_is_no_longer_seen_does_not_take_the_keyboard()
    {
        var stage = Work(NavigationMethod.Tab);
        _page.IsVisible = false;
        _other.Focus();

        _button.IsEnabled = true;
        Stage.Settle();

        Assert.True(_other.IsFocused);
        stage.Close();
    }

    private Stage Work(NavigationMethod method)
    {
        var stage = Stage.Show(() => new StackPanel { Children = { _other, _page } });
        _page.Child = _button;
        _button.Focus(method);
        _button.IsEnabled = false;
        Stage.Settle();
        return stage;
    }
}
