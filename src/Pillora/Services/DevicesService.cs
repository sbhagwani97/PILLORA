using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Pillora.Core;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Enumeration;

namespace Pillora.Services;

public sealed class PeripheralBattery
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "Device";
    public int BatteryPercent { get; init; } = -1;
    public bool IsConnected { get; init; }
}

public sealed class AirPodsSnapshot
{
    public string ModelName { get; init; } = "AirPods";
    public int LeftPercent { get; init; } = -1;   // -1 unknown, 0..100
    public int RightPercent { get; init; } = -1;
    public int CasePercent { get; init; } = -1;
    public bool LeftCharging { get; init; }
    public bool RightCharging { get; init; }
    public bool CaseCharging { get; init; }
    public DateTime SeenAt { get; init; } = DateTime.Now;
}

/// <summary>
/// Discovers:
/// 1) Standard Bluetooth peripheral battery via DEVPKEY_Bluetooth_Battery ({104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2)
/// 2) AirPods / Beats Left-Right-Case levels via passive Apple Continuity BLE ads (CompanyId 0x004C, type 0x07)
/// </summary>
public sealed class DevicesService : IDisposable
{
    private const string DevPropBtBattery = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    private const string DevPropConnected = "System.Devices.Aep.IsConnected";
    private const ushort AppleCompanyId = 0x004C;

    private readonly DispatcherQueue _dispatcher;
    private readonly SettingsService _settings;
    private BluetoothLEAdvertisementWatcher? _watcher;
    private DateTime _lastAirPodsPopup = DateTime.MinValue;

    public IReadOnlyList<PeripheralBattery> Devices { get; private set; } = Array.Empty<PeripheralBattery>();
    public AirPodsSnapshot? AirPods { get; private set; }

    public event Action? DevicesChanged;
    public event Action<AirPodsSnapshot>? AirPodsDetected;

    public DevicesService(DispatcherQueue dispatcher, SettingsService settings)
    {
        _dispatcher = dispatcher;
        _settings = settings;
    }

    public void Start()
    {
        _ = RefreshBluetoothDevicesAsync();
        if (_settings.Current.BluetoothBleWatcherEnabled) StartBleWatcher();
    }

    public void SyncWatcherSetting()
    {
        if (_settings.Current.BluetoothBleWatcherEnabled) StartBleWatcher();
        else StopBleWatcher();
    }

    public async Task RefreshBluetoothDevicesAsync()
    {
        try
        {
            // Query Bluetooth Classic + LE paired device nodes that report DEVPKEY_Bluetooth_Battery
            string selector = "System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\"";
            var props = new[] { DevPropBtBattery, DevPropConnected };
            var found = await DeviceInformation.FindAllAsync(selector, props, DeviceInformationKind.AssociationEndpoint);

            var list = new List<PeripheralBattery>();
            foreach (var d in found)
            {
                if (string.IsNullOrWhiteSpace(d.Name)) continue;
                int battery = -1;
                bool connected = false;
                if (d.Properties.TryGetValue(DevPropBtBattery, out var bVal) && bVal is byte b) battery = Math.Clamp((int)b, 0, 100);
                if (d.Properties.TryGetValue(DevPropConnected, out var cVal) && cVal is bool cb) connected = cb;

                if (battery >= 0 || connected)
                {
                    list.Add(new PeripheralBattery
                    {
                        Id = d.Id,
                        Name = d.Name,
                        BatteryPercent = battery,
                        IsConnected = connected
                    });
                }
            }

            list = list
                .GroupBy(x => x.Name)
                .Select(g => g.OrderByDescending(x => x.BatteryPercent).First())
                .OrderByDescending(x => x.BatteryPercent >= 0)
                .ThenByDescending(x => x.IsConnected)
                .ThenBy(x => x.Name)
                .ToList();

            _dispatcher.TryEnqueue(() =>
            {
                Devices = list;
                DevicesChanged?.Invoke();
            });
        }
        catch { }
    }

