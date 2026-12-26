using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.UI.Dispatching;
using Pillora.Core;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Pillora.Services;

public sealed class CalendarEventItem
{
    public string Title { get; init; } = "";
    public DateTime StartLocal { get; init; }
    public DateTime EndLocal { get; init; }
    public string JoinUrl { get; init; } = "";
    public string Platform { get; init; } = "";

    public int MinutesAway => (int)Math.Ceiling((StartLocal - DateTime.Now).TotalMinutes);
    public bool IsLiveNow => DateTime.Now >= StartLocal && DateTime.Now <= EndLocal;
}

public sealed class MirroredAlert
{
    public string AppName { get; init; } = "";
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";
    public DateTime ReceivedAt { get; init; } = DateTime.Now;
}

/// <summary>
/// Today engine:
/// - Fetches & parses Google / Outlook / iCloud .ics feeds (cached locally)
/// - Extracts Google Meet, Zoom, Microsoft Teams, and Webex 1-click Join links
/// - Mirrors live Windows notifications via UserNotificationListener (graceful fallback if denied)
/// </summary>
public sealed class TodayService : IDisposable
{
    private readonly DispatcherQueue _dispatcher;
    private readonly SettingsService _settings;
    private readonly string _cachePath;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly DispatcherQueueTimer _refreshTimer;

