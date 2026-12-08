using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Tempo.Desktop.ViewModels;

public sealed record EventColor(IBrush Accent, IBrush Tint, IBrush AllDayFill, IBrush Text);

// Muted hues chosen to sit beside the lavender palette without competing with the purple action colour.
public static class EventPalette
{
    private static EventColor Make(string accent, string text)
    {
        var c = Color.Parse(accent);
        return new EventColor(
            new ImmutableSolidColorBrush(c),
            new ImmutableSolidColorBrush(Color.FromArgb(0x33, c.R, c.G, c.B)),
            new ImmutableSolidColorBrush(Color.FromArgb(0x66, c.R, c.G, c.B)),
            new ImmutableSolidColorBrush(Color.Parse(text)));
    }

    /// <summary>The stored form of each palette colour. Persistence keeps hex, the UI keeps an index.</summary>
    public static readonly IReadOnlyList<string> Hexes =
    [
        "#A58BD6", // lilac
        "#7FAF9E", // sage
        "#D98FA3", // rose
        "#7FA6D6", // sky
        "#E3A978", // apricot
        "#8F98BD", // slate
    ];

    private static readonly string[] Texts =
    [
        "#4B3A82", "#2F5C4D", "#7A3347", "#2F4F7E", "#7A4A1F", "#3E4670",
    ];

    public static readonly IReadOnlyList<EventColor> Colors =
        Hexes.Select((hex, i) => Make(hex, Texts[i])).ToList();

    public static EventColor Get(int index) => Colors[index % Colors.Count];

    /// <summary>The palette entry for a stored colour, or null when the colour is not one of ours.</summary>
    public static int? IndexOfHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        for (var i = 0; i < Hexes.Count; i++)
        {
            if (string.Equals(Hexes[i], hex.Trim(), StringComparison.OrdinalIgnoreCase)) return i;
        }

        return null;
    }

    /// <summary>The stored colour for a palette index, or null when the event follows its calendar.</summary>
    public static string? HexFor(int? index) => index is { } i ? Hexes[i % Hexes.Count] : null;
}
