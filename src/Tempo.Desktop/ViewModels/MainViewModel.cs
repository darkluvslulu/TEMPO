using System.Windows.Input;
using Tempo.Desktop.Sample;
using Tempo.Desktop.State;

namespace Tempo.Desktop.ViewModels;

public sealed class MainViewModel : ViewModelBase, IEventActions
{
    private NavItem _selected;
    private ViewModelBase _currentPage;
    // The selected position. Paging keeps its month/day intent; only an explicit date choice resets it.
    private CalendarAnchor _anchor = CalendarAnchor.From(DateOnly.FromDateTime(DateTime.Today));

    private readonly IEventDraftStore _store;
    private readonly PersistentEventStore? _persistentStore;
    private readonly Action<Action> _dispatch;
    private readonly HashSet<SampleKey> _movedSamples = [];
    private readonly ISampleEventSource _source;
    private int _loadGeneration;
    private Task _pendingLoad = Task.CompletedTask;

    /// <summary>Sample data only: the shape the tests and the visual design were built against.</summary>
    public MainViewModel() : this(null, includeSamples: true, dispatch: null)
    {
    }

    /// <summary>
    /// <paramref name="store"/> is the real event store or null for a fresh in-memory one. Sample events are
    /// generated for design work and tests; a real calendar passes <paramref name="includeSamples"/> false so
    /// fabricated events never appear beside a user's own. <paramref name="dispatch"/> marshals background
    /// completions onto the UI thread; without one they run inline, which is what the tests want.
    /// </summary>
    public MainViewModel(IEventDraftStore? store, bool includeSamples = true, Action<Action>? dispatch = null)
    {
        _store = store ?? new InMemoryEventStore();
        _persistentStore = store as PersistentEventStore;
        _dispatch = dispatch ?? (static action => action());
        var samples = includeSamples
            ? new SuppressedSampleSource(new SampleEventSource(), _movedSamples)
            : EmptyEventSource.Instance as ISampleEventSource;
        _source = includeSamples ? new CompositeEventSource(samples, _store) : _store;
        Editor = new EventEditorViewModel(_store, OnEventSaved);
        Items =
        [
            new NavItem("Day", CalendarViewMode.Day),
            new NavItem("Week", CalendarViewMode.Week),
            new NavItem("Month", CalendarViewMode.Month),
            new NavItem("Year", CalendarViewMode.Year),
            new NavItem("Agenda", CalendarViewMode.Agenda),
        ];
        _selected = Items[2];
        _currentPage = CreatePage(_selected.Mode);
        PreviousCommand = new RelayCommand(() => Move(-1));
        NextCommand = new RelayCommand(() => Move(1));
        TodayCommand = new RelayCommand(GoToday);
        NewEventCommand = new RelayCommand(() => Editor.Open(_anchor.Date));
        Mini = new MiniCalendarViewModel(_source, _anchor.Date, GoTo);
        Search = new SearchViewModel(samples, _store.GetAll, () => _anchor.Date, GoTo);
        Settings = new SettingsViewModel();
        Confirm = new ConfirmViewModel();
        Menu = new EventMenuViewModel(this, Editor.Calendars);
        OpenSearchCommand = new RelayCommand(Search.Open);
        OpenSettingsCommand = new RelayCommand(Settings.Open);
    }

    public MiniCalendarViewModel Mini { get; }
    public SearchViewModel Search { get; }
    public SettingsViewModel Settings { get; }
    public ConfirmViewModel Confirm { get; }
    public ICommand OpenSearchCommand { get; }
    public ICommand OpenSettingsCommand { get; }

    public bool HasOverlay => Editor.IsOpen || Search.IsOpen || Settings.IsOpen || Confirm.IsOpen || Menu.IsOpen;

    // Topmost first: a confirmation sits above whatever opened it.
    public void CloseTopOverlay()
    {
        if (Confirm.IsOpen) Confirm.Close();
        else if (Menu.IsOpen) Menu.Close();
        else if (Settings.IsOpen) Settings.Close();
        else if (Search.IsOpen) Search.Close();
        else if (Editor.IsOpen) Editor.Close();
    }

    public void GoToday() => GoTo(DateOnly.FromDateTime(DateTime.Today));

    public void GoTo(DateOnly date)
    {
        _anchor = CalendarAnchor.From(date);
        Refresh();
    }

    public void SelectView(CalendarViewMode mode) => Selected = Items.First(i => i.Mode == mode);

    private EventItem? SelectedEvent => (CurrentPage as CalendarPageViewModel)?.SelectedEvent;

    public bool ClearSelection() => (CurrentPage as CalendarPageViewModel)?.ClearSelection() ?? false;

    public bool OpenSelected()
    {
        if (SelectedEvent is not { } item) return false;
        Edit(item);
        return true;
    }

    public bool RequestDeleteSelected()
    {
        if (SelectedEvent is not { } item) return false;
        RequestDelete(item);
        return true;
    }

    public bool DuplicateSelected()
    {
        if (SelectedEvent is not { } item) return false;
        Duplicate(item);
        return true;
    }

    public EventMenuViewModel Menu { get; }

