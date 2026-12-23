namespace KillerPDF.Services;

/// <summary>Eyedropper for the color picker. Uses the browser's own, which is available in Chrome and Edge.</summary>
internal static class ScreenColor
{
    internal static async Task<Color?> PickAsync(Window owner)
    {
        string? picked = await Web.Browser.PickColor();
        if (picked == "none") KillerDialog.Show(owner, "This browser has no eyedropper. Chrome and Edge do.", "KillerPDF", MessageBoxButton.OK, MessageBoxImage.Information);
        return picked is { Length: 7 } && Color.TryParse(picked, out var color) ? color : null;
    }
}
