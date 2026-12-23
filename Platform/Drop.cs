// Files dropped on the page. They have already been copied to the tab's folder, and are passed to the app as a desktop drag: enter, move
// and drop over the control under the pointer.
using Avalonia.Input.Raw;
using KillerPDF.Web.Windowing;

namespace KillerPDF.Web;

internal static class Drop
{
    internal static void Files(int window, Point at, string[] paths)
    {
        if (WebDesktop.InputOf(window) is not { } target) return;
        var data = new DataTransfer();
        foreach (string path in paths) data.Add(DataTransferItem.CreateFile(new DroppedFile(path)));
        foreach (var step in new[] { RawDragEventType.DragEnter, RawDragEventType.DragOver, RawDragEventType.Drop })
            WebDesktop.Drag(target, step, at, data);
    }
}
