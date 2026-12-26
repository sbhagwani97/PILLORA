using System.Diagnostics;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Pillora.Core;
using Pillora.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using WinRT.Interop;

namespace Pillora.UI;

public sealed partial class NoteWindow : Window
{
    private readonly NotesService _notes;
    private readonly SettingsService _settings;
    private readonly SoundService _sound;
    private List<NoteDocument> _docs = new();
    private NoteDocument? _current;
    private bool _loading;

    public NoteWindow(NotesService notes, SettingsService settings, SoundService sound)
    {
        InitializeComponent();
        _notes = notes;
        _settings = settings;
        _sound = sound;

        var hwnd = WindowNative.GetWindowHandle(this);
        var appWin = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        appWin.Resize(new SizeInt32(660, 440));
        if (appWin.Presenter is OverlappedPresenter p) p.IsAlwaysOnTop = true;

        var ico = Path.Combine(AppContext.BaseDirectory, "Assets", "pillora.ico");
        if (File.Exists(ico)) appWin.SetIcon(ico);

        if (_settings.Current.NotesRequireHello) LockOverlay.Visibility = Visibility.Visible;
        ReloadList(selectFirst: true);
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e)
    {
        if (await ClipboardService.VerifyWindowsHelloAsync("Unlock PILLORA Floating Notes"))
        {
            LockOverlay.Visibility = Visibility.Collapsed;
            _sound.Play(PilloraSound.PrivacyOff);
        }
    }

    private void ReloadList(bool selectFirst)
    {
        _loading = true;
        _docs = _notes.ListNotes();
        NotesList.ItemsSource = _docs.Select(d => d.Title).ToList();
        if (selectFirst && _docs.Count > 0)
        {
            NotesList.SelectedIndex = 0;
            LoadDoc(_docs[0]);
        }
        _loading = false;
    }

    private void LoadDoc(NoteDocument doc)
    {
        _loading = true;
        _current = doc;
        NoteTitleText.Text = doc.Title;
        EditorBox.Text = doc.Content;
        CharCountText.Text = $"{doc.Content.Length} chars";
        _loading = false;
    }

    private void NotesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || NotesList.SelectedIndex < 0 || NotesList.SelectedIndex >= _docs.Count) return;
        LoadDoc(_docs[NotesList.SelectedIndex]);
    }

    private void EditorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _current is null) return;
        _current.Content = EditorBox.Text;
        _notes.SaveNote(_current);
        CharCountText.Text = $"{_current.Content.Length} chars";
        SaveStatusText.Text = $"Saved {DateTime.Now:HH:mm:ss} · Markdown";
    }

    private void NewNote_Click(object sender, RoutedEventArgs e)
    {
        var doc = _notes.CreateNote();
        _sound.Play(PilloraSound.Tick);
        ReloadList(selectFirst: true);
        LoadDoc(doc);
    }

    private void DeleteNote_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        _notes.DeleteNote(_current);
        _current = null;
        _sound.Play(PilloraSound.Collapse);
        ReloadList(selectFirst: true);
        if (_docs.Count == 0) EditorBox.Text = "";
    }

    private async void PasteImage_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        try
        {
            var data = Clipboard.GetContent();
            if (!data.Contains(StandardDataFormats.Bitmap)) return;
            var bmpRef = await data.GetBitmapAsync();
            using var stream = await bmpRef.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            using var soft = await decoder.GetSoftwareBitmapAsync();
            using var ms = new MemoryStream();
            using var ras = ms.AsRandomAccessStream();
            var enc = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, ras);
            enc.SetSoftwareBitmap(soft);
            await enc.FlushAsync();
            var rel = _notes.SavePastedImage(ms.ToArray());
            EditorBox.Text += $"\n![image]({rel})\n";
            _sound.Play(PilloraSound.DropReady);
        }
        catch { }
    }

    private void OpenVault_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(_notes.VaultFolder) { UseShellExecute = true }); } catch { }
    }
}
