"""Adapts source files that need changes to run in a browser.

Each rule names the text it replaces. If that text is not found, the build stops, so that upstream changes are not missed.

Usage: web.py <folder of translated shared files> <output folder> <files of the Linux app>
       web.py --engine <output folder> <engine files>"""
import os
import re
import sys

shared, out, own = sys.argv[1], sys.argv[2], sys.argv[3:]
R = re.compile

# ---- Engine files that use APIs unavailable in the browser ----
POINTERS = 'private static readonly unsafe IntPtr %sPointer = (IntPtr)(delegate* unmanaged[Cdecl]<%s>)&%sSource;'
CALLED = '[UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]\n    private static '
FORMS = [(R(r'(\bvalue = )mapped\.Normalize\(NormalizationForm\.FormKC\)|([:=] )text\.Normalize\(NormalizationForm\.FormKC\)'),
          lambda m: (m[1] or m[2]) + 'KillerPdf.Engine.Web.CompatibilityForms.Normalize(' + ('mapped' if m[1] else 'text') + ', NormalizationForm.FormKC)')]
ENGINE = {
    'PdfStandardSecurityHandler.cs': FORMS, 'PdfCsv.cs': FORMS,
    'PdfFontResourceReader.cs': [('CharacterText(code)?.Normalize(NormalizationForm.FormKD);', 'CharacterText(code) is { } whole ? KillerPdf.Engine.Web.CompatibilityForms.Normalize(whole, NormalizationForm.FormKD) : null;')],
    'OpenJpegDecoder.cs': [
        # WebAssembly supports native callbacks only to methods that are known at build time.
        (R(r'    \[UnmanagedFunctionPointer\(CallingConvention\.Cdecl\)\]\n    private delegate .*;\n'), ''),
        (R(r'    private static readonly (?:Read|Skip|Seek)Callback \w+ = \w+;\n'), ''),
        ('private static readonly IntPtr ReaderPointer = Marshal.GetFunctionPointerForDelegate(Reader);', POINTERS % ('Reader', 'IntPtr, nuint, IntPtr, nuint', 'Read')),
        ('private static readonly IntPtr SkipperPointer = Marshal.GetFunctionPointerForDelegate(Skipper);', POINTERS % ('Skipper', 'long, IntPtr, long', 'Skip')),
        ('private static readonly IntPtr SeekerPointer = Marshal.GetFunctionPointerForDelegate(Seeker);', POINTERS % ('Seeker', 'long, IntPtr, int', 'Seek')),
        ('private static nuint ReadSource(', CALLED + 'nuint ReadSource('),
        ('private static long SkipSource(', CALLED + 'long SkipSource('),
        ('private static int SeekSource(', CALLED + 'int SeekSource('),
        # An image component structure is 52 bytes in WebAssembly instead of 64, because pointers are 4 bytes.
        ('components + component * 64;', 'components + component * 52;'),
        ('Marshal.ReadIntPtr(item, 48)', 'Marshal.ReadIntPtr(item, 44)'),
        (R(r'    static OpenJpegDecoder\(\) =>\n(?:.*\n)*?        \}\);\n'), ''),
        ('[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.System32)]\n', ''),
    ],
}
OPEN_URL = R(r'(?:System\.Diagnostics\.)?Process\.Start\(new (?:System\.Diagnostics\.)?ProcessStartInfo\(([^{}]*?)\)\s*\{ UseShellExecute = true \}\)')