    // Sample events are edited like any other: the first change saves an editable copy and hides the generated original.
    private (Guid Id, SampleKey Key)? _pendingSample;

    public void Edit(EventItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (((IEventScheduler)this).Resolve(item) is not { } draft) return;
        _pendingSample = item.OwnerId is null ? (draft.Id, SampleKey.Of(item)) : null;
        Editor.Edit(draft);
    }

    public void Duplicate(EventItem item)
    {
        if (((IEventScheduler)this).Resolve(item) is not { } source) return;
        var copy = source with { Id = Guid.NewGuid() };
        _store.Replace(copy);
        Refresh();
        (CurrentPage as CalendarPageViewModel)?.SelectOwner(copy.Id);
    }

    public void RequestDelete(EventItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Confirm.Ask($"Delete “{item.Title}”?", "This event will be removed from your calendar.", "Delete", () =>
        {
            if (item.OwnerId is { } id) _store.Remove(id);
            else _movedSamples.Add(SampleKey.Of(item));
            Refresh();
        });
    }

    public void SetCalendar(EventItem item, CalendarOption calendar) => Change(item, e => e with { Calendar = calendar, ColorIndex = null });

    public void SetColor(EventItem item, int colorIndex) =>
        Change(item, e => e with { ColorIndex = colorIndex == e.Calendar.Palette ? null : colorIndex });

    public CalendarOption? CalendarOf(EventItem item) => ((IEventScheduler)this).Resolve(item)?.Calendar;

    public void ShowDay(DateOnly day)
    {
        _anchor = CalendarAnchor.From(day);
        if (_selected.Mode == CalendarViewMode.Day) Refresh();
        else SelectView(CalendarViewMode.Day);
    }

    public void ShowMonth(DateOnly day)
    {
        _anchor = CalendarAnchor.From(day);
        if (_selected.Mode == CalendarViewMode.Month) Refresh();
        else SelectView(CalendarViewMode.Month);
    }

    public void ShowMenu(EventItem item, double x, double y)
    {
        if (HasOverlay || IsDragging) return;
        Menu.Open(item, x, y);
    }

    private void Change(EventItem item, Func<UserEvent, UserEvent> change)
    {
        if (((IEventScheduler)this).Resolve(item) is not { } e) return;
        ((IEventScheduler)this).Apply(item, change(e));
    }

    public EventEditorViewModel Editor { get; }

    public int SnapMinutes => Settings.SnapMinutes;

    public bool IsDragging => (CurrentPage as CalendarPageViewModel)?.IsDragging ?? false;

    public void CancelDrag() => (CurrentPage as CalendarPageViewModel)?.CancelDrag();

    UserEvent? IEventScheduler.Resolve(EventItem item)
    {
        if (item.OwnerId is { } id) return _store.Find(id);

        // A sample event has no stored form yet; describe it so it can be saved once it is changed.
        var day = item.Date.ToDateTime(TimeOnly.MinValue);
        var match = Editor.Calendars.FirstOrDefault(c => c.Palette == item.Palette);
        return new UserEvent(item.Title,
            day.AddMinutes(item.IsAllDay ? 0 : item.StartMinutes),
            item.IsAllDay ? day : day.AddMinutes(item.EndMinutes),
            item.IsAllDay, match ?? Editor.Calendars[0], "", "", Editor.Reminders[0])
        { ColorIndex = match is null ? item.Palette : null };
    }

    void IEventScheduler.Apply(EventItem item, UserEvent updated)
    {
        // The generated original is hidden rather than deleted; the edited copy takes its place in the store.
        if (item.OwnerId is null) _movedSamples.Add(SampleKey.Of(item));
        _store.Replace(updated);
        Refresh();
        (CurrentPage as CalendarPageViewModel)?.SelectOwner(updated.Id);
    }
    public ICommand DismissStatusCommand { get; } = new RelayCommand(() => { });

    /// <summary>True when a persistent store finished loading; the in-memory design store is always ready.</summary>
    public bool IsReady => _persistentStore?.IsReady ?? true;

    /// <summary>The banner text, or empty when there is nothing to say.</summary>
    public string StatusMessage { get; private set; } = "";

    public bool HasStatus => StatusMessage.Length > 0;

    /// <summary>Calendars known to the persistent store; zero for the design-time store.</summary>
    public int CalendarCount => _persistentStore?.Catalog.Calendars.Count ?? 0;

    /// <summary>Stored records the last load refused to interpret.</summary>
    public int RejectedRecordCount => _persistentStore?.Rejections.Count ?? 0;

    /// <summary>True when the banner reports a failure rather than a warning.</summary>
    public bool StatusIsError { get; private set; }

