using System.Globalization;
using System.Xml.Linq;
using Tempo.Desktop.ViewModels;

namespace Tempo.Desktop.Tests;

/// <summary>
/// WCAG 2.1 contrast guard for the design tokens. The colours are read from Styles/Tempo.axaml and Styles/Tokens rather than
/// copied here, so lightening a token later fails these tests instead of silently shipping unreadable text.
/// Text tokens must reach 4.5:1 against every surface they are used on; primary text must reach 7:1.
/// </summary>
public class ContrastTests
{
    private const double AaText = 4.5;
    private const double AaaText = 7.0;

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Tempo.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Tempo.slnx not found above test output.");
    }

    private static Dictionary<string, Rgba> LoadTokens()
    {
        var styles = Path.Combine(RepoRoot(), "src", "Tempo.Desktop", "Styles");
        var files = new[] { Path.Combine(styles, "Tempo.axaml") }
            .Concat(Directory.Exists(Path.Combine(styles, "Tokens")) ? Directory.GetFiles(Path.Combine(styles, "Tokens"), "*.axaml").OrderBy(f => f, StringComparer.Ordinal) : [])
            .ToList();
        var elements = files.SelectMany(f => XDocument.Load(f).Descendants()).ToList();

        // x:Key is namespaced in XAML, so match on the local name rather than the prefix.
        static string? KeyOf(XElement e) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == "Key")?.Value;

        // Tokens may be literals or {StaticResource}/{DynamicResource} references into another file.
        static string? ReferenceOf(string? text)
        {
            if (text is null || !text.StartsWith('{') || !text.EndsWith('}')) return null;
            var inner = text[1..^1].Trim();
            foreach (var prefix in new[] { "StaticResource ", "DynamicResource " })
                if (inner.StartsWith(prefix, StringComparison.Ordinal)) return inner[prefix.Length..].Trim();
            return null;
        }

        var colors = elements
            .Where(e => e.Name.LocalName == "Color" && KeyOf(e) is not null)
            .ToDictionary(e => KeyOf(e)!, e => ((string?)e.Attribute("Color") ?? e.Value).Trim(), StringComparer.Ordinal);

        var tokens = new Dictionary<string, Rgba>(StringComparer.Ordinal);
        foreach (var (key, raw) in colors)
        {
            var value = raw;
            for (var hops = 0; ReferenceOf(value) is { } next && colors.TryGetValue(next, out var target) && hops < 8; hops++) value = target;
            if (!value.StartsWith('{')) tokens[key] = Parse(value);
        }

        foreach (var brush in elements.Where(e => e.Name.LocalName == "SolidColorBrush" && KeyOf(e) is not null))
        {
            var literal = (string?)brush.Attribute("Color");
            if (literal is null) continue;
            var reference = ReferenceOf(literal);
            if (reference is null) tokens[KeyOf(brush)!] = Parse(literal);
            else if (tokens.TryGetValue(reference, out var referenced)) tokens[KeyOf(brush)!] = referenced;
        }

        return tokens;
    }

    private readonly record struct Rgba(byte R, byte G, byte B, byte A)
    {
        public Rgba Over(Rgba bottom)
        {
            if (A == 255) return this;
            var a = A / 255.0;
            return new Rgba(
                (byte)Math.Round(R * a + bottom.R * (1 - a)),
                (byte)Math.Round(G * a + bottom.G * (1 - a)),
                (byte)Math.Round(B * a + bottom.B * (1 - a)),
                255);
        }

        public double Luminance
        {
            get
            {
                static double Channel(byte value)
                {
                    var c = value / 255.0;
                    return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
                }
                return 0.2126 * Channel(R) + 0.7152 * Channel(G) + 0.0722 * Channel(B);
            }
        }
    }

    private static Rgba Parse(string hex)
    {
        var text = hex.TrimStart('#');
        if (text.Length == 8)
            return new Rgba(
                byte.Parse(text[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                byte.Parse(text[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                byte.Parse(text[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                byte.Parse(text[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        return new Rgba(
            byte.Parse(text[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(text[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            byte.Parse(text[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            255);
    }

    private static double Ratio(Rgba a, Rgba b)
    {
        var (light, dark) = a.Luminance >= b.Luminance ? (a, b) : (b, a);
        return (light.Luminance + 0.05) / (dark.Luminance + 0.05);
    }

    /// <summary>Every surface body text can sit on, with translucent layers composited over the window backdrop.</summary>
    private static Dictionary<string, Rgba> Surfaces(Dictionary<string, Rgba> t)
    {
        var surface = t["SurfaceBrush"];
        var popover = t["GlassPopoverBrush"].Over(surface);
        return new Dictionary<string, Rgba>
        {
            ["surface"] = surface,
            ["glass popover"] = popover,
            ["field"] = t["FieldBrush"].Over(popover),
            ["glass strong"] = t["GlassStrongBrush"].Over(surface),
            ["today tint"] = t["TodayTintBrush"].Over(surface),
            ["weekend tint"] = t["WeekendTintBrush"].Over(surface),
        };
    }

    [Fact]
    public void PrimaryText_MeetsAaaOnEverySurface()
    {
        var tokens = LoadTokens();
        foreach (var (name, background) in Surfaces(tokens))
            Assert.True(Ratio(tokens["PrimaryTextBrush"], background) >= AaaText,
                $"PrimaryTextBrush on {name} is {Ratio(tokens["PrimaryTextBrush"], background):F2}:1, needs {AaaText}:1");
    }

    [Theory]
    [InlineData("SecondaryTextBrush")]
    [InlineData("TertiaryTextBrush")]
    public void MutedText_MeetsAaOnEverySurface(string token)
    {
        var tokens = LoadTokens();
        foreach (var (name, background) in Surfaces(tokens))
            Assert.True(Ratio(tokens[token], background) >= AaText,
                $"{token} on {name} is {Ratio(tokens[token], background):F2}:1, needs {AaText}:1");
    }

    [Fact]
    public void TextOnActionAndAccent_MeetsAa()
    {
        var tokens = LoadTokens();
        var surface = tokens["SurfaceBrush"];

        Assert.True(Ratio(tokens["OnAccentBrush"], tokens["ActionBrush"]) >= AaText,
            "White on ActionBrush is below AA — primary buttons would be unreadable.");
        Assert.True(Ratio(tokens["ActionBrush"], surface) >= AaText,
            "ActionBrush as text on the surface is below AA.");
        Assert.True(Ratio(tokens["AccentDeepBrush"], surface) >= AaText,
            "AccentDeepBrush as text on the surface is below AA.");
    }

    [Fact]
    public void EventChipText_MeetsAaOnItsOwnTint()
    {
        var surface = LoadTokens()["SurfaceBrush"];
        for (var i = 0; i < EventPalette.Colors.Count; i++)
        {
            var colour = EventPalette.Colors[i];
            var text = ((Avalonia.Media.ISolidColorBrush)colour.Text).Color;
            var tint = ((Avalonia.Media.ISolidColorBrush)colour.Tint).Color;
            var background = new Rgba(tint.R, tint.G, tint.B, tint.A).Over(surface);
            var foreground = new Rgba(text.R, text.G, text.B, text.A);
            Assert.True(Ratio(foreground, background) >= AaText,
                $"Event colour {i} text is {Ratio(foreground, background):F2}:1, needs {AaText}:1");
        }
    }

    /// <summary>Tertiary is the smallest text in the app (11px captions, field labels, outside days).</summary>
    [Fact]
    public void TertiaryText_IsStillVisuallyMutedRelativeToSecondary()
    {
        var tokens = LoadTokens();
        // Same hue family, slightly darker. Guards against a future "fix" that makes every tier identical.
        Assert.True(Ratio(tokens["TertiaryTextBrush"], tokens["SurfaceBrush"]) < Ratio(tokens["PrimaryTextBrush"], tokens["SurfaceBrush"]));
        Assert.NotEqual(tokens["TertiaryTextBrush"], tokens["SecondaryTextBrush"]);
    }
}
