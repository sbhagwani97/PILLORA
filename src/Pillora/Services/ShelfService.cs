using System.Diagnostics;
using System.Text.Json;

namespace Pillora.Services;

public sealed class ShelfItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; init; } = "";
    public string StoredPath { get; init; } = "";
    public string OriginalPath { get; init; } = "";
    public long SizeBytes { get; init; }
    public bool IsDirectory { get; init; }
    public DateTime AddedAt { get; init; } = DateTime.Now;

    public string FormattedSize => IsDirectory ? "Folder" : FormatBytes(SizeBytes);

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
    }
}

/// <summary>
/// Magnetic Shelf holding tray: copies dropped files (preserving screenshots/temp files)
/// into %LOCALAPPDATA%\Pillora\Shelf\ without ever moving or deleting originals.
/// </summary>
public sealed class ShelfService
{
    private readonly string _shelfDir;
    private readonly string _indexPath;
    private readonly List<ShelfItem> _items = new();

    public IReadOnlyList<ShelfItem> Items => _items;
    public event Action? ShelfChanged;

    public ShelfService()
    {
        _shelfDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Pillora", "Shelf");
        _indexPath = Path.Combine(_shelfDir, "shelf.json");
        Directory.CreateDirectory(_shelfDir);
        Load();
    }

    public async Task AddPathAsync(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)) return;
        await Task.Run(() =>
        {
            try
            {
                bool isDir = Directory.Exists(sourcePath);
                bool isFile = File.Exists(sourcePath);
                if (!isDir && !isFile) return;

                string name = Path.GetFileName(sourcePath.TrimEnd(Path.DirectorySeparatorChar));
                if (string.IsNullOrEmpty(name)) name = "item";

                string storedPath = sourcePath;
                long size = 0;

                if (isFile)
                {
                    var fi = new FileInfo(sourcePath);
                    size = fi.Length;
                    // Copy files <= 250 MB so ephemeral screenshots never disappear
                    if (size <= 250L * 1024 * 1024)
                    {
                        var folder = Path.Combine(_shelfDir, Guid.NewGuid().ToString("N")[..8]);
                        Directory.CreateDirectory(folder);
                        storedPath = Path.Combine(folder, name);
                        File.Copy(sourcePath, storedPath, overwrite: true);
                    }
                }

                var item = new ShelfItem
                {
                    Name = name,
                    OriginalPath = sourcePath,
                    StoredPath = storedPath,
                    SizeBytes = size,
                    IsDirectory = isDir
                };

                lock (_items)
                {
                    _items.Insert(0, item);
                    if (_items.Count > 30) _items.RemoveAt(_items.Count - 1);
                }
                Save();
            }
            catch { }
        });
        ShelfChanged?.Invoke();
    }

    public void Remove(string id)
    {
        ShelfItem? hit;
        lock (_items)
        {
            hit = _items.FirstOrDefault(x => x.Id == id);
            if (hit is not null) _items.Remove(hit);
        }
        if (hit is not null)
        {
            try
            {
                if (hit.StoredPath.StartsWith(_shelfDir, StringComparison.OrdinalIgnoreCase) && File.Exists(hit.StoredPath))
                {
                    File.Delete(hit.StoredPath);
                    var dir = Path.GetDirectoryName(hit.StoredPath);
                    if (dir is not null && dir != _shelfDir && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                        Directory.Delete(dir);
                }
            }
            catch { }
            Save();
            ShelfChanged?.Invoke();
        }
    }

    public void Clear()
    {
        List<string> ids;
        lock (_items) { ids = _items.Select(x => x.Id).ToList(); }
        foreach (var id in ids) Remove(id);
    }

    public static void OpenItem(ShelfItem item)
    {
        try
        {
            var path = File.Exists(item.StoredPath) || Directory.Exists(item.StoredPath) ? item.StoredPath : item.OriginalPath;
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { }
    }

    public static void RevealInExplorer(ShelfItem item)
    {
        try
        {
            var path = File.Exists(item.OriginalPath) ? item.OriginalPath : item.StoredPath;
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch { }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_indexPath)) return;
            var list = JsonSerializer.Deserialize<List<ShelfItem>>(File.ReadAllText(_indexPath));
            if (list is not null)
            {
                foreach (var it in list)
                {
                    if (File.Exists(it.StoredPath) || Directory.Exists(it.StoredPath) || File.Exists(it.OriginalPath))
                        _items.Add(it);
                }
            }
        }
        catch { }
    }

    private void Save()
    {
        try
        {
            List<ShelfItem> copy;
            lock (_items) { copy = _items.ToList(); }
            File.WriteAllText(_indexPath, JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
