// Browser replacements for the Linux desktop services that the app uses. Most of them report that the service is unavailable.
using System.ComponentModel;
using Avalonia.Controls.ApplicationLifetimes;

namespace KillerPDF.Services
{
    /// <summary>Each tab runs an independent instance.</summary>
    internal sealed class SingleInstance : IDisposable
    {
        internal static SingleInstance? Claim(IReadOnlyList<string> messages, out bool failed) { failed = false; return new(); }
        internal void Listen(Action<string> deliver) { }
        public void Dispose() { }
    }

    /// <summary>File and folder icons. The app draws its own when no icon theme is available.</summary>
    internal static class IconTheme
    {
        internal static double Scale { get; set; } = 1;
        internal static void Watch() { }
        internal static IImage? Icon(IReadOnlyList<string> names, int size) => null;
    }
    internal sealed class MimeIcons
    {
        internal static MimeIcons? FromSystem() => null;
        internal IReadOnlyList<string> Names(string fileName) => ["text-x-generic"];
    }

    internal static class CodeSignature
    {
        internal static (bool valid, string subject, string thumb) GetSignerInfo() => (false, "(not signed)", "(none)");
        internal static string ExeSha256() => KillerPDF.Web.Browser.Hash() is { Length: > 0 } hash ? hash : "(unavailable)";
    }
}

namespace KillerFamily.Accessibility
{
    /// <summary>The system's high-contrast setting, as reported by the browser.</summary>
    public static class DesktopContrast
    {
        public static bool High { get; private set; }
        public static event Action? Changed;
        public static void Watch() { }
        internal static void Set(bool high) { if (High == high) return; High = high; Changed?.Invoke(); }
    }
}

namespace KillerFamily.Deployment
{
    /// <summary>A web page cannot start with the computer.</summary>
    internal static class StartupRegistration
    {
        internal const string MinimizedArgument = "--minimized";
        internal static string? IconName { get; set; }
        internal static bool IsEnabled(string appName) => false;
        internal static bool Set(string appName, bool enabled, string arguments = MinimizedArgument) => false;
    }
}

namespace KillerFamily.Shell
{
    /// <summary>A browser tab has no system tray.</summary>
    internal sealed class CloseToTray
    {
        internal const string SettingName = "CloseToTray";
        internal static bool Available => false;
        private readonly Avalonia.Controls.Window _window;
        private CloseToTray(Avalonia.Controls.Window window) => _window = window;
        internal static CloseToTray Attach(Avalonia.Controls.Window window, string appName, Func<string, string> loc, Func<bool> isEnabled) => new(window);
        internal bool InTray => false;
        internal bool HideInstead(CancelEventArgs e) => false;
        internal void ShowWindow() { if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal; _window.Activate(); }
        internal void Exit() => _window.Close();
    }
}

namespace KillerPDF
{
    /// <summary>Stub for the desktop app's scripted self-test, which is not used in the browser.</summary>
    static class Check { internal static bool Headless => false; internal static bool Running => false; }

    /// <summary>Monitor color profiles are handled by the browser, which converts each canvas.</summary>
    internal static class DisplayProfiles
    {
        internal static IReadOnlyDictionary<string, string> Files { get; } = new Dictionary<string, string>();
        internal static event Action? Changed { add { } remove { } }
        internal static void Watch() { }
    }

    internal static class NautilusScripts { internal static CheckBox Box(CheckBox box) { box.IsVisible = false; return box; } }

    internal static class DefaultPdfApp { internal static void OfferOnce(Window owner) { } }

    internal static class LibreOffice
    {
        /// <summary>Converts .doc and .xls files, for which the desktop app uses Word, Excel or LibreOffice. See
        /// Platform/OldOffice.cs.</summary>
        internal static byte[] ToPdf(string path, TimeSpan timeout)
        {
            bool spreadsheet = Path.GetExtension(path).StartsWith(".xl", StringComparison.OrdinalIgnoreCase);
            byte[] package = KillerPDF.Web.OldOffice.Modern(File.ReadAllBytes(path), spreadsheet);
            if (spreadsheet) return Services.XlsxConverter.Convert(package);
            if (KillerPDF.Web.OldOffice.TextOnly) KillerPDF.Web.Browser.Say($"The layout of {Path.GetFileName(path)} could not be read, so only its text was converted.");
            return Services.DocxConverter.Convert(package);
        }
    }

    public partial class App
    {
        internal bool SessionEndingConfirmed { get; private set; }
        /// <summary>Not used. The browser prompts before closing a tab with unsaved changes (killer.js).</summary>
        private void WatchForSessionEnd(IClassicDesktopStyleApplicationLifetime desktop) { }
    }
}

namespace KillerPDF.Controls
{
    public partial class PdfViewer
    {
        /// <summary>Delivers the file as a download, because there is no file manager to open.</summary>
        private void OpenContainingFolder(string? path) { if (path is not null && File.Exists(path)) KillerPDF.Web.Outbox.Deliver([path]); }
    }
}

namespace KillerPDF.Shell
{
    public sealed partial class MainWindow
    {
        internal bool HasUnsavedWork => Viewer.IsDirtyRef || ViewerB.IsDirtyRef || AllSessions().Any(session => session.IsDirty);
    }
}