# ---- Files of the Linux app, copied to the output folder ----
OWN = {
    'App.cs': [
        ('using Avalonia.Headless;\n', ''),
        # Headless commands are available only on the desktop.
        ('AppBuilder.Configure<CommandApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).With(Fonts).SetupWithoutStarting();',
         'throw new PlatformNotSupportedException();'),
        ('AppBuilder.Configure<App>().UsePlatformDetect().With(Fonts).LogToTrace(Avalonia.Logging.LogEventLevel.Warning).StartWithClassicDesktopLifetime(args)', '0'),
        ('catch (EntryPointNotFoundException) { }', 'catch (Exception) { }'),
        # The first window fills the page.
        ('            desktop.MainWindow = first;\n', '            desktop.MainWindow = first;\n            first.WindowState = WindowState.Maximized;\n'),
        # No system fonts are available. Fallback fonts are downloaded from the server (Platform/WebFonts.cs).
        ('FontFamilyMappings = faces }', 'FontFamilyMappings = Named(faces), FontFallbacks = KillerPDF.Web.WebFonts.Fallbacks }'),
        ('    internal static FontManagerOptions Fonts\n', '    private static Dictionary<string, FontFamily> Named(Dictionary<string, FontFamily> faces) { KillerPDF.Web.WebFonts.Name(faces); return faces; }\n    internal static FontManagerOptions Fonts\n'),
        ('FontManager.Current.AddFontCollection(new BuiltInFonts());', 'FontManager.Current.AddFontCollection(new BuiltInFonts()); FontManager.Current.AddFontCollection(new KillerPDF.Web.WebFonts());'),
        ('if (args.Length > 1 && args[0] == "--check") return Check.Run(args[1]);\n', ''),
        ('if (args.Length > 1 && args[0] == "--check-live") return Check.Run(args[1], live: true);\n', ''),
    ],
    'TextFonts.cs': [
        ('var start = new System.Diagnostics.ProcessStartInfo("fc-list")', 'if (OperatingSystem.IsBrowser()) return "";\n            var start = new System.Diagnostics.ProcessStartInfo("fc-list")'),
    ],
    'Printing.cs': [
        # The browser's print dialog is the only printer. Platform/Printing.Web.cs replaces the CUPS commands.
        ('internal static class Cups\n{', 'internal static partial class Cups\n{'),
        ('internal static string? Ask(string program, string[] arguments)', 'private static string? AskDesktop(string program, string[] arguments)'),
        ('internal static string? Ppd(string printer)', 'private static string? PpdOfDesktop(string printer)'),
        ('internal static async Task Print(string printer,', 'private static async Task PrintOnDesktop(string printer,'),
    ],
    'Tesseract.cs': [
        # Tesseract is linked into the app's native WebAssembly module (Native/build.sh).
        ('internal const string Name = "killerpdf-tesseract";', 'internal const string Name = "libtesseract";'),
        ('    static Library() => NativeLibrary.SetDllImportResolver(typeof(Library).Assembly, (name, _, _) => name == Name ? Handle.Value : IntPtr.Zero);\n', ''),
        ('internal static bool Installed => Handle.Value != IntPtr.Zero;', 'internal static bool Installed => true;'),
    ],
    'Scanning.cs': [
        # Scanning uses the cameras available to the browser (Platform/Camera.cs).
        ('internal static bool ManagerInstalled => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(\':\')\n            .Any(folder => folder.Length > 0 && File.Exists(Path.Combine(folder, Program)));',
         'internal static bool ManagerInstalled => KillerPDF.Web.Browser.HasCamera;'),
        ('private static async Task<(string Said, int Exit)> Run(IReadOnlyList<string> arguments, Action<string> hear, CancellationToken stop)\n        {',
         'private static Task<(string Said, int Exit)> Run(IReadOnlyList<string> arguments, Action<string> hear, CancellationToken stop) => KillerPDF.Web.Camera.Scanimage(arguments, hear, stop);\n        private static async Task<(string Said, int Exit)> RunOnDesktop(IReadOnlyList<string> arguments, Action<string> hear, CancellationToken stop)\n        {'),
    ],
    'Missing.cs': [
        # Bitmaps are RGBA in the browser and BGRA on the desktop. The shared code expects BGRA.
        ('fixed (byte* at = to) from.CopyPixels(new PixelRect(area.X, area.Y, area.Width, area.Height), (nint)(at + offset), to.Length - offset, stride);',
         'fixed (byte* at = to) from.CopyPixels(new PixelRect(area.X, area.Y, area.Width, area.Height), (nint)(at + offset), to.Length - offset, stride);\n            KillerPDF.Web.PixelOrder.ToBgra(from, to[offset..], area.Width, area.Height, stride);'),
    ],
    'Imaging.cs': [
        ('try { _bitmap.CopyPixels(new PixelRect(0, 0, width, height), pin.AddrOfPinnedObject() + offset, to.Length - offset, stride); }',
         'try { _bitmap.CopyPixels(new PixelRect(0, 0, width, height), pin.AddrOfPinnedObject() + offset, to.Length - offset, stride); KillerPDF.Web.PixelOrder.ToBgra(_bitmap, to.AsSpan(offset), width, height, stride); }'),
    ],
    'DialogFrame.Linux.cs': [
        # A window sized to its content has a height of NaN. Converting NaN to an integer gives 0 on the desktop but a very large number in
        # WebAssembly.
        ('(int)Math.Ceiling(win.Height * win.RenderScaling)', '(int)Math.Ceiling((double.IsNaN(win.Height) ? 0 : win.Height) * win.RenderScaling)'),
    ],
    'LinuxUpdate.cs': [
        # A web page is updated on its server, so the app only shows that a new version exists and links to the release page.
        ('internal static Func<string, string[], string?> Ask { get; set; } = Run;', 'internal static Func<string, string[], string?> Ask { get; set; } = (_, _) => null;'),
        ('internal static Func<ProcessStartInfo, bool> Start { get; set; } = info => Process.Start(info) != null;', 'internal static Func<ProcessStartInfo, bool> Start { get; set; } = _ => false;'),
    ],
}

# ---- Shared files, changed in place ----
SHARED = {}
def each(name): return SHARED.setdefault(name, [])
for name in ('Controls/FooterLink.cs', 'Controls/Viewer/PdfViewer.Links.cs', 'Controls/Viewer/PdfViewer.PageSelection.cs', 'Shell/KeyboardShortcuts.cs', 'Services/WebLink.cs'):
    each(name).append((OPEN_URL, r'KillerPDF.Web.Browser.OpenLink(\1)'))

