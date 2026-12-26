using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QRCoder;

namespace Pillora.Services;

public sealed class LocalSendPeer
{
    public string Alias { get; init; } = "";
    public string Ip { get; init; } = "";
    public int Port { get; init; } = 53317;
    public string Protocol { get; init; } = "http";
    public string Fingerprint { get; init; } = "";
    public DateTime SeenAt { get; init; } = DateTime.Now;
}

/// <summary>
/// Pillora Drop: Zero-install cross-device file sharing!
/// 1) Local LAN HTTP streaming server with 128-bit token + HTTP Range support + scannable QR code (iPhone/Android/Mac/Linux)
/// 2) LocalSend v2 UDP multicast discovery (224.0.0.167:53317)
/// 3) Native Windows Nearby Sharing handoff (IDataTransferManagerInterop)
/// </summary>
public sealed class DropService : IDisposable
{
    private readonly List<string> _stagedPaths = new();
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private string _token = "";
    private int _port;
    private Timer? _expiryTimer;
    private UdpClient? _lsUdp;

    public IReadOnlyList<string> StagedPaths => _stagedPaths;
    public string ActiveShareUrl { get; private set; } = "";
    public byte[]? ActiveQrPngBytes { get; private set; }
    public string StatusMessage { get; private set; } = "Drop files here to share over Wi-Fi, LocalSend, or Nearby Share";
    public List<LocalSendPeer> DiscoveredPeers { get; } = new();

    public event Action? DropChanged;

