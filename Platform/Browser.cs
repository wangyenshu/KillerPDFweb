// Calls from the app to the page script (wwwroot/killer.js, module "killer"). Each call passes the page's global object, which makes the
// runtime run it on the browser's main thread regardless of the calling thread.
using System.Runtime.InteropServices.JavaScript;
using Avalonia.Threading;

namespace KillerPDF.Web;

internal static partial class Browser
{
    /// <summary>The folder that holds the user's files while the tab is open: files opened from the computer and files saved by the
    /// app.</summary>
    internal static string Files { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) is { Length: > 1 } home ? home : "/home/web_user", "Documents");
    internal static JSObject Page { get; private set; } = null!;
    internal static bool HasCamera { get; private set; }

    internal static async Task Ready()
    {
        await JSHost.ImportAsync("killer", "../killer.js");
        Page = JSHost.GlobalThis;
        HasCamera = CameraThere(Page);
        Directory.CreateDirectory(Files);
    }

    [JSImport("page.openLink", "killer")] private static partial void OpenLinkOnPage(JSObject page, string url);
    [JSImport("page.hasCamera", "killer")] private static partial bool CameraThere(JSObject page);
    [JSImport("page.hash", "killer")] private static partial string HashOnPage(JSObject page);
    [JSImport("page.pickColor", "killer")] private static partial Task<string?> PickColorOnPage(JSObject page);
    [JSImport("page.print", "killer")] private static partial Task PrintOnPage(JSObject page, string path, string name);
    [JSImport("page.camera", "killer")] private static partial Task<string?> CameraOnPage(JSObject page, string folder, string done, string cancel, string take);
    [JSImport("page.unsaved", "killer")] private static partial void UnsavedOnPage(JSObject page, bool unsaved);
    [JSImport("page.say", "killer")] private static partial void SayOnPage(JSObject page, string text);
    [JSImport("page.ended", "killer")] private static partial void EndedOnPage(JSObject page);
    [JSImport("files.pick", "killer")] private static partial Task<string?> PickOnPage(JSObject page, string folder, string accept, bool several, string title);
    [JSImport("files.pickSave", "killer")] private static partial Task<string?> PickSaveOnPage(JSObject page, string folder, string name, string accept);
    [JSImport("files.canPickSave", "killer")] private static partial bool CanPickSaveOnPage(JSObject page);
    [JSImport("files.deliver", "killer")] private static partial Task<string?> DeliverOnPage(JSObject page, string path, string name);
    [JSImport("files.hasPlace", "killer")] private static partial bool HasPlaceOnPage(JSObject page, string path);
    [JSImport("files.fetch", "killer")] private static partial Task<bool> FetchOnPage(JSObject page, string url, string path);

    internal static void OpenLink(Uri url) => OpenLink(url.AbsoluteUri);
    internal static void OpenLink(string url) => OpenLinkOnPage(Page, url);
    /// <summary>The tagline shown in About, adjusted for the web port.</summary>
    internal static string Tagline(string text) => text.Replace("A free PDF editor for Windows:", "A free PDF editor, here in an unofficial web port:").Replace("Windows", "Web").Replace("উইন্ডোজ", "Web");
    internal static string Hash() => HashOnPage(Page);
    internal static Task<string?> PickColor() => PickColorOnPage(Page);
    internal static Task Print(string path, string name) => PrintOnPage(Page, path, name);
    internal static Task<string?> Camera(string folder, string done, string cancel, string take) => CameraOnPage(Page, folder, done, cancel, take);
    internal static void Unsaved(bool unsaved) => UnsavedOnPage(Page, unsaved);
    internal static void Say(string text) => SayOnPage(Page, text);
    internal static void Ended() => EndedOnPage(Page);
    /// <summary>Opens the browser's file picker and copies the selected files into <see cref="Files"/>. Returns null if the user
    /// cancels.</summary>
    internal static async Task<string[]?> Pick(string accept, bool several, string title) => Lines(await PickOnPage(Page, Files, accept, several, title));
    /// <summary>Whether the browser provides a save dialog, as Chrome and Edge do.</summary>
    internal static bool CanPickSave => CanPickSaveOnPage(Page);
    internal static async Task<string?> PickSave(string name, string accept) => Lines(await PickSaveOnPage(Page, Files, name, accept))?[0];
    /// <summary>Writes a file back to its source on the computer if the browser allows it, and downloads it otherwise. The result states
    /// which was done.</summary>
    internal static Task<string?> Deliver(string path, string name) => DeliverOnPage(Page, path, name);
    /// <summary>Whether the file is linked to a file on the computer that the browser can write to.</summary>
    internal static bool HasPlace(string path) => HasPlaceOnPage(Page, path);
    /// <summary>Downloads a URL to a file.</summary>
    internal static Task<bool> Fetch(string url, string path) => FetchOnPage(Page, url, path);
    private static string[]? Lines(string? said) => string.IsNullOrEmpty(said) ? null : said.Split('\n');

    /// <summary>Waits for a task while the dispatcher keeps running, as a modal dialog does.</summary>
    internal static T Wait<T>(Task<T> asked)
    {
        if (!Dispatcher.UIThread.CheckAccess()) return asked.GetAwaiter().GetResult();
        if (!asked.IsCompleted)
        {
            var frame = new DispatcherFrame();
            _ = asked.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            Dispatcher.UIThread.PushFrame(frame);
        }
        return asked.GetAwaiter().GetResult();
    }

    /// <summary>Handles files dropped on the page. They have already been copied in, and are passed to the control under the
    /// pointer.</summary>
    [JSExport] internal static Task OnDropped(int window, double x, double y, string paths)
    {
        Outbox.Known(paths.Split('\n'));
        Dispatcher.UIThread.Post(() => Drop.Files(window, new(x, y), paths.Split('\n')), DispatcherPriority.Input);
        return Task.CompletedTask;
    }

    /// <summary>Health check that the page calls periodically to detect an unresponsive app.</summary>
    [JSExport] internal static Task OnAsked() => Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Input).GetTask();

    /// <summary>Called when the system's high-contrast setting changes.</summary>
    [JSExport] internal static Task OnContrast(bool high)
    {
        Dispatcher.UIThread.Post(() => KillerFamily.Accessibility.DesktopContrast.Set(high));
        return Task.CompletedTask;
    }
}
