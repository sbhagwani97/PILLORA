using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Dispatching;
using Pillora.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Credentials.UI;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Pillora.Services;

public enum ClipKind
{
    Text,
    Link,
    Color,
    Image,
    File
}

public sealed class ClipEntry
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..10];
    public ClipKind Kind { get; init; }
    public string Text { get; init; } = "";
    public string ImagePath { get; init; } = "";
    public string OcrText { get; set; } = "";
    public string SourceApp { get; init; } = "";
    public bool Pinned { get; set; }
    public DateTime CopiedAt { get; init; } = DateTime.Now;
}

/// <summary>
/// Event-driven clipboard history using AddClipboardFormatListener (WM_CLIPBOARDUPDATE — zero polling!).
/// Skips concealed/password-manager items, runs on-device Windows.Media.Ocr on copied images,
/// supports Windows Hello verification, and pastes back cleanly with SendInput(Ctrl+V).
/// </summary>
public sealed class ClipboardService : IDisposable
{
    private readonly DispatcherQueue _dispatcher;
    private readonly SettingsService _settings;
    private readonly PrivacyService _privacy;
    private readonly string _dir;
    private readonly string _imgDir;
    private readonly string _indexPath;
    private readonly List<ClipEntry> _entries = new();
    private IntPtr _hwnd;
    private bool _listening;
    private bool _ignoreNextUpdate;
    private string _lastSignature = "";

    private static readonly Regex HexColorRegex = new(@"^#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", RegexOptions.Compiled);

    public IReadOnlyList<ClipEntry> Entries => _entries;
    public event Action? HistoryChanged;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterClipboardFormatW(string lpszFormat);

