// Printing through the browser's print dialog, which is presented as the only printer. The app's print window lays out the sheets and
// creates a PDF, as on Linux, and the browser prints it.
using System.Text;

namespace System.Printing;

internal static partial class Cups
{
    private const string Printer = "Browser";

    /// <summary>The output that the CUPS commands would return for that printer.</summary>
    internal static string? Ask(string program, string[] arguments) => program switch
    {
        "lpstat" when arguments is ["-e"] or ["-a"] => Printer + "\n",
        "lpstat" => "system default destination: " + Printer + "\n",
        "lpoptions" => new StringBuilder().AppendLine("PageSize/Media Size: " + string.Join(' ', Sizes.Select(size => size == Usual ? "*" + size : size))).ToString(),
        _ => null,
    };
    private static readonly string[] Sizes = ["A4", "Letter", "Legal", "A3", "A5", "A6", "B4", "B5", "Tabloid", "Executive", "Env10", "EnvDL", "EnvC5", "4x6", "5x7", "A2", "A1", "A0"];
    // Default to Letter in the regions that use it, and to A4 elsewhere.
    private static string Usual => Globalization.CultureInfo.CurrentCulture.Name is { Length: > 3 } name && name[^2..] is "US" or "CA" or "MX" or "PH" or "CO" or "CL" or "VE" ? "Letter" : "A4";
    internal static string? Ppd(string printer) => null;

    internal static async Task Print(string printer, PrintTicket ticket, string file, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        await KillerPDF.Web.Browser.Print(file, "KillerPDF");
    }
}
