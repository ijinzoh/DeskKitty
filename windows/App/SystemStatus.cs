using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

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
    /// <summary>The power cable is in. The battery itself can be full.</summary>
    public bool Charging { get; private set; }
    public bool Filling { get; private set; }
    /// <summary>How long the battery lasts, when Windows can tell.</summary>
    public TimeSpan? Left { get; private set; }

    /// <summary>Calls <paramref name="changed"/> later on this thread when something is different.</summary>
    public async void Refresh(DateTime now, Action changed)
    {
        if (busy || now < due) return;
        (busy, due) = (true, now.AddSeconds(3));
        try
        {
            var before = (Network, Muted, Battery, Charging);
            var known = Native.GetSystemPowerStatus(out var power) && (power.BatteryFlag & 128) == 0 && power.BatteryLifePercent <= 100;
            Battery = known ? power.BatteryLifePercent / 100.0 : null;
            Charging = power.ACLineStatus == 1;
            Filling = Charging && (power.BatteryFlag & 8) != 0;
            Left = known && !Charging && power.BatteryLifeTime > 0 ? TimeSpan.FromSeconds(power.BatteryLifeTime) : null;
            (Network, Muted) = await Task.Run(() => (Connection(), Silent())); // Both can take a moment.
#if DESKKITTY_TESTS
            if (Laptop) (Network, Muted, Battery, Charging, Left) = (Link.Wireless, false, 0.82, false, TimeSpan.FromMinutes(260));
#endif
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

    /// <summary>The name of the Wi-Fi network, or null when Windows does not tell. Can take a moment.</summary>
    public static string? NetworkName()
    {
#if DESKKITTY_TESTS
        if (Laptop) return "우리집_5G";
#endif
        try { return Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()?.ProfileName is { Length: > 0 } name ? name : null; }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or TypeLoadException) { return null; }
    }

    private static bool Silent() => Sound(v => v.GetMute(out var muted) == 0 && muted != 0, true);

#if DESKKITTY_TESTS
    /// <summary>The machines of the checks have no Wi-Fi, battery, brightness or speakers, so a picture of a laptop needs an example.</summary>
    public static bool Laptop { get; set; }
#endif

    /// <summary>From 0 to 1, or null without speakers. Can take a moment.</summary>
    public static double? Volume() =>
#if DESKKITTY_TESTS
        Laptop ? 0.45 :
#endif
        Sound<double?>(v => v.GetMasterVolumeLevelScalar(out var level) == 0 ? level : null, null);

    /// <summary>Like the keys of a keyboard, a new volume also ends the silence.</summary>
    public static void Volume(double level) => Sound(v =>
    {
        v.SetMasterVolumeLevelScalar((float)Math.Clamp(level, 0, 1), 0);
        return v.SetMute(level < 0.005 ? 1 : 0, 0);
    }, 0);

    private static T Sound<T>(Func<Native.IAudioEndpointVolume, T> use, T none)
    {
        try
        {
            var devices = (Native.IMMDeviceEnumerator)new Native.MMDeviceEnumerator();
            if (devices.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return none; // No speakers at all.
            var iid = typeof(Native.IAudioEndpointVolume).GUID;
            return device.Activate(ref iid, 23, 0, out var volume) != 0 ? none : use((Native.IAudioEndpointVolume)volume);
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return none; }
    }
}
