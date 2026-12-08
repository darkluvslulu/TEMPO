using System.Globalization;
using Avalonia;
using Tempo.Desktop.Sample;

namespace Tempo.Desktop.ViewModels;

public enum CalendarViewMode { Day, Week, Month, Year, Agenda }

/// <summary>
/// Where the user is in the calendar: the date on screen plus the month and day they last selected.
/// Month and year paging keep that intent, so 31 March → next → previous is 31 March again rather than
/// 30 March. <see cref="Date"/> clamps the intent into a real date for rendering; paging never rewrites it.
/// </summary>
public readonly record struct CalendarAnchor(int Year, int Month, int Day)
{
    public static CalendarAnchor From(DateOnly date) => new(date.Year, date.Month, date.Day);

    /// <summary>The concrete date to display: 31 April becomes 30 April, but the stored day stays 31.</summary>
    public DateOnly Date => new(Year, Month, Math.Min(Day, DateTime.DaysInMonth(Year, Month)));

    /// <summary>Moves to another month of the same year, keeping the selected day.</summary>
    public CalendarAnchor InMonth(int year, int month) => this with { Year = year, Month = month };
}

public sealed record NavItem(string Title, CalendarViewMode Mode)
{
    // Matches an "Icon{Name}" glyph in Styles/Icons.axaml.
    public string IconKind => Mode.ToString();
    public string Tooltip => Shortcuts.Tip($"{Title} view", Shortcuts.ViewAction(Mode));
}

public sealed record DayColumn(DateOnly Date, bool IsToday, bool IsWeekend, double NowOffset)
{
    public string Weekday => Date.ToString("ddd", CultureInfo.CurrentCulture).ToUpperInvariant();
    public string DayNumber => Date.Day.ToString(CultureInfo.CurrentCulture);
    public Thickness NowMargin => new(0, NowOffset, 0, 0);
    // Instance property, not static: XAML binds it through the row's data context.
    public IReadOnlyList<int> HourSlots { get; } = CalendarMath.Slots;
    public IReadOnlyList<EventItem> AllDay { get; init; } = [];
    public IReadOnlyList<EventItem> Timed { get; init; } = [];
}

public sealed record MonthCell(DateOnly Date, bool InMonth, bool IsToday, bool IsWeekend)
{
    public string DayNumber => Date.Day.ToString(CultureInfo.CurrentCulture);
    public IReadOnlyList<EventItem> VisibleEvents { get; init; } = [];
    public int More { get; init; }
    public bool HasMore => More > 0;
    public string MoreText => $"+{More} more";
}

public static class CalendarMath
{
    public const double HourHeight = 56;
    public static readonly IReadOnlyList<int> Slots = Enumerable.Range(0, 24).ToList();

    public static IReadOnlyList<string> WeekdayHeaders() =>
        Enumerable.Range(0, 7).Select(i => WeekStart(new DateOnly(2024, 1, 1)).AddDays(i)
            .ToString("ddd", CultureInfo.CurrentCulture).ToUpperInvariant()).ToList();

    // Always 6 Monday-first weeks so the grid height never jumps between months.
    public static IReadOnlyList<MonthCell> MonthCells(DateOnly anchor, DateOnly today)
    {
        var first = new DateOnly(anchor.Year, anchor.Month, 1);
        var start = WeekStart(first);
        return Enumerable.Range(0, 42).Select(i =>
        {
            var d = start.AddDays(i);
            return new MonthCell(d, d.Month == anchor.Month, d == today,
                d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);
        }).ToList();
    }

    public static DateOnly WeekStart(DateOnly date)
    {
        var diff = ((int)date.DayOfWeek + 6) % 7; // Monday-first
        return date.AddDays(-diff);
    }

    /// <summary>
    /// Pages the calendar by one unit of the current view. Month and year paging keep the day the user
    /// chose, so stepping through a shorter month and back returns to the original date.
    /// </summary>
    public static CalendarAnchor Shift(CalendarAnchor anchor, CalendarViewMode mode, int direction) => mode switch
    {
        CalendarViewMode.Day => CalendarAnchor.From(anchor.Date.AddDays(direction)),
        CalendarViewMode.Week => CalendarAnchor.From(anchor.Date.AddDays(7 * direction)),
        CalendarViewMode.Month => ShiftMonths(anchor, direction),
        CalendarViewMode.Agenda => CalendarAnchor.From(anchor.Date.AddDays(Agenda.Days * direction)),
        _ => ShiftYears(anchor, direction),
    };

    private static CalendarAnchor ShiftMonths(CalendarAnchor anchor, int direction)
    {
        // Work in absolute month numbers so December → January crosses the year correctly.
        var month = anchor.Year * 12 + (anchor.Month - 1) + direction;
        var year = month / 12;
        var monthOfYear = month % 12;
        if (monthOfYear < 0) { monthOfYear += 12; year--; }
        return anchor.InMonth(year, monthOfYear + 1);
    }

    private static CalendarAnchor ShiftYears(CalendarAnchor anchor, int direction)
        => anchor with { Year = anchor.Year + direction };

