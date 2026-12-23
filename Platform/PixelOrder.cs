namespace KillerPDF.Web;

/// <summary>Converts bitmaps from the browser's RGBA pixel order to the BGRA order that the shared code expects.</summary>
internal static class PixelOrder
{
    internal static void ToBgra(Avalonia.Media.Imaging.Bitmap from, Span<byte> pixels, int width, int height, int stride)
    {
        if (from.Format != Avalonia.Platform.PixelFormats.Rgba8888) return;
        for (int y = 0; y < height; y++)
        {
            var row = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(pixels.Slice(y * stride, width * 4));
            foreach (ref uint pixel in row) pixel = pixel & 0xFF00FF00 | (pixel & 0xFF) << 16 | pixel >> 16 & 0xFF;
        }
    }
}
