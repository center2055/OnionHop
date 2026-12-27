using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace OnionHop.App.Controls;

/// <summary>A sign in the colour of the text around it. It says nothing to a screen reader, the control that has it does.</summary>
internal sealed class Icon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));

    /// <summary>The width of the field that the sign was drawn in.</summary>
    public static readonly StyledProperty<double> FieldProperty = AvaloniaProperty.Register<Icon, double>(nameof(Field), 24);

    /// <summary>In units of the field. Zero: the sign is filled instead.</summary>
    public static readonly StyledProperty<double> LineProperty = AvaloniaProperty.Register<Icon, double>(nameof(Line), 1.7);

    /// <summary>Only what points somewhere looks the other way in a language that is read from right to left.</summary>
    public static readonly StyledProperty<bool> PointsProperty = AvaloniaProperty.Register<Icon, bool>(nameof(Points));

    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();

    static Icon()
    {
        AffectsRender<Icon>(DataProperty, FieldProperty, LineProperty, ForegroundProperty);
        PointsProperty.Changed.AddClassHandler<Icon>((icon, _) => icon.InvalidateMirrorTransform());
        IsHitTestVisibleProperty.OverrideDefaultValue<Icon>(false);
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public double Field
    {
        get => GetValue(FieldProperty);
        set => SetValue(FieldProperty, value);
    }

    public double Line
    {
        get => GetValue(LineProperty);
        set => SetValue(LineProperty, value);
    }

    public bool Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override bool BypassFlowDirectionPolicies => !Points;

    public override void Render(DrawingContext context)
    {
        if (Data is null || Foreground is null) return;
        using (context.PushTransform(Matrix.CreateScale(Bounds.Width / Field, Bounds.Height / Field)))
        {
            context.DrawGeometry(
                Line > 0 ? null : Foreground,
                Line > 0 ? new Pen(Foreground, Line, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round) : null,
                Data);
        }
    }
}
