using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Pillora.Core;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace Pillora.UI;

public sealed partial class TourWindow : Window
{
    private readonly SettingsService _settings;
    private readonly SoundService _sound;
    private int _index;

    private static readonly (string Tag, string Title, string Body, string Key, Color Bg)[] Slides =
    [
        ("Meet PILLORA", "Everything, one little pill.",
            "PILLORA floats quietly at the top of your Windows screen at ~0.03% idle CPU. Outside the pill, clicks pass straight through to your apps—and it auto-hides in full-screen games.",
            "Ctrl + Alt + Space  →  Expand / collapse", Color.FromArgb(65, 255, 107, 87)),
        ("Media & Focus", "Dual Player + deep work timer.",
            "Spotify, Chrome, Edge, and VLC show up natively with album art glow, live waveform, scrubbing, and audio output switching. Run 15/25/50m Focus sessions with keep-awake and gentle chimes.",
            "Ctrl + Alt + F  →  Start / pause Focus", Color.FromArgb(65, 52, 211, 153)),
        ("Shelf & Drop", "Drag any file up to hold or share.",
            "Dragging files over PILLORA holds them safely on your Shelf (never losing screenshots) or stages them in Drop to generate a zero-install QR link, scan LocalSend peers, or open Windows Nearby Share.",
            "pillora://drop?path=...  →  Instant Drop", Color.FromArgb(65, 56, 189, 248)),
        ("Companions", "Clipboard OCR + Floating Notes.",
            "Copy text, links, hex colors, files, or screenshots—built-in Windows OCR makes images searchable. Pop a floating Markdown note synced straight to your local or Obsidian folder, optionally locked with Windows Hello.",
            "Ctrl + Alt + V  Clipboard   |   Ctrl + Alt + N  Notes", Color.FromArgb(65, 167, 139, 250)),
        ("Devices, Today & Undo", "AirPods rings, meetings & Put Back.",
            "See Bluetooth & AirPods L/R/Case battery rings (BLE 0x004C), add any Google/Outlook .ics feed for 1-click meeting Join links, and reopen closed apps or safely Put Back trashed/renamed files.",
            "Ctrl + Alt + Z  →  Open Undo & Recents", Color.FromArgb(65, 251, 191, 36)),
        ("Privacy & Polish", "Invisible to Zoom, Teams & OBS.",
            "Flip Privacy Shield to hide PILLORA from screen capture via WDA_EXCLUDEFROMCAPTURE. Personalize themes (Pillora Pop, Obsidian Dock, Crystal), Living Light edges, and tactile sound effects inside Preferences.",
            "Ctrl + Alt + P  Shield   |   Ctrl + Alt + ,  Preferences", Color.FromArgb(65, 239, 68, 68))
    ];

    public TourWindow(SettingsService settings, SoundService sound)
    {
        InitializeComponent();
        _settings = settings;
        _sound = sound;

        var hwnd = WindowNative.GetWindowHandle(this);
        var appWin = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        appWin.Resize(new SizeInt32(580, 420));

        var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "pillora.ico");
        if (File.Exists(ico)) appWin.SetIcon(ico);

        Render();
    }

    private void Render()
    {
        var s = Slides[_index];
        StepCounter.Text = $"{_index + 1} / {Slides.Length}";
        SlideTag.Text = s.Tag;
        SlideTitle.Text = s.Title;
        SlideBody.Text = s.Body;
        SlideShortcut.Text = s.Key;
        BadgeBorder.Background = new SolidColorBrush(s.Bg);
        PrevBtn.IsEnabled = _index > 0;
        NextBtn.Content = _index == Slides.Length - 1 ? "Get Started" : "Next";
    }

    private void Prev_Click(object sender, RoutedEventArgs e)
    {
        if (_index > 0) { _index--; _sound.Play(PilloraSound.Tick); Render(); }
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_index < Slides.Length - 1)
        {
            _index++;
            _sound.Play(PilloraSound.Tick);
            Render();
        }
        else
        {
            _settings.Update(x => x.HasCompletedTour = true);
            _sound.Play(PilloraSound.FocusDone);
            Close();
        }
    }
}
