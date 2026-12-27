using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;

namespace OnionHop.App.Controls;

/// <summary>One setting: its name, what it does, and at the end the control to change it, which is the content.</summary>
[PseudoClasses(":wrong")]
internal sealed class SettingRow : ContentControl
{
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Title));
    public static readonly StyledProperty<string?> HintProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Hint));

    /// <summary>
    /// Set while the setting has no effect: says why. Then this stands there instead of the hint, and the control cannot be
    /// used (3.8.3).
    /// </summary>
    public static readonly StyledProperty<string?> WhyNotProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(WhyNot));

    /// <summary>What is wrong with the value. It stands there instead of everything else until it is put right.</summary>
    public static readonly StyledProperty<string?> ProblemProperty = AvaloniaProperty.Register<SettingRow, string?>(nameof(Problem));

    /// <summary>Stands before the control and can be used even if that cannot, for example to take the value back.</summary>
    public static readonly StyledProperty<object?> AsideProperty = AvaloniaProperty.Register<SettingRow, object?>(nameof(Aside));

    /// <summary>What stands under the title.</summary>
    public static readonly DirectProperty<SettingRow, string?> LineProperty = AvaloniaProperty.RegisterDirect<SettingRow, string?>(nameof(Line), row => row.Line);

    /// <summary>Whoever comes to the control with the keyboard has to see the words beside it too.</summary>
    public SettingRow() => AddHandler(RequestBringIntoViewEvent, (_, e) =>
    {
        if (e.TargetObject == this) return;
        e.Handled = true;
        this.BringIntoView();
    });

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

    public string? WhyNot
    {
        get => GetValue(WhyNotProperty);
        set => SetValue(WhyNotProperty, value);
    }

    public string? Problem
    {
        get => GetValue(ProblemProperty);
        set => SetValue(ProblemProperty, value);
    }

    public object? Aside
    {
        get => GetValue(AsideProperty);
        set => SetValue(AsideProperty, value);
    }

    public string? Line
    {
        get;
        private set => SetAndRaise(LineProperty, ref field, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ProblemProperty) PseudoClasses.Set(":wrong", Problem is not null);
        if (change.Property == HintProperty || change.Property == WhyNotProperty || change.Property == ProblemProperty) Line = Problem ?? WhyNot ?? Hint;
        else if (change.Property != TitleProperty && change.Property != ContentProperty) return;
        Describe();
    }

    /// <summary>A screen reader stands on the control and not on the words beside it.</summary>
    private void Describe()
    {
        if (Content is not Control control) return;
        AutomationProperties.SetName(control, Title);
        AutomationProperties.SetHelpText(control, Line);
    }
}

/// <summary>A row that leads to another page. The whole row is the button.</summary>
internal sealed class LinkRow : Button
{
    public static readonly StyledProperty<string?> TitleProperty = SettingRow.TitleProperty.AddOwner<LinkRow>();
    public static readonly StyledProperty<string?> HintProperty = SettingRow.HintProperty.AddOwner<LinkRow>();

    public static readonly StyledProperty<object?> AsideProperty = SettingRow.AsideProperty.AddOwner<LinkRow>();

    /// <summary>What is chosen on the other page.</summary>
    public static readonly StyledProperty<string?> ValueProperty = AvaloniaProperty.Register<LinkRow, string?>(nameof(Value));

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

    public object? Aside
    {
        get => GetValue(AsideProperty);
        set => SetValue(AsideProperty, value);
    }

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(LinkRow);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != TitleProperty && change.Property != HintProperty && change.Property != ValueProperty) return;
        AutomationProperties.SetName(this, string.IsNullOrEmpty(Value) ? Title : $"{Title}: {Value}");
        AutomationProperties.SetHelpText(this, Hint);
    }
}
