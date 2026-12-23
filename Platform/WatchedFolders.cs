// Support for Services/WatchedFolderService.cs. The tab's file system has no links and no other writers, so few checks are required.
namespace KillerPDF.Services;

internal static class RealFolder { internal static string Of(string path) => Path.GetFullPath(path); }

public sealed partial class WatchedFolderService
{
    private static FileStream OpenInput(string path, FileShare share) => new(Path.GetFullPath(path), FileMode.Open, FileAccess.Read, share);

    private sealed class DirectoryLease : IDisposable
    {
        public string Identity { get; private init; } = "";
        public static DirectoryLease Acquire(string directory)
        {
            string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
            return Directory.Exists(path) ? new() { Identity = path } : throw new DirectoryNotFoundException($"'{path}' is not a folder.");
        }
        public void Dispose() { }
    }
}
