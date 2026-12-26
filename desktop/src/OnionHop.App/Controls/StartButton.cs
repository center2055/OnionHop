using Avalonia;
using Avalonia.Controls;

namespace OnionHop.App.Controls;

internal enum StartLook
{
    /// <summary>The next press connects.</summary>
    Ready,

    /// <summary>The ring shows how far it is. The next press ends it.</summary>
    Working,

    /// <summary>Green. Only for a connection that is certain.</summary>
    Protected,

    /// <summary>The ring turns, because nobody knows how long it takes.</summary>
    Trouble,
}

/// <summary>The large round button. Its content is the word for what the next press does, and also its name for a screen reader.</summary>
internal sealed class StartButton : Button
{
    public static readonly StyledProperty<StartLook> LookProperty = AvaloniaProperty.Register<StartButton, StartLook>(nameof(Look));

    /// <summary>From 0 to 100. Only counts while it works.</summary>
    public static readonly StyledProperty<double> PercentProperty = AvaloniaProperty.Register<StartButton, double>(nameof(Percent));

    /// <summary>The filled part of the ring in degrees.</summary>
    public static readonly DirectProperty<StartButton, double> SweepProperty = AvaloniaProperty.RegisterDirect<StartButton, double>(nameof(Sweep), button => button.Sweep);

    private const double Circle = 360;
    private const double TurningPart = 0.12 * Circle;

    public StartButton() => Show();

    public StartLook Look
    {
        get => GetValue(LookProperty);
        set => SetValue(LookProperty, value);
    }

    public double Percent
    {
        get => GetValue(PercentProperty);
        set => SetValue(PercentProperty, value);
    }

    public double Sweep
    {
        get;
        private set => SetAndRaise(SweepProperty, ref field, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LookProperty || change.Property == PercentProperty) Show();
    }

    private void Show()
    {
        Sweep = Look switch
        {
            StartLook.Working => Math.Clamp(Percent, 0, 100) / 100 * Circle,
            StartLook.Protected => Circle,
            StartLook.Trouble => TurningPart,
            _ => 0,
        };
        PseudoClasses.Set(":ready", Look == StartLook.Ready);
        PseudoClasses.Set(":protected", Look == StartLook.Protected);
        PseudoClasses.Set(":trouble", Look == StartLook.Trouble);
        // A line without a length still has two round ends.
        PseudoClasses.Set(":begun", Sweep > 0);
    }
}
