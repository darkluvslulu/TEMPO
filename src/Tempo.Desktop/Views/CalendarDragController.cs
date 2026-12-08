using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tempo.Desktop.ViewModels;

namespace Tempo.Desktop.Views;

/// <summary>
/// Turns pointer input on event chips into drag sessions and draws the live preview. It only does geometry
/// (pointer to day/minute) and drawing; every scheduling rule lives in <see cref="EventDragSession"/>.
/// </summary>
public sealed class CalendarDragController
{
    private const double EdgeZone = 28;
    private const double MaxScrollStep = 14;

    private readonly UserControl _host;
    private readonly ItemsControl _weekColumns;
    private readonly ScrollViewer _scroller;
    private readonly DragLayer _weekLayer;
    private readonly ItemsControl _monthGrid;
    private readonly DragLayer _monthLayer;
    private readonly DispatcherTimer _autoScroll;

    private (EventItem Item, DragKind Kind, Point Origin, int Minute)? _pending;
    private EventDragSession? _session;
    private IPointer? _pointer;
    private Point _hostPoint;

    public CalendarDragController(UserControl host, ItemsControl weekColumns, ScrollViewer scroller, DragLayer weekLayer,
        ItemsControl monthGrid, DragLayer monthLayer)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(weekColumns);
        ArgumentNullException.ThrowIfNull(scroller);
        ArgumentNullException.ThrowIfNull(weekLayer);
        ArgumentNullException.ThrowIfNull(monthGrid);
        ArgumentNullException.ThrowIfNull(monthLayer);
        (_host, _weekColumns, _scroller, _weekLayer, _monthGrid, _monthLayer) =
            (host, weekColumns, scroller, weekLayer, monthGrid, monthLayer);
        _autoScroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _autoScroll.Tick += (_, _) => AutoScroll();