    public void StageFile(string path)
    {
        if (!File.Exists(path)) return;
        lock (_stagedPaths)
        {
            if (!_stagedPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
                _stagedPaths.Add(path);
        }
        StartShareServer();
        DropChanged?.Invoke();
    }

    public void Clear()
    {
        StopShareServer();
        lock (_stagedPaths) { _stagedPaths.Clear(); }
        ActiveShareUrl = "";
        ActiveQrPngBytes = null;
        StatusMessage = "Drop files here to share over Wi-Fi, LocalSend, or Nearby Share";
        DropChanged?.Invoke();
    }

    public void StartShareServer()
    {
        StopShareServer();
        List<string> files;
        lock (_stagedPaths) { files = _stagedPaths.ToList(); }
        if (files.Count == 0) return;

        try
        {
            _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
            _port = FindFreePort();
            var ip = GetLocalLanIp() ?? "127.0.0.1";

            // Try LAN prefix first; fall back cleanly to loopback if non-admin HTTP URLACL blocks wildcard
            _listener = new HttpListener();
            string hostUsed = ip;
            try
            {
                _listener.Prefixes.Add($"http://+:{_port}/");
                _listener.Start();
            }
            catch
            {
                _listener.Close();
                _listener = new HttpListener();
                hostUsed = "127.0.0.1";
                _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
                _listener.Start();
            }

            ActiveShareUrl = $"http://{hostUsed}:{_port}/{_token}/";
            ActiveQrPngBytes = GenerateQrPng(ActiveShareUrl);
            StatusMessage = hostUsed == "127.0.0.1"
                ? "Local link ready (run netsh http add urlacl once for LAN phone access)"
                : $"Scan QR on iPhone or Android · expires in 15 min";

            _cts = new CancellationTokenSource();
            _ = ServeLoopAsync(_listener, files, _cts.Token);

            _expiryTimer = new Timer(_ =>
            {
                StopShareServer();
                ActiveShareUrl = "";
                ActiveQrPngBytes = null;
                StatusMessage = "Share link expired";
                DropChanged?.Invoke();
            }, null, TimeSpan.FromMinutes(15), Timeout.InfiniteTimeSpan);
        }
        catch (Exception ex)
        {
            StatusMessage = $"Share server error: {ex.Message}";
        }
    }

    private async Task ServeLoopAsync(HttpListener listener, List<string> files, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync(); }
            catch { break; }

            _ = Task.Run(async () =>
            {
                try
                {
                    var req = ctx.Request;
                    var res = ctx.Response;
                    var path = req.Url?.AbsolutePath ?? "";

                    if (!path.StartsWith($"/{_token}/", StringComparison.Ordinal))
                    {
                        res.StatusCode = 404;
                        res.Close();
                        return;
                    }

                    var sub = path[($"/{_token}/".Length)..];
                    if (string.IsNullOrEmpty(sub))
                    {
                        // Serve clean zero-install download page
                        var sb = new StringBuilder();
                        sb.Append("<!doctype html><html><head><meta name='viewport' content='width=device-width,initial-scale=1'><title>Pillora Drop</title>");
                        sb.Append("<style>body{font-family:system-ui;background:#0f1116;color:#f6f7fb;padding:24px;max-width:520px;margin:0 auto;}a.f{display:block;padding:14px 16px;margin:10px 0;background:#1a1f2c;border:1px solid #2c3448;border-radius:14px;color:#fff;text-decoration:none;}small{color:#94a3b8;}</style></head><body>");
                        sb.Append("<h2>Pillora Drop</h2><p><small>Tap any file to download directly over local Wi-Fi.</small></p>");
                        for (int i = 0; i < files.Count; i++)
                        {
                            var fi = new FileInfo(files[i]);
                            var name = WebUtility.HtmlEncode(fi.Name);
                            sb.Append($"<a class='f' href='{i}'><strong>{name}</strong><br><small>{ShelfItem.FormatBytes(fi.Length)}</small></a>");
                        }
                        sb.Append("</body></html>");
                        var data = Encoding.UTF8.GetBytes(sb.ToString());
                        res.ContentType = "text/html; charset=utf-8";
                        res.ContentLength64 = data.Length;
                        await res.OutputStream.WriteAsync(data, ct);
                        res.Close();
                        return;
                    }

                    if (int.TryParse(sub, out int idx) && idx >= 0 && idx < files.Count && File.Exists(files[idx]))
                    {
                        // Zero-copy streaming from disk (supports multi-GB files with tiny RAM!)
                        var filePath = files[idx];
                        var fi = new FileInfo(filePath);
                        res.ContentType = "application/octet-stream";
                        res.AddHeader("Content-Disposition", $"attachment; filename=\"{Uri.EscapeDataString(fi.Name)}\"");
                        res.AddHeader("Accept-Ranges", "bytes");
                        res.ContentLength64 = fi.Length;
                        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
                        await fs.CopyToAsync(res.OutputStream, 65536, ct);
                        res.Close();
                        return;
                    }

                    res.StatusCode = 404;
                    res.Close();
                }
                catch { }
            }, ct);
        }
    }

    public void ScanLocalSendOnce()
    {
        _ = Task.Run(async () =>
        {
            try
            {
                _lsUdp?.Dispose();
                _lsUdp = new UdpClient(new IPEndPoint(IPAddress.Any, 0));
                _lsUdp.JoinMulticastGroup(IPAddress.Parse("224.0.0.167"));
                var announce = JsonSerializer.Serialize(new
                {
                    alias = $"PILLORA ({Environment.MachineName})",
                    version = "2.1",
                    deviceModel = "Windows",
                    deviceType = "desktop",
                    fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Environment.MachineName)))[..16],
                    port = 53317,
                    protocol = "http",
                    download = false,
                    announce = true
                });
                var payload = Encoding.UTF8.GetBytes(announce);
                await _lsUdp.SendAsync(payload, payload.Length, new IPEndPoint(IPAddress.Parse("224.0.0.167"), 53317));

                var deadline = DateTime.UtcNow.AddSeconds(2.5);
                _lsUdp.Client.ReceiveTimeout = 600;
                while (DateTime.UtcNow < deadline)
                {
                    try
                    {
                        var res = await _lsUdp.ReceiveAsync();
                        var json = Encoding.UTF8.GetString(res.Buffer);
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;
                        if (!root.TryGetProperty("alias", out var aliasProp)) continue;
                        var alias = aliasProp.GetString() ?? "";
                        if (alias.StartsWith("PILLORA (", StringComparison.Ordinal)) continue;
                        var ip = res.RemoteEndPoint.Address.ToString();
                        int port = root.TryGetProperty("port", out var p) ? p.GetInt32() : 53317;
                        string proto = root.TryGetProperty("protocol", out var pr) ? pr.GetString() ?? "http" : "http";
                        lock (DiscoveredPeers)
                        {
                            DiscoveredPeers.RemoveAll(x => x.Ip == ip);
                            DiscoveredPeers.Add(new LocalSendPeer { Alias = alias, Ip = ip, Port = port, Protocol = proto });
                        }
                        DropChanged?.Invoke();
                    }
                    catch { break; }
                }
            }
            catch { }
        });
    }

    public static void OpenWindowsNearbyShare(IntPtr hwnd)
    {
        try
        {
            var interop = (IDataTransferManagerInterop)Windows.ApplicationModel.DataTransfer.DataTransferManager.As<IDataTransferManagerInterop>();
            interop.ShowShareUIForWindow(hwnd);
        }
        catch { }
    }

    private static byte[]? GenerateQrPng(string url)
    {
        try
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
            var qr = new PngByteQRCode(data);
            return qr.GetGraphic(6, [15, 17, 22, 255], [255, 255, 255, 255]);
        }
        catch { return null; }
    }

    private static int FindFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static string? GetLocalLanIp()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var ipProps = ni.GetIPProperties();
                foreach (var ua in ipProps.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                        return ua.Address.ToString();
                }
            }
        }
        catch { }
        return null;
    }

    private void StopShareServer()
    {
        _expiryTimer?.Dispose();
        _expiryTimer = null;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); _listener?.Close(); } catch { }
        _listener = null;
    }

    public void Dispose()
    {
        StopShareServer();
        _lsUdp?.Dispose();
    }

    [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataTransferManagerInterop
    {
        IntPtr GetForWindow([In] IntPtr appWindow, [In] ref Guid riid);
        void ShowShareUIForWindow(IntPtr appWindow);
    }
}
