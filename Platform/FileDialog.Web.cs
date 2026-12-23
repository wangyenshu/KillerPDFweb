// File dialogs in the browser. Files are opened through the browser's file picker, which is the only way for a page to access files on the
// computer. Saving uses the browser's save dialog where available. Otherwise, and for folders, the app's own dialog shows the tab's folder,
// and saved files are delivered as downloads (Outbox.cs).
using KillerPDF.Services;
using KillerPDF.Web;

namespace KillerPDF.Controls;

public partial class FileDialog
{
    public new bool? ShowDialog()
    {
        string[] patterns = AcceptedPatterns();
        if (_mode == FileDialogMode.Open)
        {
            if (Browser.Wait(Browser.Pick(string.Join(",", patterns), Multiselect, Title ?? "")) is not { } picked) return false;
            Outbox.Known(picked);
            FileNames = picked;
            FileName = picked[0];
            SelectFilterFor(picked[0]);
            return true;
        }
        if (_mode == FileDialogMode.Save && !IsFileNameReadOnly && Browser.CanPickSave)
        {
            string name = Path.GetFileName(FileName);
            string wanted = FilterExtension(FilterIndex) ?? (DefaultExt.Length > 0 ? "." + DefaultExt.TrimStart('.') : "");
            if (name.Length == 0) name = "document" + wanted;
            else if (AddExtension && Path.GetExtension(name).Length == 0) name += wanted;
            string? path;
            // Browsers open a file picker only shortly after a click. If the picker is blocked, use the app's own dialog.
            try { path = Browser.Wait(Browser.PickSave(name, string.Join(",", patterns))); }
            catch (System.Runtime.InteropServices.JavaScript.JSException e) { System.Diagnostics.Trace.WriteLine(e.Message); return base.ShowDialog(); }
            if (path is null) return false;
            if (Path.GetExtension(path).Length == 0) path += wanted;
            FileName = path;
            FileNames = [path];
            SelectFilterFor(path);
            return true;
        }
        return base.ShowDialog();
    }

    /// <summary>Initial state of the app's own dialog: the tab's folder and a readable name for it.</summary>
    private void StartInTab()
    {
        if (string.IsNullOrEmpty(InitialDirectory) || !InitialDirectory.StartsWith(Browser.Files, StringComparison.Ordinal)) InitialDirectory = Browser.Files;
        if (_mode != FileDialogMode.Save) return;
        if (Path.IsPathRooted(FileName) && !FileName.StartsWith(Browser.Files, StringComparison.Ordinal)) FileName = Path.GetFileName(FileName);
        if (FileName.StartsWith("killerpdf_temp_", StringComparison.Ordinal)) FileName = "Document" + Path.GetExtension(FileName);
    }

    private string[][] FilterPatterns() => [.. Filter.Split('|').Chunk(2).Where(part => part.Length == 2).Select(part => part[1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))];

    /// <summary>The file extensions of all filters combined, or none if any filter accepts all files.</summary>
    private string[] AcceptedPatterns()
    {
        string[] all = [.. FilterPatterns().SelectMany(p => p).Distinct(StringComparer.OrdinalIgnoreCase)];
        return all.Any(p => p is "*" or "*.*") && all.Length == 1 ? [] : [.. all.Where(p => p.StartsWith("*.", StringComparison.Ordinal) && p != "*.*").Select(p => p[1..].ToLowerInvariant()).Distinct()];
    }

    private string? FilterExtension(int index) => FilterPatterns() is { Length: > 0 } all && all[Math.Clamp(index, 1, all.Length) - 1].FirstOrDefault(p => p.StartsWith("*.", StringComparison.Ordinal) && p != "*.*") is { } first ? first[1..] : null;

    /// <summary>Selects the file type that matches the chosen extension.</summary>
    private void SelectFilterFor(string path)
    {
        string ending = "*" + Path.GetExtension(path);
        var all = FilterPatterns();
        if (FilterIndex >= 1 && FilterIndex <= all.Length && all[FilterIndex - 1].Contains(ending, StringComparer.OrdinalIgnoreCase)) return;
        int at = Array.FindIndex(all, p => p.Contains(ending, StringComparer.OrdinalIgnoreCase));
        if (at >= 0) FilterIndex = at + 1;
    }

    private static List<(string Label, string Path)> ExplorerQuickAccessPlaces() => [];
    private static List<(string? Label, string Path)> MountedPlaces(string localDisk) => [(null, Browser.Files)];
    internal static List<FolderNode> MountedRoots(string localDisk) => [FolderNode.Disk(Browser.Files, "Browser tab")];

    // Avalonia does not generate fields for named rows and columns.
    private RowDefinition PlacesRow => ((Avalonia.Controls.Grid)PlacesList.Parent!).RowDefinitions[2];
    private ColumnDefinition ImagePreviewGapColumn => ((Avalonia.Controls.Grid)ImagePreviewHost.Parent!).ColumnDefinitions[3];
    private ColumnDefinition ImagePreviewColumn => ((Avalonia.Controls.Grid)ImagePreviewHost.Parent!).ColumnDefinitions[4];
}