# Fully qualified certificate types, which the aliases in Engine/Aliases.cs cannot replace.
each('Services/PdfEngineIntegration.cs').extend([
    ('System.Security.Cryptography.X509Certificates.RSACertificateExtensions.GetRSAPublicKey(certificate)', 'certificate.GetRSAPublicKey()'),
    (R(r'System\.Security\.Cryptography\.X509Certificates\.(X509Certificate2|X509KeyUsageExtension)\b'), r'\1')])
each('Shell/FileOperations.cs').append((R(r'System\.Security\.Cryptography\.X509Certificates\.(X509Certificate2)\b'), r'\1'))

each('Services/PdfFonts.cs').extend([
    ('if (TryLoadIndex(signature)) return;', 'if (TryLoadIndex(signature)) { ListWebFonts(); return; }'),
    ('                SaveIndex(signature);\n', '                SaveIndex(signature);\n                ListWebFonts();\n'),
    ('        private static string IndexPath =>', '        private static void ListWebFonts() => KillerPDF.Web.WebFonts.List((family, path) => AddFace(family, FaceStyle.Regular, path, 0));\n        private static string IndexPath =>'),
    ('File.ReadAllBytes(face.Path)', 'KillerPDF.Web.WebFonts.Read(face.Path)')])
each('Services/FontCoverage.cs').extend([
    ('            var cov = CoverageFor(family);\n            if (cov is null) return false;', '            if (KillerPDF.Web.WebFonts.Lacks(family, text)) return false;\n            var cov = CoverageFor(family);\n            if (cov is null) return false;'),
    ('["Nirmala UI"]', '["Nirmala UI", "Noto Sans Devanagari", "Noto Sans Bengali", "Noto Sans Gurmukhi", "Noto Sans Gujarati", "Noto Sans Oriya", "Noto Sans Tamil", "Noto Sans Telugu", "Noto Sans Kannada", "Noto Sans Malayalam", "Noto Sans Sinhala"]'),
    ('["Leelawadee UI", "Tahoma"]', '["Leelawadee UI", "Tahoma", "Noto Sans Thai"]'),
    ('"Tahoma", "Traditional Arabic"]', '"Tahoma", "Traditional Arabic", "Noto Sans Arabic", "Noto Sans Hebrew"]'),
    ('"Segoe UI Symbol", "Segoe UI Emoji"]', '"Segoe UI Symbol", "Segoe UI Emoji", "DejaVu Sans", "Noto Sans Symbols 2", "Noto Sans Symbols", "Noto Sans Georgian", "Noto Sans Armenian", "Noto Sans Ethiopic", "Noto Sans Khmer", "Noto Sans Lao", "Noto Sans Myanmar"]')])

each('Shell/About.Extras.cs').append((R(r'Loc\("Str_Tagline"\)\.Replace\("Windows", "Linux"\)\.Replace\("[^"]+", "[^"]+"\)'), 'KillerPDF.Web.Browser.Tagline(Loc("Str_Tagline"))'))
# There is no folder to open, so the tab menu offers a download instead (Platform/Desktop.cs).
each('Controls/Viewer/PdfViewer.TabStrip.cs').append(('Loc("Str_Ctx_OpenContainingFolder")', 'Loc("Str_QA_Downloads")'))
each('Controls/FileDialog.xaml.cs').extend([
    ('            Prepare();\n            return ShowDialog();', '            StartInTab();\n            Prepare();\n            return ShowDialog();'),
    ('string? remembered = UsableRemembered(Services.ThemeManager.GetSetting(LastDirKey));', 'string? remembered = null;')])

def change(text, rules, name):
    for old, new in rules:
        if isinstance(old, str):
            if old not in text: sys.exit(f'web.py: {name} no longer has: {old[:120]}')
            text = text.replace(old, new)
        else:
            text, count = old.subn(new, text)
            if not count: sys.exit(f'web.py: {name} no longer matches: {old.pattern[:120]}')
    return text

def write(path, text):
    if os.path.exists(path) and open(path, encoding='utf-8-sig').read() == text: return
    with open(path, 'w', encoding='utf-8') as f: f.write(text)

os.makedirs(out, exist_ok=True)
for path in own:
    name = os.path.basename(path)
    with open(path, encoding='utf-8-sig') as f: text = f.read().replace('\r\n', '\n')
    write(os.path.join(out, name), change(text, (ENGINE if shared == '--engine' else OWN)[name], name))
if shared == '--engine': sys.exit()

for name, rules in SHARED.items():
    path = os.path.join(shared, name.replace('/', '__'))   # file names as written by wpf2cs.py
    with open(path, encoding='utf-8-sig') as f: text = f.read()
    write(path, change(text, rules, name))
