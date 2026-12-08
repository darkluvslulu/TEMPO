using System;
using Microsoft.Win32;

namespace Tempo.Desktop.Views.Glass;

/// <summary>
/// Decides whether the frosted-glass layer is used. All Windows-specific lookups live here.
/// Glass is off (solid fallback surfaces) when Windows "Transparency effects" is switched off,
/// or when the environment variable TEMPO_GLASS is set to "off".
/// </summary>
internal static class GlassSupport
{
    public static bool Enabled => !ForcedOff() && !WindowsTransparencyDisabled();

    private static bool ForcedOff() =>
        string.Equals(Environment.GetEnvironmentVariable("TEMPO_GLASS"), "off", StringComparison.OrdinalIgnoreCase);

    private static bool WindowsTransparencyDisabled()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is int value && value == 0;
        }
        catch (Exception)
        {
            return false; // unreadable setting: keep the default (glass on)
        }
    }
}
