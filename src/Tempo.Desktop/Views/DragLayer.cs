using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Tempo.Desktop.ViewModels;

namespace Tempo.Desktop.Views;

/// <summary>
/// Transparent overlay drawn above a calendar grid while an event is dragged: a tinted drop-target
/// highlight and a floating preview of the event. Never receives input.
/// </summary>
public sealed class DragLayer : Canvas
{
    private readonly Border _target = new() { Classes = { "drag-target" }, IsVisible = false };
    private readonly Border _ghost = new() { Classes = { "drag-ghost" }, IsVisible = false };
    private readonly Border _fill = new() { Classes = { "drag-ghost-fill" } };
    private readonly Border _bar = new() { Classes = { "event-bar" } };
    private readonly TextBlock _title = new() { Classes = { "event-title" }, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _time = new() { Classes = { "event-time" }, TextTrimming = TextTrimming.CharacterEllipsis };

    public DragLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;

        var text = new StackPanel { Margin = new Thickness(7, 4, 6, 2), Spacing = 1, VerticalAlignment = VerticalAlignment.Top };
        text.Children.Add(_title);
        text.Children.Add(_time);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(_bar);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        _fill.Child = grid;
        _ghost.Child = _fill;

        Children.Add(_target);
        Children.Add(_ghost);
    }

    public void Show(Rect? target, Rect ghost, EventItem item, string label)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (target is { } t) Place(_target, t); else _target.IsVisible = false;

        _fill.Background = item.Fill;
        _bar.Background = item.Accent;
        _title.Text = item.Title;
        _title.Foreground = _time.Foreground = item.TextBrush;
        _time.Text = label;
        _time.IsVisible = ghost.Height >= 38;
        Place(_ghost, ghost);
    }

    public void Hide()
    {
        _target.IsVisible = false;
        _ghost.IsVisible = false;
    }

    private static void Place(Border b, Rect r)
    {
        SetLeft(b, r.X);
        SetTop(b, r.Y);
        b.Width = Math.Max(0, r.Width);
        b.Height = Math.Max(0, r.Height);
        b.IsVisible = true;
    }
}
