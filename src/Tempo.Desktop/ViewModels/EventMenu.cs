using System.Windows.Input;
using Avalonia.Media;
using Tempo.Desktop.State;

namespace Tempo.Desktop.ViewModels;

/// <summary>Everything that can be done to an event chip. Implemented by the shell so every view shares one code path.</summary>
public interface IEventActions : IEventScheduler
{
    void Edit(EventItem item);
    void Duplicate(EventItem item);
    void RequestDelete(EventItem item);
    void SetCalendar(EventItem item, CalendarOption calendar);
    void SetColor(EventItem item, int colorIndex);
    void ShowMenu(EventItem item, double x, double y);
    void ShowDay(DateOnly day);
    void ShowMonth(DateOnly day);
    CalendarOption? CalendarOf(EventItem item);
}

/// <summary>One colour in the picker, shared by the editor and the context menu.</summary>
public sealed class ColorSwatch : ViewModelBase
{
    private static readonly string[] Names = ["Lilac", "Sage", "Rose", "Sky", "Apricot", "Slate"];
    private bool _isSelected;

    public ColorSwatch(int index, Action<int> pick)
    {
        Index = index;
        Accent = EventPalette.Get(index).Accent;
        Name = Names[index % Names.Length];
        PickCommand = new RelayCommand(() => pick(Index));
    }

    public int Index { get; }
    public string Name { get; }
    public IBrush Accent { get; }
    public ICommand PickCommand { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    public static List<ColorSwatch> CreateAll(Action<int> pick) =>
        Enumerable.Range(0, EventPalette.Colors.Count).Select(i => new ColorSwatch(i, pick)).ToList();
}

public sealed class CalendarChoice : ViewModelBase
{
    private bool _isCurrent;

    public CalendarChoice(CalendarOption option, Action<CalendarOption> pick)
    {
        Option = option;
        PickCommand = new RelayCommand(() => pick(option));
    }

    public CalendarOption Option { get; }
    public string Name => Option.Name;
    public IBrush Accent => Option.Accent;
    public ICommand PickCommand { get; }

    public bool IsCurrent
    {
        get => _isCurrent;
        set => Set(ref _isCurrent, value);
    }
}

/// <summary>The right-click menu for an event. Opens at a window position and closes before running any action.</summary>
public sealed class EventMenuViewModel : ViewModelBase, IOverlay
{
    private readonly IEventActions _actions;
    private EventItem? _target;
    private bool _isOpen;

    public EventMenuViewModel(IEventActions actions, IReadOnlyList<CalendarOption> calendars)
    {
        _actions = actions;
        Swatches = ColorSwatch.CreateAll(i => Run(t => _actions.SetColor(t, i)));
        Calendars = calendars.Select(c => new CalendarChoice(c, o => Run(t => _actions.SetCalendar(t, o)))).ToList();
        EditCommand = new RelayCommand(() => Run(_actions.Edit));
        DuplicateCommand = new RelayCommand(() => Run(_actions.Duplicate));
        DeleteCommand = new RelayCommand(() => Run(_actions.RequestDelete));
    }

    public IReadOnlyList<ColorSwatch> Swatches { get; }
    public IReadOnlyList<CalendarChoice> Calendars { get; }
    public ICommand EditCommand { get; }
    public ICommand DuplicateCommand { get; }
    public ICommand DeleteCommand { get; }

    public string Title => _target?.Title ?? "";
    public string Subtitle => _target is null ? "" : $"{_target.Date:ddd, MMM d} · {_target.TimeText}";
    public double X { get; private set; }
    public double Y { get; private set; }
    public EventItem? Target => _target;

    public string EditTip { get; } = Shortcuts.Tip("Edit", ShortcutAction.OpenSelected);
    public string DuplicateTip { get; } = Shortcuts.Tip("Duplicate", ShortcutAction.Duplicate);
    public string DeleteTip { get; } = Shortcuts.Tip("Delete", ShortcutAction.Delete);

    public bool IsOpen
    {
        get => _isOpen;
        private set => Set(ref _isOpen, value);
    }

    public void Open(EventItem item, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(item);
        _target = item;
        (X, Y) = (x, y);
        var calendar = _actions.CalendarOf(item);
        foreach (var c in Calendars) c.IsCurrent = calendar is not null && c.Option == calendar;
        foreach (var s in Swatches) s.IsSelected = s.Index == item.Palette;
        OnChanged(nameof(Title));
        OnChanged(nameof(Subtitle));
        OnChanged(nameof(X));
        OnChanged(nameof(Y));
        IsOpen = true;
    }

    public void Close() => IsOpen = false;

    private void Run(Action<EventItem> action)
    {
        var target = _target;
        Close();
        if (target is not null) action(target);
    }
}
