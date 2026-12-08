using System.Globalization;
using System.Windows.Input;
using Avalonia.Media;
using Tempo.Desktop.Sample;

namespace Tempo.Desktop.ViewModels;

public interface IOverlay : System.ComponentModel.INotifyPropertyChanged
{
    bool IsOpen { get; }
    void Close();
}

public sealed class ConfirmViewModel : ViewModelBase, IOverlay
{
    private Action? _onConfirm;
    private bool _isOpen;

    public ConfirmViewModel()
    {
        AcceptCommand = new RelayCommand(Accept);
        CancelCommand = new RelayCommand(Close);
    }

    public string Title { get; private set; } = "";
    public string Message { get; private set; } = "";
    public string ConfirmText { get; private set; } = "Confirm";
    public ICommand AcceptCommand { get; }
    public ICommand CancelCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        private set => Set(ref _isOpen, value);
    }

    public void Ask(string title, string message, string confirmText, Action onConfirm)
    {
        (Title, Message, ConfirmText, _onConfirm) = (title, message, confirmText, onConfirm);
        OnChanged(nameof(Title));
        OnChanged(nameof(Message));
        OnChanged(nameof(ConfirmText));
        IsOpen = true;
    }

    public void Accept()
    {
        var action = _onConfirm;
        IsOpen = false;
        action?.Invoke();
    }

    public void Close() => IsOpen = false;
}

public sealed record ShortcutRow(string Label, IReadOnlyList<string> Keys);
public sealed record ShortcutGroup(string Title, IReadOnlyList<ShortcutRow> Rows);

public sealed class SettingsViewModel : ViewModelBase, IOverlay
{
    private bool _isOpen;
    private int _snapMinutes = Scheduling.DefaultSnap;

    public SettingsViewModel()
    {
        CloseCommand = new RelayCommand(Close);
        ShortcutGroups = Shortcuts.All
            .GroupBy(s => s.Group)
            .Select(g => new ShortcutGroup(g.Key, g.Select(s => new ShortcutRow(s.Label, s.KeyParts)).ToList()))
            .ToList();
    }

    public IReadOnlyList<ShortcutGroup> ShortcutGroups { get; }
    public ICommand CloseCommand { get; }

    // Instance property, not static: the overlay template binds it through the view model.
    public IReadOnlyList<int> SnapOptions { get; } = Scheduling.SnapOptions;

    /// <summary>Granularity, in minutes, that dragging and resizing events snaps to.</summary>
    public int SnapMinutes
    {
        get => _snapMinutes;
        set { if (value > 0) Set(ref _snapMinutes, value); }
    }

    public bool IsOpen
    {
        get => _isOpen;
        private set => Set(ref _isOpen, value);
    }

    public void Open() => IsOpen = true;
    public void Close() => IsOpen = false;
}

public sealed record TextRun(string Text, bool IsMatch);

public sealed record SearchResult(string Title, DateOnly Date, string TimeText, IBrush Accent,
    IReadOnlyList<TextRun> TitleRuns, IReadOnlyList<TextRun> DetailRuns, string DetailLabel)
{
    public string DateText => Date.ToString("ddd, MMM d, yyyy", CultureInfo.CurrentCulture);
    public bool HasDetail => DetailRuns.Count > 0;
}

public static class SearchText
{
    public static string[] Terms(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    /// <summary>Splits text into runs, flagging the pieces that match any term.</summary>
    public static IReadOnlyList<TextRun> Highlight(string text, IReadOnlyList<string> terms)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(terms);
        var mark = new bool[text.Length];
        foreach (var t in terms)
        {
            for (var i = 0; i <= text.Length - t.Length;)
            {
                var at = text.IndexOf(t, i, StringComparison.CurrentCultureIgnoreCase);
                if (at < 0) break;
                for (var k = at; k < at + t.Length; k++) mark[k] = true;
                i = at + Math.Max(1, t.Length);
            }
        }
        var runs = new List<TextRun>();
        for (var i = 0; i < text.Length;)
        {
            var j = i;
            while (j < text.Length && mark[j] == mark[i]) j++;
            runs.Add(new TextRun(text[i..j], mark[i]));
            i = j;
        }
        return runs;
    }

    /// <summary>Trims long text to a window around the first match.</summary>
    public static string Snippet(string text, IReadOnlyList<string> terms, int max = 90)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(terms);
        text = text.ReplaceLineEndings(" ");
        if (text.Length <= max) return text;
        var at = terms.Select(t => text.IndexOf(t, StringComparison.CurrentCultureIgnoreCase)).Where(i => i >= 0).DefaultIfEmpty(0).Min();
        var start = Math.Max(0, at - 24);
        var end = Math.Min(text.Length, start + max);
        return (start > 0 ? "…" : "") + text[start..end] + (end < text.Length ? "…" : "");
    }
}

public sealed class SearchViewModel : ViewModelBase, IOverlay
{
    private const int Radius = 365;
    private const int MaxResults = 40;