    // Compact titles drop the year so they fit beside the toolbar controls in a narrow window.
    public static string Title(DateOnly date, CalendarViewMode mode, bool compact = false)
    {
        var c = CultureInfo.CurrentCulture;
        switch (mode)
        {
            case CalendarViewMode.Day:
                return compact ? date.ToString("ddd, MMM d", c) : date.ToString("dddd, MMMM d, yyyy", c);
            case CalendarViewMode.Week:
                var s = WeekStart(date);
                var e = s.AddDays(6);
                if (compact) return s.Month == e.Month ? $"{s.ToString("MMM d", c)} – {e.Day}" : $"{s.ToString("MMM d", c)} – {e.ToString("MMM d", c)}";
                if (s.Year != e.Year) return $"{s.ToString("MMM d, yyyy", c)} – {e.ToString("MMM d, yyyy", c)}";
                if (s.Month != e.Month) return $"{s.ToString("MMM d", c)} – {e.ToString("MMM d", c)}, {e.Year}";
                return $"{s.ToString("MMMM d", c)} – {e.Day}, {e.Year}";
            case CalendarViewMode.Month:
                return date.ToString(compact ? "MMM yyyy" : "MMMM yyyy", c);
            case CalendarViewMode.Agenda:
                var a = date.AddDays(Agenda.Days - 1);
                return compact
                    ? $"{date.ToString("MMM d", c)} – {a.ToString("MMM d", c)}"
                    : $"{date.ToString("MMM d", c)} – {a.ToString("MMM d, yyyy", c)}";
            default:
                return date.Year.ToString(c);
        }
    }

    // Week shows seven columns, Day just the anchor date; both use the same time grid.
    public static IReadOnlyList<DayColumn> WeekDays(DateOnly date, DateTime now, CalendarViewMode mode = CalendarViewMode.Week)
    {
        var today = DateOnly.FromDateTime(now);
        var offset = now.TimeOfDay.TotalHours * HourHeight;
        var start = mode == CalendarViewMode.Day ? date : WeekStart(date);
        return Enumerable.Range(0, mode == CalendarViewMode.Day ? 1 : 7).Select(i =>
        {
            var d = start.AddDays(i);
            return new DayColumn(d, d == today, d.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday, offset);
        }).ToList();
    }
}

public sealed class CalendarPageViewModel : ViewModelBase
{
    private readonly IEventScheduler? _scheduler;

    public CalendarPageViewModel(CalendarViewMode mode) : this(mode, DateOnly.FromDateTime(DateTime.Today), DateTime.Now) { }

    public CalendarPageViewModel(CalendarViewMode mode, DateOnly anchor, DateTime now, ISampleEventSource? events = null,
        IEventScheduler? scheduler = null)
    {
        _scheduler = scheduler;
        Mode = mode;
        Title = mode.ToString();
        Subtitle = $"{mode} view — layout arrives in a later milestone.";
        var source = events ?? new SampleEventSource();
        var today = DateOnly.FromDateTime(now);

        if (mode is CalendarViewMode.Week or CalendarViewMode.Day)
        {
            var days = CalendarMath.WeekDays(anchor, now, mode);
            var byDate = Load(source, days[0].Date, days[^1].Date);
            WeekDays = days.Select(d =>
            {
                var list = byDate.GetValueOrDefault(d.Date) ?? [];
                var timed = list.Where(e => !e.IsAllDay).ToList();
                var layout = EventLayout.Arrange(timed.Select(e => (e.StartMinutes, e.EndMinutes)).ToList());
                for (var i = 0; i < timed.Count; i++) (timed[i].Column, timed[i].Columns) = layout[i];
                return d with { AllDay = list.Where(e => e.IsAllDay).ToList(), Timed = timed };
            }).ToList();
            HasAllDay = WeekDays.Any(d => d.AllDay.Count > 0);
        }
        else WeekDays = [];

        if (mode == CalendarViewMode.Month)
        {
            var cells = CalendarMath.MonthCells(anchor, today);
            var byDate = Load(source, cells[0].Date, cells[^1].Date);
            MonthCells = cells.Select(c =>
            {
                var list = byDate.GetValueOrDefault(c.Date) ?? [];
                var more = list.Count > 3 ? list.Count - 2 : 0;
                return c with { VisibleEvents = more > 0 ? list.Take(2).ToList() : list, More = more };
            }).ToList();
        }
        else MonthCells = [];

        if (mode == CalendarViewMode.Agenda)
        {
            var byDate = Load(source, anchor, anchor.AddDays(Agenda.Days - 1));
            AgendaDays = Agenda.Build(byDate.Values.SelectMany(x => x), anchor, today,
                openDay: (_scheduler as IEventActions) is { } a ? a.ShowDay : null);
            HasAgendaEvents = AgendaDays.Any(d => d.HasEvents);
        }
        else AgendaDays = [];

        if (mode == CalendarViewMode.Year)
        {
            // Year only needs to know which days have events; building an EventItem per event for 365 days
            // cost more than the rest of the page put together.
            var dates = source.GetEvents(new DateOnly(anchor.Year, 1, 1), new DateOnly(anchor.Year, 12, 31))
                .Select(e => e.Date)
                .ToHashSet();
            var a = _scheduler as IEventActions;
            YearMonths = YearCalendar.Build(anchor.Year, today, dates, a is null ? null : a.ShowDay, a is null ? null : a.ShowMonth);
        }
        else YearMonths = [];

    }

