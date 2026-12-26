using Microsoft.UI.Xaml;
using Pillora.Core;
using Pillora.Services;
using Pillora.UI;

namespace Pillora;

public partial class App : Application
{
    public static SettingsService Settings { get; private set; } = null!;
    public static SoundService Sound { get; private set; } = null!;

    private PillWindow? _pillWindow;
    private PreferencesWindow? _prefsWindow;
    private ClipboardWindow? _clipboardWindow;
    private NoteWindow? _noteWindow;
    private TourWindow? _tourWindow;
    private ProtocolService? _protocol;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => LogError("XAML UnhandledException", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => LogError("AppDomain UnhandledException", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => LogError("UnobservedTaskException", e.Exception);
        Settings = new SettingsService();
        Sound = new SoundService(Settings);
    }

    private static void LogError(string kind, Exception? ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pillora");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"), $"[{DateTime.Now:O}] {kind}\n{ex}\n\n");
        }
        catch { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var cmdArgs = Environment.GetCommandLineArgs();
            var uriArg = cmdArgs.Skip(1).FirstOrDefault(a => a.StartsWith("pillora://", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(uriArg) && ProtocolService.TryForwardToRunningInstance(uriArg))
            {
                Exit();
                return;
            }

            ProtocolService.SetRegistered(Settings.Current.RegisterUrlProtocol);

            _pillWindow = new PillWindow(Settings, Sound);
            _pillWindow.OpenPreferencesRequested += OpenPreferences;
            _pillWindow.OpenClipboardRequested += OpenClipboard;
            _pillWindow.OpenNoteRequested += OpenNote;
            _pillWindow.OpenTourRequested += OpenTour;
            _pillWindow.QuitRequested += ExitApp;
            _pillWindow.Activate();

            _protocol = new ProtocolService();
            _protocol.DeepLinkReceived += uri => _pillWindow?.DispatcherQueue.TryEnqueue(() => HandleDeepLink(uri));
            _protocol.StartListening();

            if (!string.IsNullOrEmpty(uriArg))
            {
                HandleDeepLink(uriArg);
            }
        }
        catch (Exception ex)
        {
            LogError("OnLaunched", ex);
            throw;
        }
    }

    private void HandleDeepLink(string raw)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) return;
        var host = uri.Host.ToLowerInvariant();
        switch (host)
        {
            case "expand": _pillWindow?.OpenTab("media"); break;
            case "focus": _pillWindow?.OpenTab("focus"); break;
            case "today": _pillWindow?.OpenTab("today"); break;
            case "shelf": _pillWindow?.OpenTab("shelf"); break;
            case "undo": _pillWindow?.OpenTab("undo"); break;
            case "devices": _pillWindow?.OpenTab("devices"); break;
            case "privacy": _pillWindow?.TogglePrivacy(); break;
            case "clipboard": OpenClipboard(); break;
            case "note": OpenNote(); break;
            case "prefs": OpenPreferences(); break;
            case "tour": OpenTour(); break;
            case "light": _pillWindow?.FlashLivingLight(); break;
            case "soundlight": _pillWindow?.ToggleSoundSyncLight(); break;
            case "drop":
                var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
                var path = q["path"];
                if (!string.IsNullOrEmpty(path)) _pillWindow?.StageDropFile(path);
                else _pillWindow?.OpenTab("drop");
                break;
        }
    }

    public void OpenPreferences()
    {
        if (_prefsWindow is not null) { _prefsWindow.Activate(); return; }
        _prefsWindow = new PreferencesWindow(Settings, Sound, _pillWindow);
        _prefsWindow.Closed += (_, _) => _prefsWindow = null;
        _prefsWindow.Activate();
    }

    public void OpenClipboard()
    {
        if (_pillWindow is null) return;
        if (_clipboardWindow is not null) { _clipboardWindow.Activate(); return; }
        _clipboardWindow = new ClipboardWindow(_pillWindow.Clipboard, Settings, Sound);
        _clipboardWindow.Closed += (_, _) => _clipboardWindow = null;
        _clipboardWindow.Activate();
    }

    public void OpenNote()
    {
        if (_pillWindow is null) return;
        if (_noteWindow is not null) { _noteWindow.Activate(); return; }
        _noteWindow = new NoteWindow(_pillWindow.Notes, Settings, Sound);
        _noteWindow.Closed += (_, _) => _noteWindow = null;
        _noteWindow.Activate();
    }

    public void OpenTour()
    {
        if (_tourWindow is not null) { _tourWindow.Activate(); return; }
        _tourWindow = new TourWindow(Settings, Sound);
        _tourWindow.Closed += (_, _) => _tourWindow = null;
        _tourWindow.Activate();
    }

    public void ExitApp()
    {
        try { _protocol?.Dispose(); } catch { }
        try { _prefsWindow?.Close(); } catch { }
        try { _clipboardWindow?.Close(); } catch { }
        try { _noteWindow?.Close(); } catch { }
        try { _tourWindow?.Close(); } catch { }
        try { _pillWindow?.ShutdownCleanly(); } catch { }
        Exit();
    }
}