    private readonly ISampleEventSource _source;
    private readonly Func<IReadOnlyList<SampleEvent>>? _stored;
    private readonly Func<DateOnly> _anchor;
    private readonly Action<DateOnly> _go;
    private IReadOnlyList<SampleEvent> _pool = [];
    private IReadOnlyList<SearchResult> _results = [];
    private SearchResult? _selected;
    private string _query = "";
    private bool _isOpen;

    public SearchViewModel(ISampleEventSource source, Func<DateOnly> anchor, Action<DateOnly> go)
        : this(source, null, anchor, go) { }

    public SearchViewModel(ISampleEventSource source, Func<IReadOnlyList<SampleEvent>>? stored, Func<DateOnly> anchor, Action<DateOnly> go)
    {
        (_source, _stored, _anchor, _go) = (source, stored, anchor, go);
        CloseCommand = new RelayCommand(Close);
        ClearCommand = new RelayCommand(() => { Query = ""; ClearRequested?.Invoke(); });
    }

    public event Action? ClearRequested;
    public ICommand CloseCommand { get; }
    public ICommand ClearCommand { get; }
    public bool HasQuery => !string.IsNullOrWhiteSpace(_query);

    public bool IsOpen
    {
        get => _isOpen;
        private set => Set(ref _isOpen, value);
    }

    public string Query
    {
        get => _query;
        set { if (Set(ref _query, value ?? "")) { OnChanged(nameof(HasQuery)); Refilter(); } }
    }

    public IReadOnlyList<SearchResult> Results
    {
        get => _results;
        private set
        {
            Set(ref _results, value);
            OnChanged(nameof(ShowEmpty));
            OnChanged(nameof(EmptyText));
            OnChanged(nameof(EmptyHint));
            OnChanged(nameof(ResultCountText));
        }
    }

    public SearchResult? SelectedResult
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public bool ShowEmpty => Results.Count == 0;
    public string EmptyText => HasQuery ? "No matching events" : "Search your calendar";
    public string EmptyHint => HasQuery
        ? "Try a different word, or check the spelling."
        : "Find events by title, location or notes.";
    public string ResultCountText => Results.Count == 0 ? "" :
        Results.Count >= MaxResults ? $"Top {MaxResults} results" : Results.Count == 1 ? "1 result" : $"{Results.Count} results";

    // Samples within a year either side of the viewed date are searched; user-created events are searched at any date.
    public void Open()
    {
        var a = _anchor();
        _pool = _source.GetEvents(a.AddDays(-Radius), a.AddDays(Radius)).Concat(_stored?.Invoke() ?? []).ToList();
        _query = "";
        OnChanged(nameof(Query));
        OnChanged(nameof(HasQuery));
        Refilter();
        IsOpen = true;
    }

    public void Close() => IsOpen = false;

    public void Move(int delta)
    {
        if (Results.Count == 0) return;
        var i = _selected is null ? -1 : Results.ToList().IndexOf(_selected);
        SelectedResult = Results[Math.Clamp(i + delta, 0, Results.Count - 1)];
    }

    public void ActivateSelected()
    {
        if ((_selected ?? (Results.Count == 0 ? null : Results[0])) is { } r) Activate(r);
    }

    public void Activate(SearchResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        Close();
        _go(result.Date);
    }

    private void Refilter()
    {
        var terms = SearchText.Terms(_query);
        if (terms.Length == 0)
        {
            Results = [];
            SelectedResult = null;
            return;
        }
        bool Has(string s, string t) => s.Contains(t, StringComparison.CurrentCultureIgnoreCase);
        var anchor = _anchor();
        Results = _pool
            .Where(e => terms.All(t => Has(e.Title, t) || Has(e.Location, t) || Has(e.Description, t)))
            .OrderBy(e => terms.All(t => Has(e.Title, t)) ? 0 : 1)
            .ThenBy(e => Math.Abs(e.Date.DayNumber - anchor.DayNumber)).ThenBy(e => e.Start)
            .Take(MaxResults)
            .Select(e => ToResult(e, terms))
            .ToList();
        SelectedResult = Results.Count == 0 ? null : Results[0];
    }

    private static SearchResult ToResult(SampleEvent e, string[] terms)
    {
        bool Has(string s) => terms.Any(t => s.Contains(t, StringComparison.CurrentCultureIgnoreCase));
        var (label, text) = Has(e.Location) ? ("Location", e.Location)
            : Has(e.Description) ? ("Notes", e.Description)
            : !string.IsNullOrWhiteSpace(e.Location) ? ("Location", e.Location)
            : ("Notes", e.Description);
        var detail = string.IsNullOrWhiteSpace(text) ? [] : SearchText.Highlight(SearchText.Snippet(text, terms), terms);
        var fmt = CultureInfo.CurrentCulture;
        var time = e.IsAllDay ? "All day" : $"{e.Start.ToString("h:mm tt", fmt)} – {e.End.ToString("h:mm tt", fmt)}";
        return new SearchResult(e.Title, e.Date, time, EventPalette.Get(e.Palette).Accent,
            SearchText.Highlight(e.Title, terms), detail, label);
    }
}
