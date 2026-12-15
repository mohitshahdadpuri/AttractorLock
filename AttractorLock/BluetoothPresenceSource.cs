using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace AttractorLock;

/// <summary>
/// Watches one paired Bluetooth device through Windows. Every 2 seconds, in the background, it
/// reads whether Bluetooth is on, whether the device is connected and (when Windows has one) its
/// signal strength; <see cref="Read"/> returns the latest. Anything that fails reads as Unknown,
/// which changes nothing. It only reads: it never pairs, connects or changes a setting.
/// </summary>
internal sealed class BluetoothPresenceSource : IPresenceSource
{
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(2);
    private const string SignalProperty = "System.Devices.Aep.SignalStrength";

    private readonly string _deviceId;
    private readonly Action<string> _log;
    private readonly CancellationTokenSource _stop = new();
    private volatile PresenceReading _latest = PresenceReading.Unknown("starting");
    private BluetoothDevice? _device;
    private bool _signalUnavailable;

    public BluetoothPresenceSource(string deviceId, Action<string> log)
    {
        _deviceId = deviceId;
        _log = log;
        _ = Task.Run(LoopAsync);
    }

    public PresenceReading Read() => _latest;

    private async Task LoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try { _latest = await ReadOnceAsync(); }
            catch (Exception ex) { _latest = PresenceReading.Unknown($"{ex.GetType().Name}: {ex.Message}"); }
            try { await Task.Delay(PollEvery, _stop.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task<PresenceReading> ReadOnceAsync()
    {
        if (await RadioOnAsync() is { } on && !on) return new PresenceReading(PresenceState.RadioOff, null, "Bluetooth is off on this PC");

        // Keep one device object: Windows updates its ConnectionStatus as the link comes and goes.
        _device ??= await BluetoothDevice.FromIdAsync(_deviceId);
        if (_device is null) return PresenceReading.Unknown("device not found (unpaired?)");

        int? signal = await SignalAsync();
        return _device.ConnectionStatus == BluetoothConnectionStatus.Connected
            ? new PresenceReading(PresenceState.Near, signal, "connected")
            : new PresenceReading(PresenceState.Away, signal, "not connected");
    }

    /// <summary>Optional, and often missing for an idle phone. Asked for once; if Windows can't give it, not again.</summary>
    private async Task<int?> SignalAsync()
    {
        if (_signalUnavailable) return null;
        try
        {
            var info = await DeviceInformation.CreateFromIdAsync(_deviceId, new[] { SignalProperty }, DeviceInformationKind.AssociationEndpoint);
            return info.Properties.TryGetValue(SignalProperty, out var v) && v is int dbm ? dbm : null;
        }
        catch (Exception ex)
        {
            _signalUnavailable = true;
            _log($"bluetooth: signal strength not available for this device ({ex.GetType().Name})");
            return null;
        }
    }

    /// <summary>True: on. False: off, or no Bluetooth adapter. Null: couldn't tell.</summary>
    public static async Task<bool?> RadioOnAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            var bt = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            return bt is not null && bt.State == RadioState.On;
        }
        catch (Exception) { return null; }
    }

    /// <summary>The devices paired with this PC, for the Settings picker. Empty if none or on error.</summary>
    public static async Task<IReadOnlyList<BluetoothDeviceChoice>> ListPairedAsync()
    {
        try
        {
            var infos = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
            return infos
                .Select(i => new BluetoothDeviceChoice(i.Id, string.IsNullOrWhiteSpace(i.Name) ? "Unnamed device" : i.Name))
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception ex)
        {
            CurtainLog.Write($"[tray] bluetooth: couldn't list paired devices: {ex.GetType().Name}: {ex.Message}");
            return Array.Empty<BluetoothDeviceChoice>();
        }
    }

    /// <summary>One reading, for the Settings window: is the chosen device connected right now?</summary>
    public static async Task<PresenceReading> CheckOnceAsync(string deviceId)
    {
        try
        {
            if (await RadioOnAsync() is { } on && !on) return new PresenceReading(PresenceState.RadioOff, null, "Bluetooth is off on this PC");
            using var device = await BluetoothDevice.FromIdAsync(deviceId);
            if (device is null) return PresenceReading.Unknown("device not found");
            return device.ConnectionStatus == BluetoothConnectionStatus.Connected
                ? new PresenceReading(PresenceState.Near, null, "connected")
                : new PresenceReading(PresenceState.Away, null, "not connected");
        }
        catch (Exception ex) { return PresenceReading.Unknown(ex.GetType().Name); }
    }

    public void Dispose()
    {
        _stop.Cancel();
        try { _device?.Dispose(); } catch (Exception) { }
    }
}
