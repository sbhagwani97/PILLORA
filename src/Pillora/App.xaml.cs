using Microsoft.UI.Xaml;
using Pillora.Core;
using Pillora.UI;

namespace Pillora;

public partial class App : Application
{
    public static SettingsService Settings { get; private set; } = null!;
    public static SoundService Sound { get; private set; } = null!;

    private PillWindow? _pillWindow;
    private PreferencesWindow? _prefsWindow;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            LogError("XAML UnhandledException", e.Exception);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            LogError("AppDomain UnhandledException", e.ExceptionObject as Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogError("UnobservedTaskException", e.Exception);
        };
        Settings = new SettingsService();
        Sound = new SoundService(Settings);
    }

    private static void LogError(string kind, Exception? ex)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pillora");
            Directory.CreateDirectory(dir);
            var text = $"[{DateTime.Now:O}] {kind}\n{ex}\n\n";
            File.AppendAllText(Path.Combine(dir, "crash.log"), text);
        }
        catch { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _pillWindow = new PillWindow(Settings, Sound);
            _pillWindow.OpenPreferencesRequested += OpenPreferences;
            _pillWindow.QuitRequested += ExitApp;
            _pillWindow.Activate();
        }
        catch (Exception ex)
        {
            LogError("OnLaunched", ex);
            throw;
        }
    }

    public void OpenPreferences()
    {
        if (_prefsWindow is not null)
        {
            _prefsWindow.Activate();
            return;
        }

        _prefsWindow = new PreferencesWindow(Settings, Sound, _pillWindow);
        _prefsWindow.Closed += (_, _) => _prefsWindow = null;
        _prefsWindow.Activate();
    }

    public void ExitApp()
    {
        try { _prefsWindow?.Close(); } catch { }
        try { _pillWindow?.ShutdownCleanly(); } catch { }
        Exit();
    }
}
