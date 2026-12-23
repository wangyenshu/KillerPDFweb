using Avalonia.Platform.Storage;

namespace KillerPDF.Web.Windowing;

/// <summary>A file in the tab's file system, as supplied by a drag-and-drop operation.</summary>
public sealed class DroppedFile(string path) : IStorageFile
{
    public string Name => System.IO.Path.GetFileName(path);
    public Uri Path { get; } = new UriBuilder { Scheme = "file", Host = "", Path = path }.Uri;
    public bool CanBookmark => false;
    public Task<StorageItemProperties> GetBasicPropertiesAsync() => Task.FromResult(new StorageItemProperties((ulong)new FileInfo(path).Length));
    public Task<Stream> OpenReadAsync() => Task.FromResult<Stream>(File.OpenRead(path));
    public Task<Stream> OpenWriteAsync() => Task.FromResult<Stream>(File.Create(path));
    public Task<string?> SaveBookmarkAsync() => Task.FromResult<string?>(null);
    public Task<IStorageFolder?> GetParentAsync() => Task.FromResult<IStorageFolder?>(null);
    public Task DeleteAsync() { File.Delete(path); return Task.CompletedTask; }
    public Task<IStorageItem?> MoveAsync(IStorageFolder destination) => Task.FromResult<IStorageItem?>(null);
    public void Dispose() { }
}
