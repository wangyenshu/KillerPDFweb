using Avalonia;
using Avalonia.Browser;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace KillerPDF.Web.Windowing;

public static class WebStart
{
    /// <summary>Runs a desktop-style app in the page. The app has its own thread, so modal dialogs can block while the page stays
    /// responsive. Returns when the last window has closed.</summary>
    public static async Task RunAsync(AppBuilder builder, string[] args, BrowserPlatformOptions? options = null)
    {
        builder = await Avalonia.Browser.BrowserAppBuilder.PreSetupBrowser(builder, options);
        builder = builder.AfterPlatformServicesSetup(_ => WebWindowingPlatform.Register());
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { builder.StartWithClassicDesktopLifetime(args); ended.TrySetResult(); }
            catch (Exception e) { Console.Error.WriteLine(e); ended.TrySetException(e); }
        }) { Name = "KillerPDF" };
        thread.Start();
        await ended.Task;
    }
}
