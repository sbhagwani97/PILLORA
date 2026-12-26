using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using Microsoft.UI.Dispatching;
using Pillora.Core;

namespace Pillora.Services;

public enum UndoItemKind
{
    RenamedOrMoved,
    Trashed,
    ClosedApp
}

public sealed class UndoItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..10];
    public UndoItemKind Kind { get; init; }
    public string Title { get; init; } = "";
    public string OldPath { get; init; } = "";
    public string NewPath { get; init; } = "";
    public DateTime OccurredAt { get; init; } = DateTime.Now;
}

/// <summary>
/// Tracks recently moved/renamed personal files (Desktop/Documents/Downloads/Pictures),
/// recently trashed items from the Windows Recycle Bin ($I* metadata), and closed GUI apps.
/// Safe Put Back never overwrites an existing file at the destination.
/// </summary>
public sealed class UndoService : IDisposable
{
    private readonly DispatcherQueue _dispatcher;
    private readonly SettingsService _settings;
    private readonly PrivacyService _privacy;
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly List<UndoItem> _items = new();
    private readonly DispatcherQueueTimer _appScanTimer;
    private Dictionary<int, (string Name, string Exe)> _knownGuiApps = new();

    private static readonly string[] IgnoredExts = [".tmp", ".crdownload", ".part", ".partial", ".lock"];

    public IReadOnlyList<UndoItem> Items => _items;
    public event Action? UndoChanged;

    public UndoService(DispatcherQueue dispatcher, SettingsService settings, PrivacyService privacy)
    {
        _dispatcher = dispatcher;
        _settings = settings;
        _privacy = privacy;

        _appScanTimer = dispatcher.CreateTimer();
        _appScanTimer.Interval = TimeSpan.FromSeconds(5);
        _appScanTimer.Tick += (_, _) => ScanClosedGuiApps();
    }

    public void Start()
    {
        if (!_settings.Current.UndoEnabled) return;
        StartWatchers();
        _knownGuiApps = SnapshotGuiApps();
        _appScanTimer.Start();
        LoadRecycleBinRecent();
    }

    private void StartWatchers()
    {
        if (_watchers.Count > 0) return;
        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
        ];

