using Avalonia.Controls;
using Tempo.Desktop.Views;

namespace Tempo.Desktop.Tests;

/// <summary>
/// Resize grips used to identify themselves with a string in <see cref="Control.Tag"/>, which anything could
/// overwrite and which silently became "bottom" when misspelt. These tests pin the typed attached property.
/// </summary>
public class ResizeHandleTests
{
    [Fact]
    public void Edge_DefaultsToNone()
    {
        Assert.Equal(ResizeEdge.None, ResizeHandle.GetEdge(new Border()));
    }

    [Theory]
    [InlineData(ResizeEdge.Top)]
    [InlineData(ResizeEdge.Bottom)]
    public void Edge_RoundTripsPerControl(ResizeEdge edge)
    {
        var grip = new Border();
        var other = new Border();

        ResizeHandle.SetEdge(grip, edge);

        Assert.Equal(edge, ResizeHandle.GetEdge(grip));
        Assert.Equal(ResizeEdge.None, ResizeHandle.GetEdge(other));
    }

    [Fact]
    public void Grips_AreDeclaredWithTheAttachedProperty_NotTag()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Tempo.Desktop", "Views", "CalendarPageView.axaml"));

        Assert.Contains("views:ResizeHandle.Edge=\"Top\"", xaml, StringComparison.Ordinal);
        Assert.Contains("views:ResizeHandle.Edge=\"Bottom\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Tag=", xaml, StringComparison.Ordinal);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Tempo.slnx"))) return dir.FullName;
        throw new InvalidOperationException("Repository root not found.");
    }
}
