// Fallback fonts for characters that the app's own fonts do not cover. A web page has no access to system fonts, so these are downloaded
// from the server when first needed. The user interface and document text without a font of its own use the same files.
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Avalonia.Media;
using Avalonia.Media.Fonts;

namespace KillerPDF.Web;

internal sealed class WebFonts : FontCollectionBase
{
    private sealed record Face(string Family, string File, UnicodeRange Letters);
    private static Face Of(string family, string file, string letters) => new(family, file, UnicodeRange.Parse(letters));

    // Fonts are searched in this order.
    private static readonly Face[] All =
    [
        Of("Noto Sans Arabic", "NotoSansArabic-Regular.ttf", "U+0600-06FF, U+0750-077F, U+08A0-08FF, U+FB50-FDFF, U+FE70-FEFE"),
        Of("Noto Sans Hebrew", "NotoSansHebrew-Regular.ttf", "U+0590-05FF, U+FB1D-FB4F"),
        Of("Noto Sans Devanagari", "NotoSansDevanagari-Regular.ttf", "U+0900-097F, U+1CD0-1CFF, U+A8E0-A8FF"),
        Of("Noto Sans Bengali", "NotoSansBengali-Regular.ttf", "U+0980-09FF"),
        Of("Noto Sans Gurmukhi", "NotoSansGurmukhi-Regular.ttf", "U+0A00-0A7F"),
        Of("Noto Sans Gujarati", "NotoSansGujarati-Regular.ttf", "U+0A80-0AFF"),
        Of("Noto Sans Oriya", "NotoSansOriya-Regular.ttf", "U+0B00-0B7F"),
        Of("Noto Sans Tamil", "NotoSansTamil-Regular.ttf", "U+0B80-0BFF"),
        Of("Noto Sans Telugu", "NotoSansTelugu-Regular.ttf", "U+0C00-0C7F"),
        Of("Noto Sans Kannada", "NotoSansKannada-Regular.ttf", "U+0C80-0CFF"),
        Of("Noto Sans Malayalam", "NotoSansMalayalam-Regular.ttf", "U+0D00-0D7F"),
        Of("Noto Sans Sinhala", "NotoSansSinhala-Regular.ttf", "U+0D80-0DFF"),
        Of("Noto Sans Thai", "NotoSansThai-Regular.ttf", "U+0E00-0E7F"),
        Of("Noto Sans Lao", "NotoSansLao-Regular.ttf", "U+0E80-0EFF"),
        Of("Noto Sans Myanmar", "NotoSansMyanmar-Regular.ttf", "U+1000-109F, U+A9E0-A9FF, U+AA60-AA7F"),
        Of("Noto Sans Georgian", "NotoSansGeorgian-Regular.ttf", "U+10A0-10FF, U+1C90-1CBF, U+2D00-2D2F"),
        Of("Noto Sans Armenian", "NotoSansArmenian-Regular.ttf", "U+0530-058F, U+FB13-FB17"),
        Of("Noto Sans Ethiopic", "NotoSansEthiopic-Regular.ttf", "U+1200-139F, U+2D80-2DDF, U+AB00-AB2F"),
        Of("Noto Sans Khmer", "NotoSansKhmer-Regular.ttf", "U+1780-17FF, U+19E0-19FF"),
        Of("NanumGothic", "NanumGothic-Regular.ttf", "U+1100-11FF, U+3130-318F, U+A960-A97F, U+AC00-D7FF"),
        Of("Droid Sans Fallback", "DroidSansFallbackFull.ttf", "U+2E80-9FFF, U+F900-FAFF, U+FE30-FE4F, U+FF00-FFEF, U+20000-2FA1F"),
        Of("DejaVu Sans", "DejaVuSans.ttf", "U+0021-2E7F, U+A640-A7FF, U+FB00-FB4F, U+1D400-1D7FF, U+1F000-1F64F"),
        Of("Noto Sans Symbols 2", "NotoSansSymbols2-Regular.ttf", "U+2100-2BFF, U+1F000-1FBFF"),
        Of("Noto Sans Symbols", "NotoSansSymbols-Regular.ttf", "U+0300-036F, U+2000-2BFF, U+1F100-1F7FF"),
    ];

    private const string Folder = "/usr/share/killerpdf-fonts/";   // not a folder that the app scans for installed fonts
    private static readonly Dictionary<string, Face> ByFamily = All.ToDictionary(face => face.Family, StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, long> Failed = [];
    private static readonly Lock Gate = new();

    public override Uri Key { get; } = new("fonts:Web");
    private static FontFamily Family(string name) => new("fonts:Web#" + name);

    internal static IReadOnlyList<FontFallback> Fallbacks { get; } = [.. All.Select(face => new FontFallback { FontFamily = Family(face.Family), UnicodeRange = face.Letters })];
    /// <summary>Font family names that the app can request directly.</summary>
    internal static void Name(Dictionary<string, FontFamily> faces) { foreach (var face in All) faces[face.Family] = Family(face.Family); }

    private readonly HashSet<string> _read = [];
    public override bool TryGetGlyphTypeface(string family, FontStyle style, FontWeight weight, FontStretch stretch, [NotNullWhen(true)] out GlyphTypeface? typeface)
    {
        if (ByFamily.TryGetValue(family, out var face))
            lock (_read)
                if (!_read.Contains(family) && Fetched(face))
                {
                    _read.Add(family);
                    TryAddGlyphTypeface(File.OpenRead(Folder + face.File), out _);
                }
        return base.TryGetGlyphTypeface(family, style, weight, stretch, out typeface);
    }

    /// <summary>Adds these fonts to the app's list of installed fonts before they are downloaded.</summary>
    internal static void List(Action<string, string> add) { foreach (var face in All) add(face.Family, Folder + face.File); }

    /// <summary>Whether a font is known not to cover a text, determined without downloading it. Symbols such as currency signs and arrows
    /// can occur in any of the fonts.</summary>
    internal static bool Lacks(string family, string text) =>
        ByFamily.TryGetValue(family, out var face) && text.EnumerateRunes().Any(rune => rune.Value is > 0x2FF and (< 0x2000 or > 0x2BFF) && !face.Letters.IsInRange(rune.Value));

    /// <summary>Returns the contents of a font file, downloading it first if necessary.</summary>
    internal static byte[] Read(string path)
    {
        if (path.StartsWith(Folder, StringComparison.Ordinal) && Array.Find(All, face => path.EndsWith(face.File, StringComparison.Ordinal)) is { } face && !Fetched(face))
            throw new FileNotFoundException(null, path);
        return File.ReadAllBytes(path);
    }

    private static bool Fetched(Face face)
    {
        string path = Folder + face.File;
        if (File.Exists(path)) return true;
        lock (Gate)
        {
            if (File.Exists(path)) return true;
            // After a failed download, wait a minute before retrying, instead of retrying for every character.
            if (Failed.TryGetValue(face.File, out long at) && Environment.TickCount64 - at < 60_000) return false;
            Directory.CreateDirectory(Folder);
            if (Task.Run(() => Browser.Fetch("fonts/" + face.File, path)).GetAwaiter().GetResult()) return true;
            Failed[face.File] = Environment.TickCount64;
            return false;
        }
    }
}