        foreach (var dir in roots.Distinct().Where(Directory.Exists))
        {
            try
            {
                var w = new FileSystemWatcher(dir)
                {
                    IncludeSubdirectories = false,
                    EnableRaisingEvents = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                };
                w.Renamed += (_, e) => OnRenamed(e.OldFullPath, e.FullPath);
                _watchers.Add(w);
            }
            catch { }
        }
    }

    private void OnRenamed(string oldPath, string newPath)
    {
        if (!_settings.Current.UndoEnabled || _privacy.IsShieldActive) return;
        if (!IsPersonalFile(oldPath) || !IsPersonalFile(newPath)) return;

        Push(new UndoItem
        {
            Kind = UndoItemKind.RenamedOrMoved,
            Title = $"{Path.GetFileName(oldPath)} → {Path.GetFileName(newPath)}",
            OldPath = oldPath,
            NewPath = newPath
        });
    }

    private void ScanClosedGuiApps()
    {
        if (!_settings.Current.UndoEnabled || _privacy.IsShieldActive) return;
        var current = SnapshotGuiApps();
        foreach (var (pid, info) in _knownGuiApps)
        {
            if (!current.ContainsKey(pid) && !string.IsNullOrEmpty(info.Exe))
            {
                Push(new UndoItem
                {
                    Kind = UndoItemKind.ClosedApp,
                    Title = info.Name,
                    OldPath = info.Exe
                });
            }
        }
        _knownGuiApps = current;
    }

    private static Dictionary<int, (string Name, string Exe)> SnapshotGuiApps()
    {
        var map = new Dictionary<int, (string, string)>();
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (p.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(p.MainWindowTitle)) continue;
                    var exe = p.MainModule?.FileName ?? "";
                    if (string.IsNullOrEmpty(exe) || exe.Contains("Pillora", StringComparison.OrdinalIgnoreCase)) continue;
                    map[p.Id] = (p.ProcessName, exe);
                }
                catch { }
            }
        }
        catch { }
        return map;
    }

    public void LoadRecycleBinRecent()
    {
        try
        {
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            if (string.IsNullOrEmpty(sid)) return;
            var root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var binDir = Path.Combine(root, "$Recycle.Bin", sid);
            if (!Directory.Exists(binDir)) return;

            var cutoff = DateTime.Now.AddDays(-Math.Max(1, _settings.Current.UndoRetentionDays));
            foreach (var iFile in Directory.GetFiles(binDir, "$I*").OrderByDescending(File.GetLastWriteTime).Take(8))
            {
                var wt = File.GetLastWriteTime(iFile);
                if (wt < cutoff) continue;
                var origPath = ParseRecycleBinIFile(iFile);
                var rFile = iFile.Replace("\\$I", "\\$R");
                if (!string.IsNullOrEmpty(origPath) && (File.Exists(rFile) || Directory.Exists(rFile)) && IsPersonalFile(origPath))
                {
                    lock (_items)
                    {
                        if (_items.Any(x => x.NewPath == rFile)) continue;
                        _items.Add(new UndoItem
                        {
                            Kind = UndoItemKind.Trashed,
                            Title = Path.GetFileName(origPath),
                            OldPath = origPath,
                            NewPath = rFile,
                            OccurredAt = wt
                        });
                    }
                }
            }
        }
        catch { }
    }

    private static string ParseRecycleBinIFile(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length < 28) return "";
            long version = BitConverter.ToInt64(bytes, 0);
            int offset = version == 2 ? 28 : 24;
            if (bytes.Length <= offset) return "";
            return Encoding.Unicode.GetString(bytes, offset, bytes.Length - offset).TrimEnd('\0');
        }
        catch { return ""; }
    }

    public bool Restore(UndoItem item, out string message)
    {
        try
        {
            if (item.Kind == UndoItemKind.ClosedApp)
            {
                if (!File.Exists(item.OldPath)) { message = "App not found"; return false; }
                Process.Start(new ProcessStartInfo(item.OldPath) { UseShellExecute = true });
                Remove(item.Id);
                message = $"Reopened {item.Title}";
                return true;
            }

            // Safe non-overwriting Put Back
            if (File.Exists(item.OldPath) || Directory.Exists(item.OldPath))
            {
                message = "A file already exists at the original path";
                return false;
            }
            var parent = Path.GetDirectoryName(item.OldPath);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

            if (File.Exists(item.NewPath))
            {
                File.Move(item.NewPath, item.OldPath);
                Remove(item.Id);
                message = "Put back safely";
                return true;
            }
            if (Directory.Exists(item.NewPath))
            {
                Directory.Move(item.NewPath, item.OldPath);
                Remove(item.Id);
                message = "Folder put back safely";
                return true;
            }
            message = "Original item no longer exists";
            return false;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }

    private void Push(UndoItem item)
    {
        lock (_items)
        {
            _items.Insert(0, item);
            if (_items.Count > 25) _items.RemoveAt(_items.Count - 1);
        }
        _dispatcher.TryEnqueue(() => UndoChanged?.Invoke());
    }

    private void Remove(string id)
    {
        lock (_items) { _items.RemoveAll(x => x.Id == id); }
        _dispatcher.TryEnqueue(() => UndoChanged?.Invoke());
    }

    private static bool IsPersonalFile(string path)
    {
        var name = Path.GetFileName(path);
        if (string.IsNullOrEmpty(name) || name.StartsWith('.')) return false;
        if (path.Contains("node_modules", StringComparison.OrdinalIgnoreCase)) return false;
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return !IgnoredExts.Contains(ext);
    }

    public void Dispose()
    {
        _appScanTimer.Stop();
        foreach (var w in _watchers) { try { w.Dispose(); } catch { } }
        _watchers.Clear();
    }
}
