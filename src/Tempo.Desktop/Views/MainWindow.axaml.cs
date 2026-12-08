using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Tempo.Desktop.ViewModels;

namespace Tempo.Desktop.Views;

public partial class MainWindow : Window
{
    private ShortcutDispatcher? _shortcuts;

    public MainWindow()
    {
        InitializeComponent();
        ApplyMotionPreference();
        ApplyGlassPreference();
                Glass.GlassPerfProbe.StartIfRequested(this);
        Activated += (_, _) => { ApplyMotionPreference(); ApplyGlassPreference(); };
        DataContextChanged += (_, _) => ApplyResponsiveState(ClientSize);
        SizeChanged += (_, e) => ApplyResponsiveState(e.NewSize);
        // Tunnel so shortcuts win over a focused button's own Enter handling.
        AddHandler(KeyDownEvent, OnShortcutKeyDown, RoutingStrategies.Tunnel);
    }

    private void ApplyGlassPreference() => Classes.Set("no-glass", !Glass.GlassSupport.Enabled);

    private void ApplyMotionPreference() => Classes.Set("reduce-motion", Motion.Reduced);

    // Thresholds sit between the 1000x600 minimum and the 1280x820 default layout.
    internal const double CompactWidth = 1180;
    internal const double ShortHeight = 700;

    private void ApplyResponsiveState(Avalonia.Size size)
    {
        var compact = size.Width < CompactWidth;
        Classes.Set("compact", compact);
        Classes.Set("short", size.Height < ShortHeight);
        Shell.ColumnDefinitions[0].Width = new GridLength(compact ? 208 : 240);
        if (DataContext is MainViewModel vm) vm.IsCompact = compact;
    }

    private void OnShortcutKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        _shortcuts ??= new ShortcutDispatcher(vm);
        if (_shortcuts.Handle(e.Key, e.KeyModifiers, Probe(FocusManager?.GetFocusedElement())))
            e.Handled = true;
    }

    private static ShortcutContext Probe(object? focused) => new(
        InTextInput: focused is TextBox or ComboBox or CalendarDatePicker,
        // Event chips are buttons too, but Enter on them should open the event.
        OnActivatable: focused is Button b && !b.Classes.Contains("event"));
}
