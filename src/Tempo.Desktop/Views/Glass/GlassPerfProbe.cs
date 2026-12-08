using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Tempo.Desktop.Views.Glass;

/// <summary>
/// Opt-in frame-cadence probe. Does nothing unless TEMPO_GLASS_PERF is set to an output file path.
/// It idles, then resizes the window back and forth for a few seconds, records the gap between UI frames and the
/// process CPU time, writes a summary, and exits. It measures UI-thread frame cadence and CPU, not GPU time.
/// </summary>
internal static class GlassPerfProbe
{
    public static void StartIfRequested(Window window)
    {
        var path = Environment.GetEnvironmentVariable("TEMPO_GLASS_PERF");
        if (string.IsNullOrWhiteSpace(path)) return;
        window.Opened += (_, _) => DispatcherTimer.RunOnce(() => Run(window, path), TimeSpan.FromSeconds(3));
    }

    private static void Run(Window window, string path)
    {
        var process = Process.GetCurrentProcess();
        var cpuStart = process.TotalProcessorTime;
        var wall = Stopwatch.StartNew();
        var gaps = new System.Collections.Generic.List<double>();
        var last = TimeSpan.Zero;
        var baseWidth = window.Width;
        const double seconds = 6;

        void Frame(TimeSpan t)
        {
            if (last != TimeSpan.Zero) gaps.Add((t - last).TotalMilliseconds);
            last = t;
            var phase = wall.Elapsed.TotalSeconds / seconds * Math.PI * 4; // two full back-and-forth sweeps
            window.Width = baseWidth + 160 * Math.Sin(phase);
            if (wall.Elapsed.TotalSeconds < seconds) { window.RequestAnimationFrame(Frame); return; }

            process.Refresh();
            var cpu = (process.TotalProcessorTime - cpuStart).TotalMilliseconds;
            var sorted = gaps.OrderBy(g => g).ToArray();
            double P(double q) => sorted.Length == 0 ? 0 : sorted[(int)Math.Min(sorted.Length - 1, q * sorted.Length)];
            File.WriteAllText(path,
                $"glass_enabled={GlassSupport.Enabled}\nframes={gaps.Count}\nfps={gaps.Count / wall.Elapsed.TotalSeconds:F1}\n" +
                $"gap_ms_mean={(gaps.Count == 0 ? 0 : gaps.Average()):F2}\ngap_ms_p95={P(0.95):F2}\ngap_ms_p99={P(0.99):F2}\ngap_ms_max={(sorted.Length == 0 ? 0 : sorted[^1]):F2}\n" +
                $"cpu_percent_of_one_core={cpu / wall.Elapsed.TotalMilliseconds * 100:F1}\nwindow={window.Width:F0}x{window.Height:F0}\n");
            Environment.Exit(0);
        }

        window.RequestAnimationFrame(Frame);
    }
}
