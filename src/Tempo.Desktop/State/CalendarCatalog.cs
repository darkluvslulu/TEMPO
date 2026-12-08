using Tempo.Desktop.ViewModels;
using Tempo.Domain;

namespace Tempo.Desktop.State;

/// <summary>
/// The calendars the UI offers, and the translation between a domain calendar (id, name, stored colour)
/// and the <see cref="CalendarOption"/> the views bind to. Kept in one place so a name never becomes an id
/// by guesswork at a call site.
/// </summary>
public sealed class CalendarCatalog
{
    /// <summary>The calendars a new installation starts with: names and palette entries the editor expects.</summary>
    public static readonly IReadOnlyList<(string Name, int Palette)> Defaults =
    [
        ("Personal", 0), ("Work", 3), ("Family", 2), ("Health", 1),
    ];

    private readonly Dictionary<string, TempoCalendar> _byName;
    private readonly Dictionary<CalendarId, TempoCalendar> _byId;

    public CalendarCatalog(IReadOnlyList<TempoCalendar> calendars)
    {
        ArgumentNullException.ThrowIfNull(calendars);
        Calendars = calendars;
        _byName = calendars
            .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        _byId = calendars.ToDictionary(c => c.Id);
    }

    public static CalendarCatalog Empty { get; } = new([]);

    public IReadOnlyList<TempoCalendar> Calendars { get; }

    /// <summary>The stored calendar behind a UI choice, matched by name, or null when it is not stored.</summary>
    public TempoCalendar? Find(CalendarOption option)
    {
        ArgumentNullException.ThrowIfNull(option);
        return _byName.GetValueOrDefault(option.Name);
    }

    public TempoCalendar? Find(CalendarId id) => _byId.GetValueOrDefault(id);

    /// <summary>The UI choice for a stored calendar; its palette comes from the stored colour when known.</summary>
    public CalendarOption OptionFor(CalendarId id)
    {
        if (_byId.TryGetValue(id, out var calendar))
        {
            return new CalendarOption(calendar.Name, EventPalette.IndexOfHex(calendar.ColorHex) ?? 0);
        }

        // A calendar referenced by an event but missing from the list is still shown, not hidden.
        return new CalendarOption("Unknown calendar", 0);
    }

    /// <summary>
    /// The calendars to create on an empty database. Their zone is the machine's, resolved to a TZDB id, so
    /// a timed event created in the UI is stored in the zone its wall clock was read in.
    /// </summary>
    public static IReadOnlyList<TempoCalendar> Seed(string timeZoneId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(timeZoneId);
        return Defaults
            .Select(d => TempoCalendar.Create(d.Name, EventPalette.HexFor(d.Palette) ?? "#A58BD6", timeZoneId))
            .ToList();
    }
}