    /// <summary>
    /// Opens and migrates the database, loads the calendars and the visible window, then says on screen what
    /// happened. A failure is stated as a failure: an unreadable database must never look like an empty calendar.
    /// </summary>
    public async Task InitialiseAsync(string databasePath, CancellationToken cancellationToken = default)
    {
        if (_persistentStore is null)
        {
            SetStatus("", isError: false);
            return;
        }

        PersistentEventStore store = _persistentStore;
        store.SaveFailed += message => _dispatch(() => SetStatus(message, isError: true));

        var startup = await DatabaseStartup.InitialiseAsync(databasePath, cancellationToken).ConfigureAwait(false);
        if (!startup.Succeeded)
        {
            _dispatch(() => SetStatus(
                $"TEMPO could not open its database ({startup.FailureMessage}). Events created now will not be saved.",
                isError: true));
            return;
        }

        if (!await store.InitialiseAsync(cancellationToken).ConfigureAwait(false))
        {
            _dispatch(() => SetStatus(store.Failure ?? "Calendars could not be loaded.", isError: true));
            return;
        }

        await store.EnsureLoadedAsync(_anchor.Date, cancellationToken).ConfigureAwait(false);

        _dispatch(() =>
        {
            Editor.SetCalendars(store.Catalog.Calendars
                .Select(c => new CalendarOption(c.Name, EventPalette.IndexOfHex(c.ColorHex) ?? 0))
                .ToList());
            PublishStatus();
            OnChanged(nameof(IsReady));
            Redraw();
        });
    }

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        StatusIsError = isError;
        OnChanged(nameof(StatusMessage));
        OnChanged(nameof(HasStatus));
        OnChanged(nameof(StatusIsError));
    }

    /// <summary>Re-derives the banner from the store's state, keeping a failure on screen until it is dismissed.</summary>
    private void PublishStatus()
    {
        if (_persistentStore is null) return;
        if (!_persistentStore.IsReady)
        {
            SetStatus(_persistentStore.Failure ?? "The calendar database is not available.", isError: true);
            return;
        }

        if (StatusIsError) return;

        var rejected = _persistentStore.Rejections.Count;
        SetStatus(
            rejected == 0
                ? ""
                : $"{rejected} stored record{(rejected == 1 ? "" : "s")} could not be read and are not shown. " +
                  "They have been left untouched; see the log for details.",
            isError: false);
    }

    public ICommand NewEventCommand { get; }

    public IReadOnlyList<NavItem> Items { get; }
    public ICommand PreviousCommand { get; }
    public ICommand NextCommand { get; }
    public ICommand TodayCommand { get; }

    public NavItem Selected
    {
        get => _selected;
        set
        {
            if (value is null) return;
            if (Set(ref _selected, value))
                Refresh();
        }
    }

    public ViewModelBase CurrentPage
    {
        get => _currentPage;
        private set => Set(ref _currentPage, value);
    }

    /// <summary>The concrete date on screen. Paging changes it, but never loses the chosen month and day.</summary>
    public DateOnly SelectedDate => _anchor.Date;

    public string RangeTitle => CalendarMath.Title(_anchor.Date, _selected.Mode, _isCompact);

    private bool _isCompact;

    /// <summary>True in a narrow window; the toolbar then uses shorter titles and labels.</summary>
    public bool IsCompact
    {
        get => _isCompact;
        set { if (Set(ref _isCompact, value)) OnChanged(nameof(RangeTitle)); }
    }

    private CalendarPageViewModel CreatePage(CalendarViewMode mode) => new(mode, _anchor.Date, DateTime.Now, _source, this);

    // Jump to the new event so it is visible straight away.
    private void OnEventSaved(DateTime start)
    {
        if (_pendingSample is { } p && _store.Find(p.Id) is not null) _movedSamples.Add(p.Key);
        _pendingSample = null;
        _anchor = CalendarAnchor.From(DateOnly.FromDateTime(start));
        Refresh();
        if (Editor.LastSavedId is { } id) (CurrentPage as CalendarPageViewModel)?.SelectOwner(id);
    }

    public void Move(int direction)
    {
        _anchor = CalendarMath.Shift(_anchor, _selected.Mode, direction);
        Refresh();
    }

    /// <summary>Rebuilds the page from the current anchor, then loads that window if it is not cached yet.</summary>
    private void Refresh()
    {
        Redraw();
        LoadVisibleWindow();
    }

    private void Redraw()
    {
        CurrentPage = CreatePage(_selected.Mode);
        Mini?.Sync(_anchor.Date);
        OnChanged(nameof(RangeTitle));
    }

    /// <summary>
    /// Reads the window around the visible date in the background and redraws when it arrives. The generation
    /// counter means a slow load for a month the user has already left cannot replace the page they are on.
    /// </summary>
    private void LoadVisibleWindow()
    {
        if (_persistentStore is null) return;
        var date = _anchor.Date;
        var generation = ++_loadGeneration;
        _pendingLoad = LoadWindowAsync(date, generation);
    }

    /// <summary>Completes when the load started by the last navigation has finished; for tests and shutdown.</summary>
    public Task WhenLoadsCompleteAsync() => _pendingLoad;

    private async Task LoadWindowAsync(DateOnly date, int generation)
    {
        PersistentEventStore store = _persistentStore!;
        var loaded = await store.EnsureLoadedAsync(date).ConfigureAwait(false);
        if (!loaded) return;

        _dispatch(() =>
        {
            if (generation != _loadGeneration) return;
            PublishStatus();
            Redraw();
        });
    }
}