    [DllImport("user32.dll")]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public INPUTUNION u; }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    private uint _fmtExcludeMonitor;
    private uint _fmtCanIncludeHistory;

    public ClipboardService(DispatcherQueue dispatcher, SettingsService settings, PrivacyService privacy)
    {
        _dispatcher = dispatcher;
        _settings = settings;
        _privacy = privacy;
        _dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pillora", "Clipboard");
        _imgDir = Path.Combine(_dir, "Images");
        _indexPath = Path.Combine(_dir, "history.json");
        Directory.CreateDirectory(_imgDir);
        _fmtExcludeMonitor = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
        _fmtCanIncludeHistory = RegisterClipboardFormatW("CanIncludeInClipboardHistory");
        Load();
        PruneExpired();
    }

    public void Attach(IntPtr hwnd)
    {
        _hwnd = hwnd;
        if (AddClipboardFormatListener(_hwnd)) _listening = true;
    }

    public void HandleClipboardUpdate()
    {
        if (!_settings.Current.ClipboardEnabled || _privacy.IsShieldActive) return;
        if (_ignoreNextUpdate) { _ignoreNextUpdate = false; return; }

        // Respect password managers & concealed clipboard formats
        if ((_fmtExcludeMonitor != 0 && IsClipboardFormatAvailable(_fmtExcludeMonitor))) return;

        string sourceApp = GetActiveAppName();
        _ = CaptureAsync(sourceApp);
    }

    private async Task CaptureAsync(string sourceApp)
    {
        try
        {
            var data = Clipboard.GetContent();
            if (data is null) return;

            if (data.Contains(StandardDataFormats.StorageItems))
            {
                var items = await data.GetStorageItemsAsync();
                var paths = items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
                if (paths.Count > 0)
                {
                    var text = string.Join("\n", paths);
                    AddEntry(new ClipEntry { Kind = ClipKind.File, Text = text, SourceApp = sourceApp });
                    return;
                }
            }

            if (data.Contains(StandardDataFormats.Text))
            {
                var text = (await data.GetTextAsync())?.Trim() ?? "";
                if (string.IsNullOrEmpty(text) || text.Length > 100_000) return;

                var kind = ClipKind.Text;
                if (HexColorRegex.IsMatch(text)) kind = ClipKind.Color;
                else if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https") && !text.Contains(' '))
                    kind = ClipKind.Link;

                AddEntry(new ClipEntry { Kind = kind, Text = text, SourceApp = sourceApp });
                return;
            }

            if (data.Contains(StandardDataFormats.Bitmap))
            {
                var bmpRef = await data.GetBitmapAsync();
                using var stream = await bmpRef.OpenReadAsync();
                if (stream.Size == 0) return;

                var decoder = await BitmapDecoder.CreateAsync(stream);
                using var softBmp = await decoder.GetSoftwareBitmapAsync();

                var id = Guid.NewGuid().ToString("N")[..10];
                var outPath = Path.Combine(_imgDir, $"{id}.png");
                using (var fs = File.Create(outPath))
                using (var ras = fs.AsRandomAccessStream())
                {
                    var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, ras);
                    enc.SetSoftwareBitmap(softBmp);
                    await enc.FlushAsync();
                }

                string ocrText = "";
                if (_settings.Current.ClipboardOcrEnabled)
                {
                    ocrText = await RunOcrAsync(softBmp);
                }

                AddEntry(new ClipEntry
                {
                    Id = id,
                    Kind = ClipKind.Image,
                    Text = string.IsNullOrWhiteSpace(ocrText) ? $"Image ({softBmp.PixelWidth}×{softBmp.PixelHeight})" : ocrText.Split('\n')[0].Trim(),
                    ImagePath = outPath,
                    OcrText = ocrText,
                    SourceApp = sourceApp
                });
            }
        }
        catch { }
    }

    private static async Task<string> RunOcrAsync(SoftwareBitmap bitmap)
    {
        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine is null) return "";
            var converted = bitmap.BitmapPixelFormat == BitmapPixelFormat.Bgra8
                ? bitmap
                : SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            var result = await engine.RecognizeAsync(converted);
            return result?.Text?.Trim() ?? "";
        }
        catch { return ""; }
    }

    private void AddEntry(ClipEntry entry)
    {
        var sig = $"{entry.Kind}|{entry.Text}";
        if (entry.Kind != ClipKind.Image && sig == _lastSignature) return;
        _lastSignature = sig;

        lock (_entries)
        {
            // Remove duplicate non-pinned text/link/color
            if (entry.Kind != ClipKind.Image)
            {
                _entries.RemoveAll(e => !e.Pinned && e.Kind == entry.Kind && e.Text == entry.Text);
            }
            _entries.Insert(0, entry);
            // Cap non-pinned items
            while (_entries.Count(e => !e.Pinned) > 120)
            {
                var idx = _entries.FindLastIndex(e => !e.Pinned);
                if (idx >= 0) RemoveFiles(_entries[idx]);
                if (idx >= 0) _entries.RemoveAt(idx);
                else break;
            }
        }
        Save();
        _dispatcher.TryEnqueue(() => HistoryChanged?.Invoke());
    }

    public void TogglePin(string id)
    {
        lock (_entries)
        {
            var e = _entries.FirstOrDefault(x => x.Id == id);
            if (e is not null) e.Pinned = !e.Pinned;
            _entries.Sort((a, b) =>
            {
                int pc = b.Pinned.CompareTo(a.Pinned);
                return pc != 0 ? pc : b.CopiedAt.CompareTo(a.CopiedAt);
            });
        }
        Save();
        HistoryChanged?.Invoke();
    }

    public void Delete(string id)
    {
        lock (_entries)
        {
            var e = _entries.FirstOrDefault(x => x.Id == id);
            if (e is not null)
            {
                RemoveFiles(e);
                _entries.Remove(e);
            }
        }
        Save();
        HistoryChanged?.Invoke();
    }

    public void ClearUnpinned()
    {
        lock (_entries)
        {
            foreach (var e in _entries.Where(x => !x.Pinned)) RemoveFiles(e);
            _entries.RemoveAll(x => !x.Pinned);
        }
        Save();
        HistoryChanged?.Invoke();
    }

    public async Task CopyAndPasteAsync(ClipEntry entry, bool sendCtrlV = true)
    {
        _ignoreNextUpdate = true;
        var pkg = new DataPackage();
        if (entry.Kind == ClipKind.Image && File.Exists(entry.ImagePath))
        {
            var file = await StorageFile.GetFileFromPathAsync(entry.ImagePath);
            pkg.SetBitmap(RandomAccessStreamReference.CreateFromFile(file));
        }
        else if (entry.Kind == ClipKind.File)
        {
            var list = new List<IStorageItem>();
            foreach (var line in entry.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (File.Exists(line)) list.Add(await StorageFile.GetFileFromPathAsync(line));
            }
            if (list.Count > 0) pkg.SetStorageItems(list);
            else pkg.SetText(entry.Text);
        }
        else
        {
            pkg.SetText(entry.Text);
        }
        Clipboard.SetContent(pkg);
        Clipboard.Flush();

        if (sendCtrlV)
        {
            await Task.Delay(140);
            SendCtrlV();
        }
    }

    public static async Task<bool> VerifyWindowsHelloAsync(string message)
    {
        try
        {
            var avail = await UserConsentVerifier.CheckAvailabilityAsync();
            if (avail != UserConsentVerifierAvailability.Available) return true; // Don't lock user out if Hello isn't configured
            var result = await UserConsentVerifier.RequestVerificationAsync(message);
            return result == UserConsentVerificationResult.Verified;
        }
        catch { return true; }
    }

    private static void SendCtrlV()
    {
        const uint INPUT_KEYBOARD = 1;
        const uint KEYEVENTF_KEYUP = 0x0002;
        const ushort VK_CONTROL = 0x11;
        const ushort VK_V = 0x56;

        INPUT[] inputs =
        [
            new INPUT { type = INPUT_KEYBOARD, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = VK_CONTROL } } },
            new INPUT { type = INPUT_KEYBOARD, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = VK_V } } },
            new INPUT { type = INPUT_KEYBOARD, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = VK_V, dwFlags = KEYEVENTF_KEYUP } } },
            new INPUT { type = INPUT_KEYBOARD, u = new INPUTUNION { ki = new KEYBDINPUT { wVk = VK_CONTROL, dwFlags = KEYEVENTF_KEYUP } } }
        ];
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static string GetActiveAppName()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return "";
            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return "";
            using var p = System.Diagnostics.Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch { return ""; }
    }

    private void PruneExpired()
    {
        int days = Math.Clamp(_settings.Current.ClipboardRetentionDays, 1, 30);
        var cutoff = DateTime.Now.AddDays(-days);
        lock (_entries)
        {
            foreach (var e in _entries.Where(x => !x.Pinned && x.CopiedAt < cutoff)) RemoveFiles(e);
            _entries.RemoveAll(x => !x.Pinned && x.CopiedAt < cutoff);
        }
        Save();
    }

    private static void RemoveFiles(ClipEntry e)
    {
        try
        {
            if (!string.IsNullOrEmpty(e.ImagePath) && File.Exists(e.ImagePath))
                File.Delete(e.ImagePath);
        }
        catch { }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_indexPath)) return;
            var list = JsonSerializer.Deserialize<List<ClipEntry>>(File.ReadAllText(_indexPath));
            if (list is not null) _entries.AddRange(list);
        }
        catch { }
    }

    private void Save()
    {
        try
        {
            List<ClipEntry> copy;
            lock (_entries) { copy = _entries.ToList(); }
            File.WriteAllText(_indexPath, JsonSerializer.Serialize(copy, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public void Dispose()
    {
        if (_listening && _hwnd != IntPtr.Zero)
        {
            RemoveClipboardFormatListener(_hwnd);
            _listening = false;
        }
    }
}
