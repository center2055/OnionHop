using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace OnionHop.App.Controls;

/// <summary>
/// A field that shows what is chosen and opens its content to choose something else. For choices that need more than a
/// plain list, see <see cref="ChoiceBox"/> for the others.
/// </summary>
[TemplatePart("PART_Field", typeof(Button))]
[TemplatePart("PART_Popup", typeof(Popup))]
internal sealed class PickField : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = SettingRow.TitleProperty.AddOwner<PickField>();
    public static readonly StyledProperty<string?> HintProperty = SettingRow.HintProperty.AddOwner<PickField>();

    /// <summary>What is chosen.</summary>
    public static readonly StyledProperty<string?> TextProperty = TextBlock.TextProperty.AddOwner<PickField>();

    public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<PickField, bool>(nameof(IsOpen), defaultBindingMode: BindingMode.TwoWay);

    private Button? _field;
    private Popup? _popup;

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Hint
    {
        get => GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _field = e.NameScope.Get<Button>("PART_Field");
        _popup = e.NameScope.Get<Popup>("PART_Popup");
        _field.Click += (_, _) => SetCurrentValue(IsOpenProperty, !IsOpen);
        _popup.Opened += (_, _) => FocusInside();
        _popup.Closed += (_, _) => _field.Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsOpen || e.Key != Key.Escape) return;
        SetCurrentValue(IsOpenProperty, false);
        e.Handled = true;
    }

    /// <summary>To the field for searching, or to the line that is chosen now.</summary>
    private void FocusInside()
    {
        var parts = Presenter?.GetVisualDescendants().OfType<InputElement>().Where(part => part is { Focusable: true, IsEffectivelyEnabled: true, IsEffectivelyVisible: true }).ToList() ?? [];
        var first = parts.FirstOrDefault(part => part is TextBox or ListBoxItem { IsSelected: true }) ?? parts.FirstOrDefault();
        first?.Focus(_field?.Classes.Contains(":focus-visible") == true ? NavigationMethod.Directional : NavigationMethod.Unspecified);
    }
}
