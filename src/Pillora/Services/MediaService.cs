using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Windows.UI;

namespace Pillora.Services;

public sealed class MediaSessionSnapshot
{
    public string SessionId { get; init; } = "";
    public string AppName { get; init; } = "Media";
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public bool IsPlaying { get; init; }
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    public BitmapImage? Artwork { get; init; }
    public Color AccentColor { get; init; } = Color.FromArgb(255, 255, 107, 87);
}

public sealed class MediaService : IDisposable
{
    private readonly DispatcherQueue _dispatcher;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private readonly List<GlobalSystemMediaTransportControlsSession> _subscribed = new();
    private string? _lastArtKey;
    private BitmapImage? _cachedArtwork;
    private Color _cachedAccent = Color.FromArgb(255, 255, 107, 87);
    private bool _disposed;

    public IReadOnlyList<MediaSessionSnapshot> Sessions { get; private set; } = Array.Empty<MediaSessionSnapshot>();
    public MediaSessionSnapshot? ActiveSession => Sessions.FirstOrDefault(s => s.IsPlaying) ?? Sessions.FirstOrDefault();

    public event Action? MediaChanged;

    public MediaService(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
    }

    public async Task InitializeAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += Manager_SessionsChanged;
            _manager.CurrentSessionChanged += Manager_CurrentSessionChanged;
            ResubscribeSessions();
            await RefreshAsync();
        }
        catch
        {
            // GSMTC unavailable in restricted sessions
        }
    }

    private void Manager_SessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        if (_disposed) return;
        ResubscribeSessions();
        _ = RefreshAsync();
    }

    private void Manager_CurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        if (_disposed) return;
        _ = RefreshAsync();
    }

    private void ResubscribeSessions()
    {
        foreach (var s in _subscribed)
        {
            try
            {
                s.MediaPropertiesChanged -= Session_Changed;
                s.PlaybackInfoChanged -= Session_Changed;
                s.TimelinePropertiesChanged -= Session_TimelineChanged;
            }
            catch { }
        }
        _subscribed.Clear();

        if (_manager is null) return;
        try
        {
            foreach (var s in _manager.GetSessions())
            {
                s.MediaPropertiesChanged += Session_Changed;
                s.PlaybackInfoChanged += Session_Changed;
                s.TimelinePropertiesChanged += Session_TimelineChanged;
                _subscribed.Add(s);
            }
        }
        catch { }
    }

    private void Session_Changed(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        if (_disposed) return;
        _ = RefreshAsync();
    }

    private void Session_TimelineChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
    {
        if (_disposed) return;
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (_manager is null || _disposed) return;

        IReadOnlyList<GlobalSystemMediaTransportControlsSession> rawSessions;
        try
        {
            rawSessions = _manager.GetSessions();
        }
        catch
        {
            return;
        }

        var currentId = _manager.GetCurrentSession()?.SourceAppUserModelId;
        var list = new List<MediaSessionSnapshot>();

        foreach (var session in rawSessions)
        {
            try
            {
                var info = session.GetPlaybackInfo();
                var timeline = session.GetTimelineProperties();
                var props = await session.TryGetMediaPropertiesAsync();
                if (props is null) continue;

                var title = (props.Title ?? "").Trim();
                if (string.IsNullOrEmpty(title)) continue;

                bool isPlaying = info?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                string appName = FriendlyAppName(session.SourceAppUserModelId);
                var artKey = $"{session.SourceAppUserModelId}|{title}|{props.Artist}";

                BitmapImage? artwork = null;
                Color accent = _cachedAccent;

                // Extract artwork only for the top/active session to stay near 0% CPU
                bool shouldDecodeArt = list.Count == 0 || isPlaying || session.SourceAppUserModelId == currentId;
                if (shouldDecodeArt && props.Thumbnail is not null)
                {
                    if (_lastArtKey == artKey && _cachedArtwork is not null)
                    {
                        artwork = _cachedArtwork;
                        accent = _cachedAccent;
                    }
                    else
                    {
                        var decoded = await DecodeArtworkAndAccentAsync(props.Thumbnail);
                        if (decoded.HasValue)
                        {
                            artwork = decoded.Value.Image;
                            accent = decoded.Value.Accent;
                            _lastArtKey = artKey;
                            _cachedArtwork = artwork;
                            _cachedAccent = accent;
                        }
                    }
                }

                list.Add(new MediaSessionSnapshot
                {
                    SessionId = session.SourceAppUserModelId,
                    AppName = appName,
                    Title = title,
                    Artist = (props.Artist ?? "").Trim(),
                    Album = (props.AlbumTitle ?? "").Trim(),
                    IsPlaying = isPlaying,
                    Position = timeline?.Position ?? TimeSpan.Zero,
                    Duration = (timeline is not null && timeline.EndTime > timeline.StartTime)
                        ? timeline.EndTime - timeline.StartTime
                        : TimeSpan.Zero,
                    Artwork = artwork,
                    AccentColor = accent
                });
            }
            catch
            {
                // Skip session if it closed mid-read
            }
        }

        // Order: Playing first, then current session
        list = list
            .OrderByDescending(s => s.IsPlaying)
            .ThenByDescending(s => s.SessionId == currentId)
            .ToList();

        _dispatcher.TryEnqueue(() =>
        {
            if (_disposed) return;
            Sessions = list;
            MediaChanged?.Invoke();
        });
    }

    private async Task<(BitmapImage? Image, Color Accent)?> DecodeArtworkAndAccentAsync(IRandomAccessStreamReference thumbRef)
    {
        try
        {
            using var stream = await thumbRef.OpenReadAsync();
            if (stream.Size == 0) return null;

            var bytes = new byte[Math.Min(stream.Size, 2 * 1024 * 1024)];
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)bytes.Length);
            reader.ReadBytes(bytes);

            var accent = await ExtractDominantColorAsync(bytes);

            var tcs = new TaskCompletionSource<BitmapImage?>();
            _dispatcher.TryEnqueue(async () =>
            {
                try
                {
                    var img = new BitmapImage();
                    using var mem = new InMemoryRandomAccessStream();
                    using var dw = new DataWriter(mem);
                    dw.WriteBytes(bytes);
                    await dw.StoreAsync();
                    mem.Seek(0);
                    await img.SetSourceAsync(mem);
                    tcs.TrySetResult(img);
                }
                catch
                {
                    tcs.TrySetResult(null);
                }
            });
            var image = await tcs.Task;
            return (image, accent);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<Color> ExtractDominantColorAsync(byte[] imageBytes)
    {
        try
        {
            using var mem = new InMemoryRandomAccessStream();
            using (var dw = new DataWriter(mem))
            {
                dw.WriteBytes(imageBytes);
                await dw.StoreAsync();
            }
            mem.Seek(0);

            var decoder = await BitmapDecoder.CreateAsync(mem);
            var transform = new BitmapTransform { ScaledWidth = 16, ScaledHeight = 16 };
            var pixels = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Ignore,
                transform,
                ExifOrientationMode.IgnoreExifOrientation,
                ColorManagementMode.DoNotColorManage);

            var raw = pixels.DetachPixelData();
            double rSum = 0, gSum = 0, bSum = 0, weightSum = 0;

            for (int i = 0; i + 3 < raw.Length; i += 4)
            {
                double b = raw[i], g = raw[i + 1], r = raw[i + 2];
                double max = Math.Max(r, Math.Max(g, b));
                double min = Math.Min(r, Math.Min(g, b));
                double sat = max > 0 ? (max - min) / max : 0;
                double lum = (r + g + b) / 3.0;
                if (lum < 32 || lum > 235) continue;
                double w = 0.25 + sat * 2.5;
                rSum += r * w;
                gSum += g * w;
                bSum += b * w;
                weightSum += w;
            }

            if (weightSum < 0.01)
                return Color.FromArgb(255, 255, 107, 87);

            byte rr = (byte)Math.Clamp(rSum / weightSum, 55, 255);
            byte gg = (byte)Math.Clamp(gSum / weightSum, 55, 255);
            byte bb = (byte)Math.Clamp(bSum / weightSum, 55, 255);
            return Color.FromArgb(255, rr, gg, bb);
        }
        catch
        {
            return Color.FromArgb(255, 255, 107, 87);
        }
    }

    public async Task TogglePlayPauseAsync(string? sessionId = null)
    {
        var s = FindSession(sessionId);
        if (s is null) return;
        try { await s.TryTogglePlayPauseAsync(); } catch { }
        await RefreshAsync();
    }

    public async Task SkipNextAsync(string? sessionId = null)
    {
        var s = FindSession(sessionId);
        if (s is null) return;
        try { await s.TrySkipNextAsync(); } catch { }
        await Task.Delay(120);
        await RefreshAsync();
    }

    public async Task SkipPreviousAsync(string? sessionId = null)
    {
        var s = FindSession(sessionId);
        if (s is null) return;
        try { await s.TrySkipPreviousAsync(); } catch { }
        await Task.Delay(120);
        await RefreshAsync();
    }

    public async Task SeekAsync(TimeSpan position, string? sessionId = null)
    {
        var s = FindSession(sessionId);
        if (s is null) return;
        try { await s.TryChangePlaybackPositionAsync(position.Ticks); } catch { }
    }

    private GlobalSystemMediaTransportControlsSession? FindSession(string? sessionId)
    {
        if (_manager is null) return null;
        try
        {
            var all = _manager.GetSessions();
            if (!string.IsNullOrEmpty(sessionId))
            {
                var hit = all.FirstOrDefault(x => x.SourceAppUserModelId == sessionId);
                if (hit is not null) return hit;
            }
            return all.FirstOrDefault(x =>
                x.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                ?? _manager.GetCurrentSession()
                ?? all.FirstOrDefault();
        }
        catch { return null; }
    }

    private static string FriendlyAppName(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return "Media";
        var lower = aumid.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("msedge") || lower.Contains("edge")) return "Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("applemusic") || lower.Contains("itunes")) return "Apple Music";
        if (lower.Contains("vlc")) return "VLC";
        if (lower.Contains("tidal")) return "TIDAL";
        if (lower.Contains("zune") || lower.Contains("mediaplayer")) return "Media Player";
        var basePart = aumid.Split('!')[0].Split('.').LastOrDefault() ?? aumid;
        return basePart.Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var s in _subscribed)
        {
            try
            {
                s.MediaPropertiesChanged -= Session_Changed;
                s.PlaybackInfoChanged -= Session_Changed;
                s.TimelinePropertiesChanged -= Session_TimelineChanged;
            }
            catch { }
        }
        _subscribed.Clear();
        if (_manager is not null)
        {
            try
            {
                _manager.SessionsChanged -= Manager_SessionsChanged;
                _manager.CurrentSessionChanged -= Manager_CurrentSessionChanged;
            }
            catch { }
        }
    }
}
