using Avalonia.Threading;
using Avalonia.VisualTree;
using KillerPDF.Web.Windowing;

namespace KillerPDF.Web;

/// <summary>Application entry point. main.js calls it after the runtime has started and the saved settings have been restored.</summary>
internal static class Start
{
    private static async Task Main(string[] args)
    {
        await Browser.Ready();
        Outbox.Known(args.Where(File.Exists));
        Program.Main(args);   // runs the desktop app's startup code: pack URIs, clipping defaults, trace output
        // Documents exist only while their tab is open. Remove recent-file entries whose file no longer exists.
        foreach (string gone in App.GetRecentFiles().Where(path => !File.Exists(path))) App.RemoveRecentFile(gone);
        Outbox.Start();
        await WebStart.RunAsync(AppBuilder.Configure<App>().With(Program.Fonts).LogToTrace(Avalonia.Logging.LogEventLevel.Warning).AfterSetup(_ => { WatchUnsaved(); CloseListsOutside(); }), args);
        // Choosing "Save" in the close prompt writes files shortly before the last window closes.
        Browser.Unsaved(true);
        await Outbox.Emptied(TimeSpan.FromMinutes(2));
        Browser.Unsaved(Outbox.Pending);
        Browser.Ended();
    }

    /// <summary>Closes an open drop-down list when the user clicks outside it, as on Windows.</summary>
    private static void CloseListsOutside()
    {
        Avalonia.Controls.ComboBox? open = null;
        Avalonia.Controls.ComboBox.IsDropDownOpenProperty.Changed.AddClassHandler<Avalonia.Controls.ComboBox>((box, _) => open = box.IsDropDownOpen ? box : open == box ? null : open);
        InputElement.PointerPressedEvent.AddClassHandler<Avalonia.Controls.Window>((_, e) =>
        {
            if (open is { } box && !(e.Source is Visual at && (at == box || box.IsVisualAncestorOf(at)))) box.IsDropDownOpen = false;
        }, RoutingStrategies.Tunnel);
    }

    /// <summary>Reports unsaved changes and undelivered files to the page, so that the browser can prompt before the tab closes.</summary>
    private static void WatchUnsaved()
    {
        bool told = false;
        DispatcherTimer.Run(() =>
        {
            bool unsaved = Outbox.Pending || Application.Current?.Windows.OfType<Shell.MainWindow>().Any(window => window.HasUnsavedWork) == true;
            if (unsaved != told) Browser.Unsaved(told = unsaved);
            return true;
        }, TimeSpan.FromSeconds(1), DispatcherPriority.Background);
    }
}
