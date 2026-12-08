using System.Globalization;
using Tempo.Desktop.State;

namespace Tempo.Desktop.ViewModels;

public enum DragKind { Move, ResizeStart, ResizeEnd }

/// <summary>What a drag needs from the application: the editable event behind a chip, and a way to save the result.</summary>
public interface IEventScheduler
{
    int SnapMinutes { get; }

    /// <summary>The event behind a chip. Sample events yield an unsaved copy that becomes real on <see cref="Apply"/>.</summary>
    UserEvent? Resolve(EventItem item);

    void Apply(EventItem item, UserEvent updated);
}

public static class Scheduling
{
    public static readonly IReadOnlyList<int> SnapOptions = [5, 10, 15, 30, 60];
    public const int DefaultSnap = 15;
    public const int DayMinutes = 24 * 60;
}

/// <summary>
/// One drag of an event chip: move it to another day/time, or resize it. UI-agnostic so the rules
/// (snapping, day boundaries, cancellation) can be tested without a window.
/// Nothing is written until <see cref="Commit"/>; <see cref="Cancel"/> leaves all state untouched.
/// </summary>
public sealed class EventDragSession
{
    // Pointer travel before a press becomes a drag, so a plain click never moves anything.
    public const double StartThreshold = 4;

    public static bool ExceedsThreshold(double dx, double dy) => dx * dx + dy * dy >= StartThreshold * StartThreshold;

    private readonly IEventScheduler _scheduler;
    private readonly UserEvent _original;
    private readonly int _step;
    private readonly int _pressMinute;
    private readonly bool _timeGrid;
    private readonly int _segStart;
    private readonly int _segEnd;
    private readonly int _originalStartAbs;
    private readonly int _originalEndAbs;

    private EventDragSession(EventItem item, DragKind kind, int pressMinute, bool timeGrid, UserEvent original, IEventScheduler scheduler)
    {
        (Item, Kind, _pressMinute, _timeGrid, _original, _scheduler) = (item, kind, pressMinute, timeGrid, original, scheduler);
        _step = Math.Max(1, scheduler.SnapMinutes);
        _segStart = item.StartMinutes;
        _segEnd = Math.Max(item.EndMinutes, item.StartMinutes + 1);
        var day = item.Date.ToDateTime(TimeOnly.MinValue);
        _originalStartAbs = (int)(original.Start - day).TotalMinutes;
        _originalEndAbs = (int)(original.End - day).TotalMinutes;
        Reset();
        IsActive = true;
        item.IsDragging = true;
    }

    public EventItem Item { get; }
    public DragKind Kind { get; }
    public bool IsActive { get; private set; }

    /// <summary>False while the pointer is somewhere that is not a valid drop target.</summary>
    public bool HasTarget { get; private set; }

    public DateTime Start { get; private set; }
    public DateTime End { get; private set; }
    public bool Changed => Start != _original.Start || End != _original.End;

    // The piece of the event shown in the column under the pointer, in minutes from that day's midnight.
    public DateOnly PreviewDate { get; private set; }
    public int PreviewStartMinutes { get; private set; }
    public int PreviewEndMinutes { get; private set; }

    public string PreviewLabel => _timeGrid && !Item.IsAllDay
        ? $"{Clock(PreviewStartMinutes)} – {Clock(PreviewEndMinutes)}"
        : PreviewDate.ToString("ddd, MMM d", CultureInfo.CurrentCulture);

    public event Action? Finished;

