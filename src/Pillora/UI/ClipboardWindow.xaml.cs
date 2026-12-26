using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Pillora.Core;
using Pillora.Services;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace Pillora.UI;

public sealed partial class ClipboardWindow : Window
{
    private readonly ClipboardService _clipboard;
    private readonly SettingsService _settings;
    private readonly SoundService _sound;
    private string _filter = "All";
    private bool _unlocked;

    public ClipboardWindow(ClipboardService clipboard, SettingsService settings, SoundService sound)
    {
        InitializeComponent();
        _clipboard = clipboard;
        _settings = settings;
        _sound = sound;

        var hwnd = WindowNative.GetWindowHandle(this);
        var appWin = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        appWin.Resize(new SizeInt32(720, 440));
        if (appWin.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = true;

        // Position near bottom center of primary display like Veylit's glass tray!
        var area = DisplayArea.GetFromWindowId(appWin.Id, DisplayAreaFallback.Primary).WorkArea;
        appWin.Move(new PointInt32(area.X + (area.Width - 720) / 2, area.Y + area.Height - 460));

        var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "pillora.ico");
        if (File.Exists(ico)) appWin.SetIcon(ico);

        _clipboard.HistoryChanged += () => DispatcherQueue.TryEnqueue(Render);
        _unlocked = !_settings.Current.ClipboardRequireHello;
        LockOverlay.Visibility = _unlocked ? Visibility.Collapsed : Visibility.Visible;
        Render();
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e)
    {
        bool ok = await ClipboardService.VerifyWindowsHelloAsync("Unlock PILLORA Clipboard History");
        if (ok)
        {
            _unlocked = true;
            LockOverlay.Visibility = Visibility.Collapsed;
            _sound.Play(PilloraSound.PrivacyOff);
            Render();
        }
    }

    private void Render()
    {
        if (!_unlocked) return;
        ItemsPanel.Children.Clear();
        var q = (SearchBox.Text ?? "").Trim();

        var filtered = _clipboard.Entries.Where(e =>
        {
            if (_filter != "All" && e.Kind.ToString() != _filter) return false;
            if (string.IsNullOrEmpty(q)) return true;
            return e.Text.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.OcrText.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.SourceApp.Contains(q, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        if (filtered.Count == 0)
        {
            ItemsPanel.Children.Add(new TextBlock
            {
                Text = "Nothing here yet — copy text, links, hex colors, files, or screenshots!",
                Opacity = 0.6,
                Margin = new Thickness(4, 24, 4, 24),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            return;
        }

        foreach (var entry in filtered)
        {
            var card = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 10, 12, 10),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(entry.Pinned ? Color.FromArgb(140, 56, 189, 248) : Color.FromArgb(28, 255, 255, 255)),
                Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255))
            };

            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = new StackPanel { Spacing = 4 };
            var meta = new TextBlock
            {
                Text = $"{(entry.Pinned ? "Pinned · " : "")}{entry.Kind} · {(string.IsNullOrEmpty(entry.SourceApp) ? "PC" : entry.SourceApp)} · {entry.CopiedAt:HH:mm}",
                FontSize = 11,
                Opacity = 0.62
            };
            left.Children.Add(meta);

            var contentRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (entry.Kind == ClipKind.Color && TryParseHex(entry.Text, out var col))
            {
                contentRow.Children.Add(new Border
                {
                    Width = 22, Height = 22, CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(col),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)),
                    BorderThickness = new Thickness(1)
                });
            }
            else if (entry.Kind == ClipKind.Image && File.Exists(entry.ImagePath))
            {
                try
                {
                    var img = new Image { Width = 54, Height = 36, Stretch = Stretch.UniformToFill };
                    img.Source = new BitmapImage(new Uri(entry.ImagePath));
                    contentRow.Children.Add(new Border { CornerRadius = new CornerRadius(6), Child = img });
                }
                catch { }
            }

            contentRow.Children.Add(new TextBlock
            {
                Text = entry.Text.Length > 180 ? entry.Text[..180] + "…" : entry.Text,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 2,
                VerticalAlignment = VerticalAlignment.Center
            });
            left.Children.Add(contentRow);

            if (entry.Kind == ClipKind.Image && !string.IsNullOrWhiteSpace(entry.OcrText))
            {
                left.Children.Add(new TextBlock
                {
                    Text = $"OCR: {(entry.OcrText.Length > 90 ? entry.OcrText[..90] + "…" : entry.OcrText)}",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromArgb(255, 125, 211, 252)),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }

            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            var pasteBtn = new Button { Content = "Paste", CornerRadius = new CornerRadius(999), Padding = new Thickness(12, 4, 12, 4), FontSize = 12 };
            pasteBtn.Click += async (_, _) =>
            {
                _sound.Play(PilloraSound.Tick);
                Close();
                await _clipboard.CopyAndPasteAsync(entry, sendCtrlV: true);
            };
            var pinBtn = new Button { Content = entry.Pinned ? "Unpin" : "Pin", CornerRadius = new CornerRadius(999), Padding = new Thickness(9, 4, 9, 4), FontSize = 11.5 };
            pinBtn.Click += (_, _) => { _sound.Play(PilloraSound.Tick); _clipboard.TogglePin(entry.Id); };
            var delBtn = new Button { Content = "✕", CornerRadius = new CornerRadius(999), Padding = new Thickness(8, 4, 8, 4), FontSize = 11.5 };
            delBtn.Click += (_, _) => { _sound.Play(PilloraSound.Tick); _clipboard.Delete(entry.Id); };
            actions.Children.Add(pasteBtn);
            actions.Children.Add(pinBtn);
            actions.Children.Add(delBtn);

            Grid.SetColumn(actions, 1);
            grid.Children.Add(actions);

            card.Child = grid;
            ItemsPanel.Children.Add(card);
        }
    }

    private static bool TryParseHex(string hex, out Color color)
    {
        color = Colors.Transparent;
        hex = hex.TrimStart('#');
        try
        {
            if (hex.Length == 3)
            {
                color = Color.FromArgb(255,
                    Convert.ToByte(new string(hex[0], 2), 16),
                    Convert.ToByte(new string(hex[1], 2), 16),
                    Convert.ToByte(new string(hex[2], 2), 16));
                return true;
            }
            if (hex.Length == 6)
            {
                color = Color.FromArgb(255,
                    Convert.ToByte(hex[0..2], 16),
                    Convert.ToByte(hex[2..4], 16),
                    Convert.ToByte(hex[4..6], 16));
                return true;
            }
        }
        catch { }
        return false;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Render();
    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string tag)
        {
            _filter = tag;
            _sound.Play(PilloraSound.Tick);
            Render();
        }
    }
    private void ClearUnpinned_Click(object sender, RoutedEventArgs e) { _clipboard.ClearUnpinned(); _sound.Play(PilloraSound.Collapse); }
    private void Hide_Click(object sender, RoutedEventArgs e) => Close();
}
