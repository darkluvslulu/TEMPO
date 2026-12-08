using Avalonia;
using Avalonia.Controls;

namespace Tempo.Desktop.Views;

/// <summary>Which edge of an event chip a resize grip belongs to.</summary>
public enum ResizeEdge { None, Top, Bottom }

/// <summary>
/// Marks a grip as the top or bottom resize edge of an event chip.
/// </summary>
/// <remarks>
/// This used to be a string stuffed into <see cref="Control.Tag"/>. Tag is a mutable, untyped property that
/// anything — a style, a binding, this code — can overwrite, and a typo silently turned "drag the top edge"
/// into "drag the bottom edge". An attached property of an enum type cannot be set to an unrecognised value.
/// </remarks>
public static class ResizeHandle
{
    public static readonly AttachedProperty<ResizeEdge> EdgeProperty =
        AvaloniaProperty.RegisterAttached<Control, ResizeEdge>("Edge", typeof(ResizeHandle));

    public static void SetEdge(Control control, ResizeEdge value)
    {
        ArgumentNullException.ThrowIfNull(control);
        control.SetValue(EdgeProperty, value);
    }

    public static ResizeEdge GetEdge(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        return control.GetValue(EdgeProperty);
    }
}
