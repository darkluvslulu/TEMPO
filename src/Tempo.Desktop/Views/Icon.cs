using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Tempo.Desktop.Views;

/// <summary>
/// Outline vector icon drawn on a 24-unit grid with one shared stroke weight.
/// Pick a glyph with <see cref="Kind"/> (resolves the "Icon{Kind}" geometry from Icons.axaml).
/// Colour follows the inherited Foreground, so hover and selected states recolour it for free.
/// </summary>
public sealed class Icon : Control
{
    private const double Grid = 24;

    public static readonly StyledProperty<string?> KindProperty = AvaloniaProperty.Register<Icon, string?>(nameof(Kind));
    public static readonly StyledProperty<double> SizeProperty = AvaloniaProperty.Register<Icon, double>(nameof(Size), 18);
    public static readonly StyledProperty<double> StrokeProperty = AvaloniaProperty.Register<Icon, double>(nameof(Stroke), 1.7);
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();

    static Icon()
    {
        AffectsRender<Icon>(KindProperty, StrokeProperty, ForegroundProperty);
        AffectsMeasure<Icon>(SizeProperty);
    }

    public Icon()
    {
        IsHitTestVisible = false;
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
    }

    public string? Kind { get => GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public double Size { get => GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public double Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Kind is null || Foreground is null) return;
        if (Avalonia.Application.Current is null || !Avalonia.Application.Current.TryFindResource("Icon" + Kind, ActualThemeVariant, out var res)
            || res is not Geometry geometry) return;

        var scale = Math.Min(Bounds.Width, Bounds.Height) / Grid;
        var pen = new Pen(Foreground, Stroke, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            context.DrawGeometry(null, pen, geometry);
    }
}
