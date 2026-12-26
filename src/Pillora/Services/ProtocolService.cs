using System.IO.Pipes;
using Microsoft.Win32;

namespace Pillora.Services;

/// <summary>
/// Registers per-user pillora:// URL deep-link protocol (no UAC needed!)
/// and routes calls into the running instance over a local named pipe.
/// </summary>
public sealed class ProtocolService : IDisposable
{
    public const string PipeName = "Pillora_DeepLink_Pipe";
    private CancellationTokenSource? _cts;

    public event Action<string>? DeepLinkReceived;

    public static void SetRegistered(bool enabled)
    {
        try
        {
            const string keyPath = @"Software\Classes\pillora";
            if (!enabled)
            {
                Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
                return;
            }
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            using var root = Registry.CurrentUser.CreateSubKey(keyPath);
            root.SetValue("", "URL:PILLORA Protocol");
            root.SetValue("URL Protocol", "");
            using var cmd = root.CreateSubKey(@"shell\open\command");
            cmd.SetValue("", $"\"{exe}\" \"%1\"");
        }
        catch { }
    }

    public static bool TryForwardToRunningInstance(string uri)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(300);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(uri);
            return true;
        }
        catch { return false; }
    }

    public void StartListening()
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In);
                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server);
                    var line = await reader.ReadLineAsync(ct);
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        DeepLinkReceived?.Invoke(line.Trim());
                    }
                }
                catch { await Task.Delay(250, ct).ContinueWith(_ => { }); }
            }
        }, ct);
    }

    public void Dispose() => _cts?.Cancel();
}