    public bool HasAllDay { get; }
    public IReadOnlyList<AgendaDay> AgendaDays { get; }
    public bool HasAgendaEvents { get; }
    public bool IsAgenda => Mode == CalendarViewMode.Agenda;
    public bool ShowAgendaEmpty => IsAgenda && !HasAgendaEvents;

    // All-day first, then by start time.
    private Dictionary<DateOnly, List<EventItem>> Load(ISampleEventSource source, DateOnly from, DateOnly to) =>
        source.GetEvents(from, to)
            .Select(e => (e.Date, Item: new EventItem(e, Select)))
            .GroupBy(x => x.Date)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Item)
                .OrderByDescending(i => i.IsAllDay).ThenBy(i => i.StartMinutes).ToList());

    private EventItem? _selected;

    public EventItem? SelectedEvent => _selected;

    public bool ClearSelection()
    {
        if (_selected is null) return false;
        _selected.IsSelected = false;
        _selected = null;
        OnChanged(nameof(SelectedEvent));
        return true;
    }

    private void Select(EventItem item)
    {
        if (_selected is not null) _selected.IsSelected = false;
        _selected = ReferenceEquals(_selected, item) ? null : item;
        if (_selected is not null) _selected.IsSelected = true;
        OnChanged(nameof(SelectedEvent));
    }

    /// <summary>Selects the chip for an in-memory event, e.g. one that was just dropped.</summary>
    public void SelectOwner(Guid id)
    {
        var item = WeekDays.SelectMany(d => d.Timed.Concat(d.AllDay))
            .Concat(MonthCells.SelectMany(c => c.VisibleEvents))
            .Concat(AgendaDays.SelectMany(d => d.Events))
            .FirstOrDefault(e => e.OwnerId == id);
        if (item is not null) EnsureSelected(item);
    }

    // Unlike a click, never toggles: double-click and right-click must leave the chip selected.
    private void EnsureSelected(EventItem item)
    {
        if (!ReferenceEquals(_selected, item)) Select(item);
    }

    /// <summary>Double-click: select the chip and open its details.</summary>
    public void Open(EventItem item)
    {
        if (_scheduler is not IEventActions actions) return;
        EnsureSelected(item);
        actions.Edit(item);
    }

    /// <summary>Right-click: select the chip and show its menu at a window position.</summary>
    public void OpenMenu(EventItem item, double x, double y)
    {
        if (_scheduler is not IEventActions actions) return;
        EnsureSelected(item);
        actions.ShowMenu(item, x, y);
    }

    public EventDragSession? Drag { get; private set; }
    public bool IsDragging => Drag is { IsActive: true };

    /// <summary>Starts dragging a chip. Null if one is already in flight or the chip can't be changed that way.</summary>
    public EventDragSession? BeginDrag(EventItem item, DragKind kind, int pressMinute)
    {
        if (_scheduler is null || IsDragging || IsAgenda) return null;
        var session = EventDragSession.TryStart(item, kind, pressMinute, IsTimeGrid, _scheduler);
        if (session is null) return null;
        session.Finished += () => { if (ReferenceEquals(Drag, session)) Drag = null; };
        Drag = session;
        return session;
    }

    public void CancelDrag() => Drag?.Cancel();

    public CalendarViewMode Mode { get; }
    public string Title { get; }
    public string Subtitle { get; }
    public bool IsWeek => Mode == CalendarViewMode.Week;
    public bool IsTimeGrid => Mode is CalendarViewMode.Week or CalendarViewMode.Day;
    public bool IsYear => Mode == CalendarViewMode.Year;
    public IReadOnlyList<YearMonth> YearMonths { get; }
    public bool IsMonth => Mode == CalendarViewMode.Month;
    public IReadOnlyList<MonthCell> MonthCells { get; }
    // Built on first binding: only the views that show them should pay for formatting 31 strings.
    private IReadOnlyList<string>? _weekdayHeaders;
    private IReadOnlyList<string>? _hours;

    public IReadOnlyList<string> WeekdayHeaders => _weekdayHeaders ??= CalendarMath.WeekdayHeaders();
    public IReadOnlyList<DayColumn> WeekDays { get; }
    public IReadOnlyList<string> Hours => _hours ??= Enumerable.Range(0, 24)
        .Select(h => h == 0 ? "" : DateTime.Today.AddHours(h).ToString("h tt", CultureInfo.CurrentCulture))
        .ToList();
    // Instance property, not static: XAML binds it through the page's data context.
    public IReadOnlyList<int> HourSlots { get; } = CalendarMath.Slots;
}
