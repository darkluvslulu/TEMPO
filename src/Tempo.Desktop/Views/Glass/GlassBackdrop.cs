using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Tempo.Desktop.Views.Glass;

/// <summary>
/// In-window frosted glass: draws a live, window-aligned copy of <see cref="Source"/> (the backdrop layer) and blurs it.
/// This is genuine blur of real content, but it is NOT a Windows backdrop effect and it only sees <see cref="Source"/>,
/// never sibling panels. Place it directly under the panel it frosts, in the same grid cell; the panel supplies the tint.
/// </summary>
public sealed class GlassBackdrop : Border
{
    public static readonly StyledProperty<Visual?> SourceProperty =
        AvaloniaProperty.Register<GlassBackdrop, Visual?>(nameof(Source));

    public static readonly StyledProperty<double> BlurRadiusProperty =
        AvaloniaProperty.Register<GlassBackdrop, double>(nameof(BlurRadius), 24);

    private readonly MirrorLayer _mirror = new();

    static GlassBackdrop()
    {
        SourceProperty.Changed.AddClassHandler<GlassBackdrop>((g, _) => g._mirror.Source = g.Source);
        BlurRadiusProperty.Changed.AddClassHandler<GlassBackdrop>((g, _) => g.ApplyBlur());
    }

    public GlassBackdrop()
    {
        // The border clips (to its rounded corners); the mirror overshoots by the blur bleed so blurred edges stay outside the clip.
        ClipToBounds = true;
        IsHitTestVisible = false;
        Focusable = false;
        Child = _mirror;
        ApplyBlur();
    }

    public Visual? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    public double BlurRadius { get => GetValue(BlurRadiusProperty); set => SetValue(BlurRadiusProperty, value); }

    private void ApplyBlur()
    {
        var radius = System.Math.Max(0, BlurRadius);
        var bleed = radius * 3;
        _mirror.Margin = new Thickness(-bleed);
        _mirror.Effect = radius > 0 ? new BlurEffect { Radius = radius } : null;
    }

    /// <summary>Paints the crop of the source that lies behind this panel (plus bleed). Realigns whenever layout moves it.</summary>
    private sealed class MirrorLayer : Control
    {
        private readonly VisualBrush _brush = new() { Stretch = Stretch.Fill };
        private Visual? _source;
        private Point _origin;
        private Size _size;
        private Size _sourceSize;

        public Visual? Source
        {
            get => _source;
            set { _source = value; _brush.Visual = value; InvalidateVisual(); }
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            LayoutUpdated += OnLayoutUpdated;
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            LayoutUpdated -= OnLayoutUpdated;
            base.OnDetachedFromVisualTree(e);
        }

        private void OnLayoutUpdated(object? sender, System.EventArgs e)
        {
            if (_source is null) return;
            var origin = this.TranslatePoint(default, _source) ?? default;
            var sourceSize = _source.Bounds.Size;
            if (origin == _origin && Bounds.Size == _size && sourceSize == _sourceSize) return;
            _origin = origin;
            _size = Bounds.Size;
            _sourceSize = sourceSize;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            if (_source is null || Bounds.Width <= 0 || Bounds.Height <= 0) return;
            var origin = this.TranslatePoint(default, _source) ?? _origin;
            _brush.SourceRect = new RelativeRect(origin.X, origin.Y, Bounds.Width, Bounds.Height, RelativeUnit.Absolute);
            context.DrawRectangle(_brush, null, new Rect(Bounds.Size));
        }
    }
}
