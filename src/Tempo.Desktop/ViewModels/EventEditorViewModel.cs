using System.Windows.Input;
using Tempo.Desktop.State;

namespace Tempo.Desktop.ViewModels;

/// <summary>
/// Drives the new-event popover. It writes drafts through <see cref="IEventDraftStore"/>, so the same editor
/// serves the sample in-memory store and the persistent store without knowing which it has.
/// </summary>
public sealed class EventEditorViewModel : ViewModelBase
{
    private static readonly IReadOnlyList<TimeOnly> Slots = Enumerable.Range(0, 96)
        .Select(i => TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(i * 15))).ToList();

    private readonly IEventDraftStore _store;
    private readonly Action<DateTime> _saved;
    private readonly Func<DateTime> _now;
    private readonly RelayCommand _save;

    private bool _isOpen;
    private Guid? _editingId;
    private bool _isAllDay;
    private bool _syncing;
    private string _title = "";
    private string _location = "";
    private string _description = "";
    private DateTime? _startDate;
    private DateTime? _endDate;
    private TimeOnly _startTime;
    private TimeOnly _endTime;
    private TimeSpan _span = TimeSpan.FromHours(1);
    private CalendarOption _calendar;
    private ReminderOption _reminder;
    private bool _loading;
    private int? _colorOverride;
    public EventEditorViewModel(IEventDraftStore store, Action<DateTime> saved, Func<DateTime>? now = null)
    {
        _store = store;
        _saved = saved;
        _now = now ?? (() => DateTime.Now);
        Calendars =
        [
            new("Personal", 0), new("Work", 3), new("Family", 2), new("Health", 1),
        ];
        Reminders =
        [
            new("None", null), new("At time of event", 0), new("5 minutes before", 5),
            new("15 minutes before", 15), new("30 minutes before", 30),
            new("1 hour before", 60), new("1 day before", 1440),
        ];
        _calendar = Calendars[0];
        _reminder = Reminders[3];
        Swatches = ColorSwatch.CreateAll(PickColor);
        _save = new RelayCommand(Save, () => CanSave);
        SaveCommand = _save;
        CancelCommand = new RelayCommand(Close);
        ResetFields(DateOnly.FromDateTime(_now()));
    }

    /// <summary>The calendars to offer. Replaced once real calendars are loaded from the database.</summary>
    public IReadOnlyList<CalendarOption> Calendars { get; private set; }

    /// <summary>Points the editor at the calendars the database actually holds, keeping the current choice if it survived.</summary>
    public void SetCalendars(IReadOnlyList<CalendarOption> calendars)
    {
        ArgumentNullException.ThrowIfNull(calendars);
        if (calendars.Count == 0) return;
        var current = _calendar;
        Calendars = calendars;
        OnChanged(nameof(Calendars));
        SelectedCalendar = calendars.FirstOrDefault(c => c == current) ?? calendars[0];
    }
    public IReadOnlyList<ReminderOption> Reminders { get; }
    // Instance property, not static: the editor template binds it through the view model.
    public IReadOnlyList<TimeOnly> TimeSlots { get; } = Slots;
    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        private set => Set(ref _isOpen, value);
    }

    public string Title
    {
        get => _title;
        set { if (Set(ref _title, value)) Revalidate(); }
    }

    public string Location { get => _location; set => Set(ref _location, value); }
    public string Description { get => _description; set => Set(ref _description, value); }
    public CalendarOption SelectedCalendar
    {
        get => _calendar;
        set
        {
            if (value is null || !Set(ref _calendar, value)) return;
            // A new calendar brings its own colour unless the user picks one afterwards.
            if (!_loading) { _colorOverride = null; SyncSwatches(); }
        }
    }

    public ReminderOption SelectedReminder { get => _reminder; set { if (value is not null) Set(ref _reminder, value); } }

    public IReadOnlyList<ColorSwatch> Swatches { get; }

    /// <summary>The id of the event written by the last successful save.</summary>
    public Guid? LastSavedId { get; private set; }

    public bool IsEditing => _editingId is not null;

    private void PickColor(int index)
    {
        _colorOverride = index == _calendar.Palette ? null : index;
        SyncSwatches();
    }

    private void SyncSwatches()
    {
        var current = _colorOverride ?? _calendar.Palette;
        foreach (var s in Swatches) s.IsSelected = s.Index == current;
    }

    public bool IsAllDay
    {
        get => _isAllDay;
        set { if (Set(ref _isAllDay, value)) { OnChanged(nameof(ShowTimes)); Revalidate(); } }
    }

    public bool ShowTimes => !_isAllDay;

    public DateTime? StartDate
    {
        get => _startDate;
        set
        {
            var old = _startDate;
            if (!Set(ref _startDate, value?.Date)) return;
            StartMoved(old);
        }
    }

    public TimeOnly StartTime
    {
        get => _startTime;
        set
        {
            if (!Set(ref _startTime, value)) return;
            if (_isAllDay) Revalidate(); else ShiftEnd();
        }
    }

    public DateTime? EndDate
    {
        get => _endDate;
        set { if (Set(ref _endDate, value?.Date)) EndChanged(); }
    }

    public TimeOnly EndTime
    {
        get => _endTime;
        set { if (Set(ref _endTime, value)) EndChanged(); }
    }

    public string? Error
    {
        get
        {
            if (_startDate is null || _endDate is null) return null;
            if (_isAllDay) return _endDate < _startDate ? "The end date can't be before the start date." : null;
            return End <= Start ? "The event must end after it starts." : null;
        }
    }

    public bool HasError => Error is not null;
    public bool CanSave => !string.IsNullOrWhiteSpace(_title) && _startDate is not null && _endDate is not null && !HasError;

    private DateTime Start => (_startDate ?? DateTime.Today).Date + _startTime.ToTimeSpan();
    private DateTime End => (_endDate ?? DateTime.Today).Date + _endTime.ToTimeSpan();

    public void Open(DateOnly date)
    {
        _editingId = null;
        OnChanged(nameof(IsEditing));
        ResetFields(date);
        IsOpen = true;
    }

    /// <summary>Opens an existing in-memory event for editing; saving replaces it.</summary>
    public void Edit(UserEvent e)
    {
        ArgumentNullException.ThrowIfNull(e);
        ResetFields(DateOnly.FromDateTime(e.Start));
        _syncing = true;
        Title = e.Title;
        Location = e.Location;
        Description = e.Description;
        _loading = true;
        SelectedCalendar = Calendars.FirstOrDefault(c => c == e.Calendar) ?? e.Calendar;
        _loading = false;
        _colorOverride = e.ColorIndex;
        SyncSwatches();
        SelectedReminder = Reminders.FirstOrDefault(r => r == e.Reminder) ?? e.Reminder;
        IsAllDay = e.IsAllDay;
        StartDate = e.Start.Date;
        StartTime = TimeOnly.FromDateTime(e.Start);
        EndDate = e.End.Date;
        EndTime = TimeOnly.FromDateTime(e.End);
        if (!e.IsAllDay && e.End > e.Start) _span = e.End - e.Start;
        _syncing = false;
        Revalidate();
        _editingId = e.Id;
        OnChanged(nameof(IsEditing));
        IsOpen = true;
    }

    public void Close() => IsOpen = false;

    private void ResetFields(DateOnly date)
    {
        var now = _now();
        var start = date == DateOnly.FromDateTime(now)
            ? new TimeOnly(Math.Min(now.Hour + 1, 22), 0)
            : new TimeOnly(9, 0);

        _syncing = true;
        Title = "";
        Location = "";
        Description = "";
        SelectedCalendar = Calendars[0];
        SelectedReminder = Reminders[3];
        IsAllDay = false;
        _span = TimeSpan.FromHours(1);
        StartDate = date.ToDateTime(TimeOnly.MinValue);
        StartTime = start;
        EndDate = date.ToDateTime(TimeOnly.MinValue);
        EndTime = start.AddHours(1);
        _syncing = false;
        Revalidate();
    }

    private void StartMoved(DateTime? old)
    {
        if (_syncing) return;
        if (_startDate is null || old is null) { Revalidate(); return; }
        if (_isAllDay && _endDate is not null)
        {
            _syncing = true;
            EndDate = _endDate.Value + (_startDate.Value - old.Value);
            _syncing = false;
            Revalidate();
            return;
        }
        ShiftEnd();
    }

    // Keeps the event's duration when the start moves, like the system calendar does.
    private void ShiftEnd()
    {
        if (_syncing) return;
        if (_startDate is null) { Revalidate(); return; }
        var end = Start + _span;
        _syncing = true;
        EndDate = end.Date;
        EndTime = TimeOnly.FromDateTime(end);
        _syncing = false;
        Revalidate();
    }

    private void EndChanged()
    {
        if (_syncing) return;
        if (!_isAllDay && _startDate is not null && _endDate is not null && End > Start)
            _span = End - Start;
        Revalidate();
    }

    private void Revalidate()
    {
        OnChanged(nameof(Error));
        OnChanged(nameof(HasError));
        OnChanged(nameof(CanSave));
        _save.RaiseCanExecuteChanged();
    }

    private void Save()
    {
        if (!CanSave) return;
        var start = _isAllDay ? _startDate!.Value.Date : Start;
        var end = _isAllDay ? _endDate!.Value.Date : End;
        var saved = new UserEvent(_title.Trim(), start, end, _isAllDay, _calendar,
            _location.Trim(), _description.Trim(), _reminder)
        { ColorIndex = _colorOverride };
        var id = _editingId ?? saved.Id;
        _store.Replace(saved with { Id = id });
        LastSavedId = id;
        Close();
        _saved(start);
    }
}
