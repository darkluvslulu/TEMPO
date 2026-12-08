using System.Globalization;
using Avalonia.Input;

namespace Tempo.Desktop.ViewModels;

public enum ShortcutAction
{
    NewEvent, Search, Today, OpenSettings,
    DayView, WeekView, MonthView, YearView, AgendaView,
    Previous, Next,
    Escape, Delete, OpenSelected, Duplicate,
}

public sealed record ShortcutDefinition(ShortcutAction Action, Key Key, KeyModifiers Modifiers, string Label, string Group)
{
    public bool IsBare => Modifiers == KeyModifiers.None;

    public IReadOnlyList<string> KeyParts
    {
        get
        {
            var parts = new List<string>();
            if (Modifiers.HasFlag(KeyModifiers.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(KeyModifiers.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(KeyModifiers.Alt)) parts.Add("Alt");
            parts.Add(Key switch
            {
                Key.Left => "←",
                Key.Right => "→",
                Key.Escape => "Esc",
                Key.Delete => "Del",
                Key.Enter => "Enter",
                Key.OemComma => ",",
                >= Key.D0 and <= Key.D9 => ((int)Key - (int)Key.D0).ToString(CultureInfo.InvariantCulture),
                _ => Key.ToString(),
            });
            return parts;
        }
    }

    public string Display => string.Join("+", KeyParts);
}

/// <summary>The single source of truth for TEMPO's keyboard shortcuts, their labels and their tooltips.</summary>
public static class Shortcuts
{
    private const KeyModifiers Ctrl = KeyModifiers.Control;
    private const KeyModifiers None = KeyModifiers.None;

    public static IReadOnlyList<ShortcutDefinition> All { get; } =
    [
        new(ShortcutAction.NewEvent, Key.N, Ctrl, "New event", "General"),
        new(ShortcutAction.Search, Key.F, Ctrl, "Search events", "General"),
        new(ShortcutAction.Today, Key.T, Ctrl, "Jump to today", "General"),
        new(ShortcutAction.OpenSettings, Key.OemComma, Ctrl, "Open settings", "General"),
        new(ShortcutAction.Escape, Key.Escape, None, "Close popup, cancel drag or clear selection", "General"),

        new(ShortcutAction.DayView, Key.D1, Ctrl, "Day view", "Views"),
        new(ShortcutAction.WeekView, Key.D2, Ctrl, "Week view", "Views"),
        new(ShortcutAction.MonthView, Key.D3, Ctrl, "Month view", "Views"),
        new(ShortcutAction.YearView, Key.D4, Ctrl, "Year view", "Views"),
        new(ShortcutAction.AgendaView, Key.D5, Ctrl, "Agenda view", "Views"),

        new(ShortcutAction.Previous, Key.Left, None, "Previous period", "Navigation"),
        new(ShortcutAction.Next, Key.Right, None, "Next period", "Navigation"),

        new(ShortcutAction.OpenSelected, Key.Enter, None, "Edit selected event", "Events"),
        new(ShortcutAction.Duplicate, Key.D, Ctrl, "Duplicate selected event", "Events"),
        new(ShortcutAction.Delete, Key.Delete, None, "Delete selected event", "Events"),
    ];

    public static ShortcutDefinition For(ShortcutAction action) => All.First(s => s.Action == action);

    public static ShortcutDefinition? Find(Key key, KeyModifiers modifiers)
    {
        key = key switch { >= Key.NumPad0 and <= Key.NumPad9 => Key.D0 + (key - Key.NumPad0), _ => key };
        return All.FirstOrDefault(s => s.Key == key && s.Modifiers == modifiers);
    }

    public static string Tip(string label, ShortcutAction action) => $"{label} ({For(action).Display})";

    public static ShortcutAction ViewAction(CalendarViewMode mode) => mode switch
    {
        CalendarViewMode.Day => ShortcutAction.DayView,
        CalendarViewMode.Week => ShortcutAction.WeekView,
        CalendarViewMode.Month => ShortcutAction.MonthView,
        CalendarViewMode.Agenda => ShortcutAction.AgendaView,
        _ => ShortcutAction.YearView,
    };
}

/// <summary>Tooltip strings for XAML, derived from <see cref="Shortcuts"/> so they never drift.</summary>
public static class Tips
{
    public static string NewEvent { get; } = Shortcuts.Tip("New event", ShortcutAction.NewEvent);
    public static string Search { get; } = Shortcuts.Tip("Search events", ShortcutAction.Search);
    public static string Today { get; } = Shortcuts.Tip("Jump to today", ShortcutAction.Today);
    public static string Settings { get; } = Shortcuts.Tip("Settings", ShortcutAction.OpenSettings);
    public static string Previous { get; } = Shortcuts.Tip("Previous", ShortcutAction.Previous);
    public static string Next { get; } = Shortcuts.Tip("Next", ShortcutAction.Next);
}

/// <summary>What has keyboard focus, as far as shortcut routing cares.</summary>
public readonly record struct ShortcutContext(bool InTextInput, bool OnActivatable);

/// <summary>Routes key presses to actions. All context rules live here, not in views.</summary>
public sealed class ShortcutDispatcher(MainViewModel vm)
{
    public bool Handle(Key key, KeyModifiers modifiers, ShortcutContext context)
    {
        if (Shortcuts.Find(key, modifiers) is not { } shortcut) return false;

        // A drag in flight owns the keyboard: Esc cancels it, nothing else may change the calendar underneath it.
        if (vm.IsDragging)
        {
            if (shortcut.Action == ShortcutAction.Escape) vm.CancelDrag();
            return true;
        }
        // While a popup is open it owns the keyboard: only Esc (and Enter on a confirmation) are global.
        if (vm.HasOverlay)
        {
            switch (shortcut.Action)
            {
                case ShortcutAction.Escape:
                    vm.CloseTopOverlay();
                    return true;
                case ShortcutAction.OpenSelected when vm.Confirm.IsOpen:
                    vm.Confirm.Accept();
                    return true;
                default:
                    return false;
            }
        }

        // Bare keys must never steal typing or arrow movement from an input.
        if (shortcut.IsBare && context.InTextInput) return false;
        // Enter/Delete on a focused button belong to the button.
        if (shortcut.Action is ShortcutAction.OpenSelected or ShortcutAction.Delete && context.OnActivatable) return false;

        switch (shortcut.Action)
        {
            case ShortcutAction.NewEvent: vm.NewEventCommand.Execute(null); return true;
            case ShortcutAction.Search: vm.Search.Open(); return true;
            case ShortcutAction.Today: vm.GoToday(); return true;
            case ShortcutAction.OpenSettings: vm.Settings.Open(); return true;
            case ShortcutAction.DayView: vm.SelectView(CalendarViewMode.Day); return true;
            case ShortcutAction.WeekView: vm.SelectView(CalendarViewMode.Week); return true;
            case ShortcutAction.MonthView: vm.SelectView(CalendarViewMode.Month); return true;
            case ShortcutAction.YearView: vm.SelectView(CalendarViewMode.Year); return true;
            case ShortcutAction.AgendaView: vm.SelectView(CalendarViewMode.Agenda); return true;
            case ShortcutAction.Previous: vm.Move(-1); return true;
            case ShortcutAction.Next: vm.Move(1); return true;
            case ShortcutAction.Escape: return vm.ClearSelection();
            case ShortcutAction.Delete: return vm.RequestDeleteSelected();
            case ShortcutAction.OpenSelected: return vm.OpenSelected();
            case ShortcutAction.Duplicate: return vm.DuplicateSelected();
            default: return false;
        }
    }
}
