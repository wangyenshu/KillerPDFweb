// Delivers files written by the app from the tab's file system to the user's computer. Features save files in different ways, so this class
// polls the output folder and delivers new and modified files instead of relying on notifications.
using System.IO.Compression;

namespace KillerPDF.Web;

internal static class Outbox
{
    private readonly record struct State(long Size, DateTime Written);

    private static readonly Dictionary<string, State> Seen = [];
    private static readonly Lock Gate = new();
    private static readonly SemaphoreSlim Sending = new(1, 1);
    private static volatile bool _waiting;
    private static int _sending;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> Missing = [];   // saved but not yet delivered

    /// <summary>True while a saved file has not been delivered. The browser prompts before closing the tab in that state.</summary>
    internal static bool Pending => _waiting || Volatile.Read(ref _sending) > 0 || !Missing.IsEmpty;

    /// <summary>Registers files that came from the computer. They are not delivered until they change.</summary>
    internal static void Known(IEnumerable<string> paths)
    {
        lock (Gate) foreach (string path in paths) if (Look(path) is { } now) Seen[path] = now;
    }

    private static State? Look(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new(file.Length, file.LastWriteTimeUtc) : null;
    }

    /// <summary>Lists the files in the user's home folder. The app's own folders start with a dot and are excluded.</summary>
    private static IEnumerable<string> Written(string home) => Directory.EnumerateFiles(home)
        .Concat(Directory.EnumerateDirectories(home).Where(folder => !Path.GetFileName(folder).StartsWith('.')).SelectMany(folder => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)));

    internal static void Start() => _ = Task.Run(async () =>
    {
        var changing = new Dictionary<string, (State State, long Since)>();
        while (true)
        {
            await Task.Delay(350);
            try
            {
                var ready = new Dictionary<string, State>();
                bool busy = false;
                foreach (string path in Written(Path.GetDirectoryName(Browser.Files)!).ToList())
                {
                    if (Look(path) is not { } now) continue;
                    lock (Gate) if (Seen.TryGetValue(path, out var known) && known == now) { changing.Remove(path); continue; }
                    // Wait until the file is unchanged between two checks, to avoid delivering a partially written file.
                    if (!changing.TryGetValue(path, out var before) || before.State != now) { changing[path] = (now, Environment.TickCount64); busy = true; continue; }
                    long still = Environment.TickCount64 - before.Since;
                    // The app writes to a temporary file and then moves it into place (AtomicFileOutput). A leftover temporary file, or a
                    // user file with a similar name, must not block delivery of the others.
                    string name = Path.GetFileName(path);
                    if (name.StartsWith('.') || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.EndsWith('~')) { if (still < 2000) busy = true; }
                    else if (now.Size > 0 || still > 2000) ready[path] = now;   // an empty file may still be waiting for its content
                    else busy = true;
                }
                _waiting = busy || ready.Count > 0;
                // Deliver files created by the same command together.
                if (busy || ready.Count == 0) continue;
                lock (Gate) foreach (var (path, state) in ready) Seen[path] = state;
                foreach (string path in ready.Keys) changing.Remove(path);
                await Send([.. ready.Keys]);
            }
            // A failed delivery must not prevent later ones.
            catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); }
        }
    });

    /// <summary>Delivers files immediately, whether or not they have changed.</summary>
    internal static void Deliver(IReadOnlyList<string> paths) => _ = Send(paths);

    /// <summary>Waits until all saved files have been delivered, or until the timeout expires.</summary>
    internal static async Task Emptied(TimeSpan most)
    {
        await Task.Delay(1000);   // allow time for the most recent writes to be detected
        for (long end = Environment.TickCount64 + (long)most.TotalMilliseconds; (_waiting || Volatile.Read(ref _sending) > 0) && Environment.TickCount64 < end;) await Task.Delay(100);
    }

    private static async Task Send(IReadOnlyList<string> paths)
    {
        Interlocked.Increment(ref _sending);
        await Sending.WaitAsync();
        try
        {
            // Files that were opened from the computer, or already have a destination there, are written back individually.
            var loose = new List<string>();
            foreach (string path in paths) if (Browser.HasPlace(path)) await One(path); else loose.Add(path);
            if (loose.Count <= 2) { foreach (string path in loose) await One(path); return; }
            // Browsers block pages that start many downloads, so multiple files are delivered as one ZIP archive.
            string zip = Path.Combine(Path.GetTempPath(), "KillerPDF " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".zip");
            try
            {
                using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                    foreach (string path in loose) archive.CreateEntryFromFile(path, Path.GetRelativePath(path.StartsWith(Browser.Files + "/", StringComparison.Ordinal) ? Browser.Files : Path.GetDirectoryName(Browser.Files)!, path), CompressionLevel.Fastest);
                await One(zip, $"{Path.GetFileName(zip)} ({loose.Count})", loose);
            }
            finally { File.Delete(zip); }
        }
        catch (Exception e) { Lost(Path.GetFileName(paths[0]), paths, e); }
        finally { Sending.Release(); Interlocked.Decrement(ref _sending); }
    }

    private static async Task One(string path, string? called = null, IReadOnlyList<string>? holds = null)
    {
        string name = Path.GetFileName(path);
        called ??= name;
        try
        {
            Browser.Say(await Browser.Deliver(path, name) switch
            {
                "written" => "Saved " + called,
                "instead" => $"The browser could not write to the original file, so {called} was downloaded. The original is as it was.",
                _ => "Downloaded " + called,
            });
            foreach (string sent in holds ?? [path]) Missing.TryRemove(sent, out _);
        }
        catch (Exception e) { Lost(called, holds ?? [path], e); }
    }

    private static void Lost(string name, IReadOnlyList<string> paths, Exception e)
    {
        System.Diagnostics.Trace.WriteLine(e);
        foreach (string path in paths) Missing[path] = true;
        Browser.Say($"{name} could not be saved to the computer. Save it again. ({e.Message.Split('\n')[0]})");
    }
}
