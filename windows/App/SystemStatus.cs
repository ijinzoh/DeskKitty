using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Forms = System.Windows.Forms;

namespace DeskKitty;

internal enum Link { None, Wired, Wireless }

/// <summary>What the right end of the taskbar would show.</summary>
internal sealed class SystemStatus
{
    private bool busy;
    private DateTime due;
    public Link Network { get; private set; } = Link.Wired;
    public bool Muted { get; private set; }
    /// <summary>From 0 to 1, or null on a desktop PC.</summary>
    public double? Battery { get; private set; }
    public bool Charging { get; private set; }

    /// <summary>Calls <paramref name="changed"/> later on this thread when something is different.</summary>
    public async void Refresh(DateTime now, Action changed)
    {
        if (busy || now < due) return;
        (busy, due) = (true, now.AddSeconds(3));
        try
        {
            var before = (Network, Muted, Battery, Charging);
            var power = Forms.SystemInformation.PowerStatus;
            var none = (power.BatteryChargeStatus & Forms.BatteryChargeStatus.NoSystemBattery) != 0 || power.BatteryLifePercent > 1;
            Battery = none ? null : power.BatteryLifePercent;
            Charging = power.PowerLineStatus == Forms.PowerLineStatus.Online;
            (Network, Muted) = await Task.Run(() => (Connection(), Silent())); // Both can take a moment.
            if (before != (Network, Muted, Battery, Charging)) changed();
        }
        finally { busy = false; }
    }

    private static Link Connection()
    {
        try
        {
            var up = NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up
                && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                && n.GetIPProperties().GatewayAddresses.Count > 0).ToList();
            return up.Count == 0 ? Link.None
                : up.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) ? Link.Wireless : Link.Wired;
        }
        catch (NetworkInformationException) { return Link.Wired; }
    }

    private static bool Silent()
    {
        try
        {
            var devices = (Native.IMMDeviceEnumerator)new Native.MMDeviceEnumerator();
            if (devices.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return true; // No speakers at all.
            var iid = typeof(Native.IAudioEndpointVolume).GUID;
            if (device.Activate(ref iid, 23, 0, out var volume) != 0) return false;
            return ((Native.IAudioEndpointVolume)volume).GetMute(out var muted) == 0 && muted != 0;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
    }
}
