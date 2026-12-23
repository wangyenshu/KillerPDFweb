// Implements scanning with the camera. This replaces the scanimage command, so the scan window and all later steps work as they do with a
// scanner.
namespace KillerPDF.Web;

internal static class Camera
{
    internal static async Task<(string Said, int Exit)> Scanimage(IReadOnlyList<string> arguments, Action<string> hear, CancellationToken stop)
    {
        if (arguments.Contains("-f")) return (Browser.HasCamera ? "camera\t\tCamera\tcamera\n" : "", 0);
        if (arguments.Contains("-A")) return ("", 0);
        string? batch = arguments.FirstOrDefault(argument => argument.StartsWith("--batch=", StringComparison.Ordinal))?["--batch=".Length..];
        if (batch is null) return ("", 1);
        string? failed = await Browser.Camera(Path.GetDirectoryName(batch)!, "Done", "Cancel", "Take picture");
        if (!string.IsNullOrEmpty(failed)) { hear("scanimage: open of device camera failed: " + failed); return ("", 1); }
        foreach (string _ in Directory.GetFiles(Path.GetDirectoryName(batch)!, "page*.png")) hear("Scanned page 1. (scanner status = 5)");
        return ("", 0);
    }
}