    private static readonly Regex MeetingUrlRegex = new(
        @"https://(?:meet\.google\.com/[a-z0-9\-]+|[a-z0-9\-]*\.?zoom\.us/j/\S+|teams\.microsoft\.com/l/meetup-join/\S+|[a-z0-9\-]+\.webex\.com/\S+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public IReadOnlyList<CalendarEventItem> UpcomingEvents { get; private set; } = Array.Empty<CalendarEventItem>();
    public IReadOnlyList<MirroredAlert> RecentAlerts { get; private set; } = Array.Empty<MirroredAlert>();
    public string NotificationsStatus { get; private set; } = "Not checked";

    public CalendarEventItem? NextSoonMeeting =>
        UpcomingEvents.FirstOrDefault(e => e.IsLiveNow || (e.MinutesAway >= 0 && e.MinutesAway <= 30));

    public event Action? TodayChanged;

    public TodayService(DispatcherQueue dispatcher, SettingsService settings)
    {
        _dispatcher = dispatcher;
        _settings = settings;
        _cachePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Pillora", "calendar-cache.json");
        LoadCache();

        _refreshTimer = dispatcher.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMinutes(15);
        _refreshTimer.Tick += (_, _) => _ = RefreshAllAsync();
        _refreshTimer.Start();
    }

    public async Task RefreshAllAsync()
    {
        await RefreshCalendarsAsync();
        if (_settings.Current.MirrorNotifications) await RefreshNotificationsAsync();
    }

    public async Task RefreshCalendarsAsync()
    {
        var urls = _settings.Current.CalendarIcsUrls;
        if (urls.Count == 0)
        {
            _dispatcher.TryEnqueue(() => TodayChanged?.Invoke());
            return;
        }

        var events = new List<CalendarEventItem>();
        foreach (var src in urls)
        {
            try
            {
                string raw;
                if (File.Exists(src))
                    raw = await File.ReadAllTextAsync(src);
                else if (Uri.TryCreate(src, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http"))
                    raw = await _http.GetStringAsync(uri);
                else
                    continue;

                events.AddRange(ParseIcs(raw));
            }
            catch { }
        }

        var now = DateTime.Now;
        var filtered = events
            .Where(e => e.EndLocal >= now && e.StartLocal <= now.AddDays(2))
            .OrderBy(e => e.StartLocal)
            .Take(12)
            .ToList();

        SaveCache(filtered);
        _dispatcher.TryEnqueue(() =>
        {
            UpcomingEvents = filtered;
            TodayChanged?.Invoke();
        });
    }

    public async Task RefreshNotificationsAsync()
    {
        try
        {
            var listener = UserNotificationListener.Current;
            var access = await listener.RequestAccessAsync();
            if (access != UserNotificationListenerAccessStatus.Allowed)
            {
                _dispatcher.TryEnqueue(() =>
                {
                    NotificationsStatus = access == UserNotificationListenerAccessStatus.Denied
                        ? "Denied in Windows Settings"
                        : "Permission required (ms-settings:privacy-notifications)";
                    TodayChanged?.Invoke();
                });
                return;
            }

            var notifs = await listener.GetNotificationsAsync(NotificationKinds.Toast);
            var list = new List<MirroredAlert>();
            foreach (var n in notifs.OrderByDescending(x => x.CreationTime).Take(6))
            {
                var app = n.AppInfo?.DisplayInfo?.DisplayName ?? "Windows";
                var textElems = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements()?.ToList();
                var title = textElems?.FirstOrDefault()?.Text ?? "";
                var body = textElems?.Count > 1 ? string.Join(" ", textElems.Skip(1).Select(t => t.Text)) : "";
                if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(body)) continue;
                list.Add(new MirroredAlert
                {
                    AppName = app,
                    Title = title,
                    Body = body,
                    ReceivedAt = n.CreationTime.LocalDateTime
                });
            }

            _dispatcher.TryEnqueue(() =>
            {
                RecentAlerts = list;
                NotificationsStatus = "Live";
                TodayChanged?.Invoke();
            });
        }
        catch
        {
            _dispatcher.TryEnqueue(() =>
            {
                NotificationsStatus = "Requires notification access";
                TodayChanged?.Invoke();
            });
        }
    }

    public static void OpenJoinUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    private static List<CalendarEventItem> ParseIcs(string raw)
    {
        var list = new List<CalendarEventItem>();
        // Unfold RFC 5545 folded lines
        var unfolded = Regex.Replace(raw.Replace("\r\n", "\n"), @"\n[ \t]", "");
        var blocks = unfolded.Split("BEGIN:VEVENT", StringSplitOptions.RemoveEmptyEntries).Skip(1);

        foreach (var blk in blocks)
        {
            var endIdx = blk.IndexOf("END:VEVENT", StringComparison.Ordinal);
            var body = endIdx > 0 ? blk[..endIdx] : blk;

            string summary = "", desc = "", location = "", url = "";
            DateTime? start = null, end = null;

            foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                var keyPart = line[..colon];
                var val = UnescapeIcs(line[(colon + 1)..].Trim());
                var key = keyPart.Split(';')[0].ToUpperInvariant();

                switch (key)
                {
                    case "SUMMARY": summary = val; break;
                    case "DESCRIPTION": desc = val; break;
                    case "LOCATION": location = val; break;
                    case "URL": url = val; break;
                    case "DTSTART": start = ParseIcsDate(val); break;
                    case "DTEND": end = ParseIcsDate(val); break;
                }
            }

            if (string.IsNullOrWhiteSpace(summary) || !start.HasValue) continue;
            var join = FindMeetingUrl(url, location, desc);
            list.Add(new CalendarEventItem
            {
                Title = summary,
                StartLocal = start.Value,
                EndLocal = end ?? start.Value.AddHours(1),
                JoinUrl = join,
                Platform = DetectPlatform(join)
            });
        }
        return list;
    }

    private static string FindMeetingUrl(params string[] fields)
    {
        foreach (var f in fields)
        {
            if (string.IsNullOrWhiteSpace(f)) continue;
            var m = MeetingUrlRegex.Match(f);
            if (m.Success) return m.Value.TrimEnd(')', ']', '>', ',', ';');
        }
        return "";
    }

    private static string DetectPlatform(string url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        if (url.Contains("meet.google", StringComparison.OrdinalIgnoreCase)) return "Meet";
        if (url.Contains("zoom.us", StringComparison.OrdinalIgnoreCase)) return "Zoom";
        if (url.Contains("teams.microsoft", StringComparison.OrdinalIgnoreCase)) return "Teams";
        if (url.Contains("webex", StringComparison.OrdinalIgnoreCase)) return "Webex";
        return "Join";
    }

    private static DateTime? ParseIcsDate(string s)
    {
        string[] utcFormats = ["yyyyMMdd'T'HHmmss'Z'", "yyyyMMdd'T'HHmm'Z'"];
        if (DateTime.TryParseExact(s, utcFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc))
            return utc.ToLocalTime();

        string[] localFormats = ["yyyyMMdd'T'HHmmss", "yyyyMMdd"];
        if (DateTime.TryParseExact(s, localFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var local))
            return local;
        return null;
    }

    private static string UnescapeIcs(string v)
        => v.Replace("\\n", "\n").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath)) return;
            var items = JsonSerializer.Deserialize<List<CalendarEventItem>>(File.ReadAllText(_cachePath));
            if (items is not null) UpcomingEvents = items.Where(e => e.EndLocal >= DateTime.Now).ToList();
        }
        catch { }
    }

    private void SaveCache(List<CalendarEventItem> items)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            File.WriteAllText(_cachePath, JsonSerializer.Serialize(items));
        }
        catch { }
    }

    public void Dispose()
    {
        _refreshTimer.Stop();
        _http.Dispose();
    }
}