    /// <summary>Null when this kind of drag isn't possible for the chip (read-only, all-day resize, a middle day of a long event).</summary>
    public static EventDragSession? TryStart(EventItem item, DragKind kind, int pressMinute, bool timeGrid, IEventScheduler scheduler)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(scheduler);
        if (scheduler.Resolve(item) is not { } original) return null;
        if (kind != DragKind.Move)
        {
            if (!timeGrid || item.IsAllDay) return null;
            var first = DateOnly.FromDateTime(original.Start);
            var last = DateOnly.FromDateTime(original.End);
            if (original.End > original.Start && original.End.TimeOfDay == TimeSpan.Zero) last = last.AddDays(-1);
            if (kind == DragKind.ResizeStart && item.Date != first) return null;
            if (kind == DragKind.ResizeEnd && item.Date != last) return null;
        }
        return new EventDragSession(item, kind, pressMinute, timeGrid, original, scheduler);
    }

    /// <summary>Pointer moved. <paramref name="date"/> is the day column/cell under it, or null when it is not over a valid target.</summary>
    public void Update(DateOnly? date, int pointerMinute)
    {
        if (!IsActive) return;
        if (date is not { } day) { Reset(); return; }
        HasTarget = true;

        var delta = Snap(pointerMinute - _pressMinute);
        switch (Kind)
        {
            case DragKind.Move: Move(day, delta); break;
            case DragKind.ResizeStart: ResizeStart(delta); break;
            default: ResizeEnd(delta); break;
        }
    }

    public bool Commit()
    {
        if (!IsActive) return false;
        var apply = HasTarget && Changed;
        Finish();
        if (apply) _scheduler.Apply(Item, _original with { Start = Start, End = End });
        Finished?.Invoke();
        return apply;
    }

    public void Cancel()
    {
        if (!IsActive) return;
        Finish();
        Finished?.Invoke();
    }

    private void Finish()
    {
        IsActive = false;
        Item.IsDragging = false;
    }

    private void Move(DateOnly day, int delta)
    {
        var shift = TimeSpan.FromDays(day.DayNumber - Item.Date.DayNumber);
        var start = _segStart;
        // Time only changes in a time grid; month cells and all-day rows move by whole days.
        if (_timeGrid && !Item.IsAllDay)
        {
            var length = _segEnd - _segStart;
            start = Math.Clamp(_segStart + delta, 0, Math.Max(0, Scheduling.DayMinutes - length));
            shift += TimeSpan.FromMinutes(start - _segStart);
        }
        Start = _original.Start + shift;
        End = _original.End + shift;
        PreviewDate = day;
        PreviewStartMinutes = start;
        PreviewEndMinutes = start + (_segEnd - _segStart);
    }

    private void ResizeStart(int delta)
    {
        var latest = Math.Max(_originalStartAbs, _originalEndAbs - _step);
        var start = Math.Clamp(_originalStartAbs + delta, 0, latest);
        Start = _original.Start + TimeSpan.FromMinutes(start - _originalStartAbs);
        End = _original.End;
        PreviewDate = Item.Date;
        PreviewStartMinutes = start;
        PreviewEndMinutes = Math.Min(_segEnd, Scheduling.DayMinutes);
    }

    private void ResizeEnd(int delta)
    {
        var earliest = Math.Min(_originalEndAbs, Math.Max(_originalStartAbs, 0) + _step);
        var end = Math.Clamp(_originalEndAbs + delta, earliest, Scheduling.DayMinutes);
        Start = _original.Start;
        End = _original.End + TimeSpan.FromMinutes(end - _originalEndAbs);
        PreviewDate = Item.Date;
        PreviewStartMinutes = _segStart;
        PreviewEndMinutes = end;
    }

    private void Reset()
    {
        HasTarget = false;
        (Start, End) = (_original.Start, _original.End);
        PreviewDate = Item.Date;
        PreviewStartMinutes = _segStart;
        PreviewEndMinutes = Math.Min(_segEnd, Scheduling.DayMinutes);
    }

    private int Snap(int minutes) => (int)Math.Round(minutes / (double)_step, MidpointRounding.AwayFromZero) * _step;

    private static string Clock(int minutes) =>
        DateTime.Today.AddMinutes(minutes).ToString("h:mm tt", CultureInfo.CurrentCulture);
}