    private void StartBleWatcher()
    {
        if (_watcher is not null) return;
        try
        {
            _watcher = new BluetoothLEAdvertisementWatcher
            {
                ScanningMode = BluetoothLEScanningMode.Passive // Zero active radio probing!
            };
            _watcher.AdvertisementFilter.Advertisement.ManufacturerData.Add(
                new BluetoothLEManufacturerData { CompanyId = AppleCompanyId });
            _watcher.Received += OnBleReceived;
            _watcher.Start();
        }
        catch
        {
            _watcher = null;
        }
    }

    private void StopBleWatcher()
    {
        if (_watcher is null) return;
        try
        {
            _watcher.Received -= OnBleReceived;
            _watcher.Stop();
        }
        catch { }
        _watcher = null;
    }

    private void OnBleReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs args)
    {
        if (args.RawSignalStrengthInDBm < -82) return; // Ignore far-away neighbors' earbuds!

        foreach (var md in args.Advertisement.ManufacturerData)
        {
            if (md.CompanyId != AppleCompanyId) continue;
            var bytes = md.Data.ToArray();
            if (bytes.Length < 10) continue;
            // Proximity Pairing message: type 0x07, length >= 0x19
            if (bytes[0] != 0x07) continue;

            var modelId = (ushort)((bytes[3] << 8) | bytes[4]);
            var modelName = ResolveAirPodsModel(modelId);
            if (modelName is null) continue;

            // Byte 5: flip bit (0x20), byte 6: L/R batteries (high/low nibbles), byte 7: case (low nibble) + flags (high)
            bool flipped = (bytes[5] & 0x20) == 0;
            int rawL = (bytes[6] >> 4) & 0x0F;
            int rawR = bytes[6] & 0x0F;
            int rawCase = bytes[7] & 0x0F;
            int flags = (bytes[7] >> 4) & 0x0F;

            if (flipped) (rawL, rawR) = (rawR, rawL);

            int ToPct(int nibble) => nibble <= 10 ? Math.Min(100, nibble * 10) : -1;

            var snap = new AirPodsSnapshot
            {
                ModelName = modelName,
                LeftPercent = ToPct(rawL),
                RightPercent = ToPct(rawR),
                CasePercent = ToPct(rawCase),
                LeftCharging = (flags & (flipped ? 0x02 : 0x01)) != 0,
                RightCharging = (flags & (flipped ? 0x01 : 0x02)) != 0,
                CaseCharging = (flags & 0x04) != 0,
                SeenAt = DateTime.Now
            };

            if (snap.LeftPercent < 0 && snap.RightPercent < 0 && snap.CasePercent < 0) continue;

            _dispatcher.TryEnqueue(() =>
            {
                AirPods = snap;
                DevicesChanged?.Invoke();
                if ((DateTime.Now - _lastAirPodsPopup).TotalSeconds > 35)
                {
                    _lastAirPodsPopup = DateTime.Now;
                    AirPodsDetected?.Invoke(snap);
                }
            });
            return;
        }
    }

    private static string? ResolveAirPodsModel(ushort id) => id switch
    {
        0x0220 => "AirPods (1st gen)",
        0x0F20 => "AirPods (2nd gen)",
        0x1320 => "AirPods (3rd gen)",
        0x1920 => "AirPods 4",
        0x1B20 => "AirPods 4 (ANC)",
        0x0E20 => "AirPods Pro",
        0x1420 => "AirPods Pro 2",
        0x2420 => "AirPods Pro 2 (USB-C)",
        0x0A20 => "AirPods Max",
        0x1F20 => "AirPods Max (USB-C)",
        0x0B20 => "Powerbeats Pro",
        0x0620 => "Beats Solo 3",
        0x0920 => "Beats Studio 3",
        0x1120 => "Beats Studio Buds",
        0x1620 => "Beats Studio Buds+",
        _ => null
    };

    public void Dispose() => StopBleWatcher();
}