        // Tunnel so we see presses before the chip's button handles them; plain clicks still reach the button.
        host.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel, true);
        host.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel, true);
        host.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel, true);
        host.PointerCaptureLost += (_, _) => { if (_session is { IsActive: true }) _session.Cancel(); };
    }

    private CalendarPageViewModel? Page => _host.DataContext as CalendarPageViewModel;

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        _pending = null;
        if (Page is not { IsDragging: false } page || !e.GetCurrentPoint(_host).Properties.IsLeftButtonPressed) return;
        if (Hit(e.Source as Visual) is not { } hit) return;

        var minute = 0;
        if (page.IsTimeGrid && _weekColumns.TranslatePoint(default, _host) is not null)
            minute = MinuteAt(e.GetPosition(_weekColumns).Y);
        _pending = (hit.Item, hit.Kind, e.GetPosition(_host), minute);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        _hostPoint = e.GetPosition(_host);

        if (_session is null)
        {
            if (_pending is not { } p) return;
            if (!e.GetCurrentPoint(_host).Properties.IsLeftButtonPressed) { _pending = null; return; }
            if (!EventDragSession.ExceedsThreshold(_hostPoint.X - p.Origin.X, _hostPoint.Y - p.Origin.Y)) return;
            Begin(e, p);
            if (_session is null) return;
        }

        e.Handled = true;
        Refresh();
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        _pending = null;
        if (_session is not { IsActive: true } session) return;
        e.Handled = true;
        if (session.HasTarget) session.Commit(); else session.Cancel();
    }

    private void Begin(PointerEventArgs e, (EventItem Item, DragKind Kind, Point Origin, int Minute) p)
    {
        _pending = null;
        var session = Page?.BeginDrag(p.Item, p.Kind, p.Minute);
        if (session is null) return;

        _session = session;
        session.Finished += End;
        _pointer = e.Pointer;
        e.Pointer.Capture(_host);
        _host.Cursor = new Cursor(p.Kind == DragKind.Move ? StandardCursorType.SizeAll : StandardCursorType.SizeNorthSouth);
        if (Page?.IsTimeGrid == true && !p.Item.IsAllDay) _autoScroll.Start();
    }

    private void End()
    {
        _autoScroll.Stop();
        _weekLayer.Hide();
        _monthLayer.Hide();
        _host.Cursor = null;
        _pointer?.Capture(null);
        _pointer = null;
        _session = null;
        _pending = null;
    }

    // Re-evaluates the drop target from the last known pointer position, then redraws the preview.
    private void Refresh()
    {
        if (_session is not { IsActive: true } s || Page is not { } page) return;
        if (page.IsTimeGrid) UpdateTimeGrid(s, page); else UpdateMonth(s, page);
    }

    private void UpdateTimeGrid(EventDragSession s, CalendarPageViewModel page)
    {
        var days = page.WeekDays;
        var width = _weekColumns.Bounds.Width;
        if (days.Count == 0 || width <= 0 || _host.TranslatePoint(_hostPoint, _weekColumns) is not { } p) return;

        DateOnly? date = null;
        if (s.Kind != DragKind.Move) date = s.Item.Date;
        else if (p.X >= 0 && p.X < width)
        {
            var inScroller = _host.TranslatePoint(_hostPoint, _scroller) is { } sp && sp.Y >= 0 && sp.Y <= _scroller.Bounds.Height;
            // All-day chips can be dropped from anywhere over the grid; timed ones need a time under the pointer.
            if (inScroller || s.Item.IsAllDay) date = days[(int)(p.X / (width / days.Count))].Date;
        }

        s.Update(date, MinuteAt(p.Y));
        if (!s.HasTarget) { _weekLayer.Hide(); return; }

        var index = s.PreviewDate.DayNumber - days[0].Date.DayNumber;
        if (index < 0 || index >= days.Count) { _weekLayer.Hide(); return; }
        var colW = width / days.Count;
        var hour = CalendarMath.HourHeight / 60;

        Rect ghost;
        Rect? target = null;
        if (s.Item.IsAllDay)
        {
            ghost = new Rect(index * colW + 6, _scroller.Offset.Y + 8, colW - 10, 22);
            target = new Rect(index * colW, 0, colW, _weekColumns.Bounds.Height);
        }
        else
        {
            var top = s.PreviewStartMinutes * hour + 1;
            var height = Math.Max((s.PreviewEndMinutes - s.PreviewStartMinutes) * hour - 2, 22);
            ghost = new Rect(index * colW + 1, top, colW - 3, height);
            if (s.Kind == DragKind.Move) target = new Rect(index * colW, 0, colW, _weekColumns.Bounds.Height);
        }
        _weekLayer.Show(target, ghost, s.Item, s.PreviewLabel);
    }

    private void UpdateMonth(EventDragSession s, CalendarPageViewModel page)
    {
        var (w, h) = (_monthGrid.Bounds.Width, _monthGrid.Bounds.Height);
        if (w <= 0 || h <= 0 || _host.TranslatePoint(_hostPoint, _monthGrid) is not { } p) return;

        DateOnly? date = null;
        if (p.X >= 0 && p.X < w && p.Y >= 0 && p.Y < h)
        {
            var i = (int)(p.Y / (h / 6)) * 7 + (int)(p.X / (w / 7));
            if (i >= 0 && i < page.MonthCells.Count) date = page.MonthCells[i].Date;
        }

        s.Update(date, 0);
        if (!s.HasTarget) { _monthLayer.Hide(); return; }

        var cell = s.PreviewDate.DayNumber - page.MonthCells[0].Date.DayNumber;
        if (cell < 0 || cell >= page.MonthCells.Count) { _monthLayer.Hide(); return; }
        var (cw, ch) = (w / 7, h / 6);
        var (col, row) = (cell % 7, cell / 7);
        _monthLayer.Show(new Rect(col * cw + 1, row * ch + 1, cw - 2, ch - 2),
            new Rect(col * cw + 8, row * ch + Math.Min(36, ch - 44), cw - 16, 38), s.Item, s.PreviewLabel);
    }

    // Scrolls the time grid while a drag sits near its top or bottom edge, then keeps the preview in step.
    private void AutoScroll()
    {
        if (_session is not { IsActive: true } || _host.TranslatePoint(_hostPoint, _scroller) is not { } p) return;
        var h = _scroller.Bounds.Height;
        double step = 0;
        if (p.Y < EdgeZone) step = -MaxScrollStep * Math.Min(1, (EdgeZone - p.Y) / EdgeZone);
        else if (p.Y > h - EdgeZone) step = MaxScrollStep * Math.Min(1, (p.Y - (h - EdgeZone)) / EdgeZone);
        if (step == 0) return;

        var max = Math.Max(0, _scroller.Extent.Height - _scroller.Viewport.Height);
        var y = Math.Clamp(_scroller.Offset.Y + step, 0, max);
        if (y == _scroller.Offset.Y) return;
        _scroller.Offset = new Vector(_scroller.Offset.X, y);
        Refresh();
    }

    private static int MinuteAt(double y) => (int)Math.Round(y / CalendarMath.HourHeight * 60);

    internal static (EventItem Item, DragKind Kind)? Hit(Visual? source)
    {
        var kind = DragKind.Move;
        for (var v = source; v is not null; v = v.GetVisualParent())
        {
            if (v is Border b && b.Classes.Contains("resize-handle"))
                kind = ResizeHandle.GetEdge(b) == ResizeEdge.Top ? DragKind.ResizeStart : DragKind.ResizeEnd;
            if (v is Button { DataContext: EventItem item } button && (button.Classes.Contains("event") || button.Classes.Contains("agenda-row")))
                return (item, kind);
        }
        return null;
    }
}
