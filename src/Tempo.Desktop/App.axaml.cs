using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Serilog;
using Tempo.Desktop.State;
using Tempo.Desktop.ViewModels;
using Tempo.Desktop.Views;

namespace Tempo.Desktop;

public sealed class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow { DataContext = new MainViewModel() };

            // The window is created before the database is touched, so a slow disk, a held lock or a failing
            // migration cannot delay or block the first frame. Startup work runs on the thread pool and never
            // blocks the UI thread waiting on an async call.
            _ = Task.Run(InitialiseDatabaseAsync, CancellationToken.None);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task InitialiseDatabaseAsync()
    {
        DatabaseStartupResult result;
        try
        {
            result = await DatabaseStartup.InitialiseAsync(DatabaseStartup.DefaultDatabasePath).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // InitialiseAsync reports failures rather than throwing; this guard exists so a bug there cannot
            // become an unobserved task exception that silently disappears.
            result = DatabaseStartupResult.Failed($"{ex.GetType().Name}: {ex.Message}");
        }

        if (!result.Succeeded)
        {
            Log.Error("Database initialisation failed: {Reason}. TEMPO will run without persistence; events created now are not saved.", result.FailureMessage);
            return;
        }

        Log.Information(
            "Database ready at {Path}; migrations applied this run: {Applied}; records scanned: {Total}, unreadable: {Rejected}",
            DatabaseStartup.DefaultDatabasePath,
            result.MigrationsApplied.Count == 0 ? "none" : string.Join(", ", result.MigrationsApplied),
            result.Scan?.TotalRows ?? 0,
            result.Scan?.Rejected.Count ?? 0);

        foreach (var line in DatabaseStartup.DescribeRejections(result))
        {
            Log.Warning("{Rejection}. The row was left untouched; it is excluded from queries until it is repaired.", line);
        }

        if (!result.IsComplete)
        {
            Log.Warning(
                "The database contains {Count} record(s) TEMPO cannot interpret. Valid records remain available; " +
                "the calendar is showing incomplete data until those rows are repaired.",
                result.Scan?.Rejected.Count ?? 0);
        }
    }
}
