using Avalonia.Input;
using Tempo.Desktop.ViewModels;

namespace Tempo.Desktop.Tests;

public class ShortcutTests
{
    private static readonly ShortcutContext Idle = new(false, false);
    private static readonly ShortcutContext Typing = new(true, false);
    private static readonly ShortcutContext OnButton = new(false, true);

    private static (MainViewModel Vm, ShortcutDispatcher Keys) Create() { var vm = new MainViewModel(); return (vm, new ShortcutDispatcher(vm)); }

    private static bool Ctrl(ShortcutDispatcher d, Key key, ShortcutContext? ctx = null) =>
        d.Handle(key, KeyModifiers.Control, ctx ?? Idle);

    private static bool Press(ShortcutDispatcher d, Key key, ShortcutContext? ctx = null) =>
        d.Handle(key, KeyModifiers.None, ctx ?? Idle);

    // Saves a user event on the current anchor, switches to Week and selects it.
    private static EventItem SaveAndSelect(MainViewModel vm, ShortcutDispatcher keys, string title)
    {
        vm.Editor.Open(DateOnly.FromDateTime(DateTime.Today));
        vm.Editor.Title = title;
        vm.Editor.SaveCommand.Execute(null);
        Ctrl(keys, Key.D2);
        var item = ((CalendarPageViewModel)vm.CurrentPage).WeekDays
            .SelectMany(d => d.Timed.Concat(d.AllDay)).First(e => e.Title == title);
        item.SelectCommand.Execute(null);
        return item;
    }

    [Fact]
    public void Gestures_are_unique_and_have_display_text()
    {
        Assert.Equal(Shortcuts.All.Count, Shortcuts.All.Select(s => (s.Key, s.Modifiers)).Distinct().Count());
        Assert.Equal("Ctrl+N", Shortcuts.For(ShortcutAction.NewEvent).Display);
        Assert.Equal("Ctrl+3", Shortcuts.For(ShortcutAction.MonthView).Display);
        Assert.Equal("New event (Ctrl+N)", Tips.NewEvent);
        Assert.Contains("Ctrl+1", new NavItem("Day", CalendarViewMode.Day).Tooltip, StringComparison.Ordinal);
    }

    [Fact]
    public void Ctrl_number_switches_views_including_numpad()
    {
        var (vm, keys) = Create();
        Assert.True(Ctrl(keys, Key.D1));
        Assert.Equal(CalendarViewMode.Day, vm.Selected.Mode);
        Assert.True(Ctrl(keys, Key.D2));
        Assert.Equal(CalendarViewMode.Week, vm.Selected.Mode);
        Assert.True(Ctrl(keys, Key.NumPad4));
        Assert.Equal(CalendarViewMode.Year, vm.Selected.Mode);
        Assert.True(Ctrl(keys, Key.D3));
        Assert.Equal(CalendarViewMode.Month, vm.Selected.Mode);
    }

    [Fact]
    public void Arrows_navigate_and_ctrl_T_returns_to_today()
    {
        var (vm, keys) = Create();
        var start = vm.RangeTitle;
        Assert.True(Press(keys, Key.Right));
        Assert.NotEqual(start, vm.RangeTitle);
        Assert.True(Press(keys, Key.Left));
        Assert.Equal(start, vm.RangeTitle);
        Press(keys, Key.Right);
        Press(keys, Key.Right);
        Assert.True(Ctrl(keys, Key.T));
        Assert.Equal(start, vm.RangeTitle);
    }

    [Fact]
    public void Bare_keys_are_ignored_while_typing_but_ctrl_shortcuts_still_work()
    {
        var (vm, keys) = Create();
        var start = vm.RangeTitle;
        Assert.False(Press(keys, Key.Right, Typing));
        Assert.False(Press(keys, Key.Delete, Typing));
        Assert.Equal(start, vm.RangeTitle);
        Assert.True(Ctrl(keys, Key.D2, Typing));
        Assert.Equal(CalendarViewMode.Week, vm.Selected.Mode);
    }

    [Fact]
    public void Ctrl_N_and_ctrl_F_open_popups_and_escape_closes_them()
    {
        var (vm, keys) = Create();
        Assert.True(Ctrl(keys, Key.N));
        Assert.True(vm.Editor.IsOpen);
        Assert.True(Press(keys, Key.Escape, Typing));
        Assert.False(vm.Editor.IsOpen);

        Assert.True(Ctrl(keys, Key.F));
        Assert.True(vm.Search.IsOpen);
        Assert.True(Press(keys, Key.Escape));
        Assert.False(vm.Search.IsOpen);

        Assert.True(Ctrl(keys, Key.OemComma));
        Assert.True(vm.Settings.IsOpen);
        Assert.True(Press(keys, Key.Escape));
        Assert.False(vm.Settings.IsOpen);
    }

