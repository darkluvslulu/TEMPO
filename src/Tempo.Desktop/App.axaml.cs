using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Serilog;
using Tempo.Desktop.State;
using Tempo.Desktop.ViewModels;
using Tempo.Desktop.Views;
using Tempo.Persistence.Sqlite;

namespace Tempo.Desktop;

public sealed class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var databasePath = DatabaseStartup.DefaultDatabasePath;
            var store = new PersistentEventStore(new SqliteCalendarStore(new SqliteConnectionFactory(databasePath)));

            // Sample events are for design work and tests; a real calendar must never show fabricated events.
            var viewModel = new MainViewModel(store, includeSamples: false, dispatch: action => Dispatcher.UIThread.Post(action));
            desktop.MainWindow = new MainWindow { DataContext = viewModel };

            // The window is created before the database is touched, so a slow disk, a held lock or a failing
            // migration cannot delay or block the first frame. Startup work runs on the thread pool and never
            // blocks the UI thread waiting on an async call.
            _ = Task.Run(() => InitialiseAsync(viewModel, databasePath), CancellationToken.None);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static async Task InitialiseAsync(MainViewModel viewModel, string databasePath)
    {
        try
        {
            await viewModel.InitialiseAsync(databasePath).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // InitialiseAsync reports failures rather than throwing; this guard exists so a bug there cannot
            // become an unobserved task exception that silently disappears.
            Log.Error(ex, "Database initialisation failed unexpectedly");
            return;
        }

        if (!viewModel.IsReady)
        {
            Log.Error("TEMPO is running without a usable database at {Path}. Events created now are not saved.", databasePath);
            return;
        }

        Log.Information(
            "Database ready at {Path}; calendars: {Calendars}; records TEMPO cannot read: {Rejected}",
            databasePath,
            viewModel.CalendarCount,
            viewModel.RejectedRecordCount);
    }
}