    [Fact]
    public void Open_popup_blocks_other_shortcuts()
    {
        var (vm, keys) = Create();
        Ctrl(keys, Key.N);
        var title = vm.RangeTitle;
        Assert.False(Ctrl(keys, Key.F));
        Assert.False(Ctrl(keys, Key.D1));
        Assert.False(Press(keys, Key.Right));
        Assert.False(vm.Search.IsOpen);
        Assert.Equal(CalendarViewMode.Month, vm.Selected.Mode);
        Assert.Equal(title, vm.RangeTitle);
    }

    [Fact]
    public void Escape_clears_selection_only_when_there_is_one()
    {
        var (vm, keys) = Create();
        Assert.False(Press(keys, Key.Escape));
        var item = SaveAndSelect(vm, keys, "Esc test");
        Assert.True(item.IsSelected);
        Assert.True(Press(keys, Key.Escape));
        Assert.False(item.IsSelected);
    }

    [Fact]
    public void Delete_asks_for_confirmation_then_removes_the_event()
    {
        var (vm, keys) = Create();
        SaveAndSelect(vm, keys, "Delete me");

        Assert.False(Press(keys, Key.Delete, OnButton));
        Assert.True(Press(keys, Key.Delete));
        Assert.True(vm.Confirm.IsOpen);

        // Esc backs out and keeps the event.
        Assert.True(Press(keys, Key.Escape));
        Assert.False(vm.Confirm.IsOpen);
        Assert.Contains(AllItems(vm), e => e.Title == "Delete me");

        // Selection survives the cancelled confirmation.
        Assert.True(Press(keys, Key.Delete));
        Assert.True(Press(keys, Key.Enter));
        Assert.False(vm.Confirm.IsOpen);
        Assert.DoesNotContain(AllItems(vm), e => e.Title == "Delete me");
    }

    [Fact]
    public void Sample_events_can_be_opened_like_any_other()
    {
        var (vm, keys) = Create();
        Ctrl(keys, Key.D2);
        var sample = ((CalendarPageViewModel)vm.CurrentPage).WeekDays
            .SelectMany(d => d.Timed.Concat(d.AllDay)).First(e => e.OwnerId is null);
        sample.SelectCommand.Execute(null);
        Assert.True(Press(keys, Key.Enter));
        Assert.True(vm.Editor.IsOpen);
        Assert.Equal(sample.Title, vm.Editor.Title);
    }

    [Fact]
    public void Enter_opens_the_selected_event_for_editing_and_saving_updates_it()
    {
        var (vm, keys) = Create();
        SaveAndSelect(vm, keys, "Open me");

        Assert.True(Press(keys, Key.Enter));
        Assert.True(vm.Editor.IsOpen);
        Assert.Equal("Open me", vm.Editor.Title);

        vm.Editor.Title = "Renamed";
        vm.Editor.SaveCommand.Execute(null);
        Ctrl(keys, Key.D2);
        var items = AllItems(vm).ToList();
        Assert.Contains(items, e => e.Title == "Renamed");
        Assert.DoesNotContain(items, e => e.Title == "Open me");
    }

    [Fact]
    public void Search_finds_events_and_jumps_to_their_date()
    {
        var (vm, keys) = Create();
        vm.Editor.Open(new DateOnly(2027, 2, 10));
        vm.Editor.Title = "Zebra summit";
        vm.Editor.SaveCommand.Execute(null);
        vm.GoToday();

        Ctrl(keys, Key.F);
        vm.Search.Query = "zebra";
        var hit = Assert.Single(vm.Search.Results);
        Assert.Equal(new DateOnly(2027, 2, 10), hit.Date);

        vm.Search.ActivateSelected();
        Assert.False(vm.Search.IsOpen);
        Assert.Contains("February 2027", vm.RangeTitle, StringComparison.Ordinal);

        vm.Search.Open();
        vm.Search.Query = "no-such-event-xyz";
        Assert.True(vm.Search.ShowEmpty);
    }

    [Fact]
    public void Settings_lists_every_shortcut()
    {
        var rows = new SettingsViewModel().ShortcutGroups.SelectMany(g => g.Rows).ToList();
        Assert.Equal(Shortcuts.All.Count, rows.Count);
        Assert.Contains(rows, r => r.Label == "Search events" && r.Keys.SequenceEqual(["Ctrl", "F"]));
    }

    private static IEnumerable<EventItem> AllItems(MainViewModel vm) =>
        ((CalendarPageViewModel)vm.CurrentPage).WeekDays.SelectMany(d => d.Timed.Concat(d.AllDay));
}
