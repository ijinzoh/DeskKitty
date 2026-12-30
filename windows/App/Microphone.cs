using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace DeskKitty;

/// <summary>
/// All microphones of the PC at once, because an application can use another one than Windows. Not for the thread
/// of the windows.
/// </summary>
internal static class Microphone
{
    /// <summary>The ones that were switched off here. One that was off before stays off.</summary>
    private static readonly HashSet<string> Mine = [];
    private static readonly object Order = new();

#if DESKKITTY_TESTS
    private static bool example;
#endif

    /// <summary>Whether no microphone hears anything, or null without one.</summary>
    public static bool? Off
    {
        get
        {
#if DESKKITTY_TESTS
            if (SystemStatus.Laptop) return example;
#endif
            var all = All();
            return all.Count == 0 ? null : all.All(m => m.Volume.GetMute(out var muted) == 0 && muted != 0);
        }
    }

    /// <summary>Returns what is true afterwards.</summary>
    public static bool? Set(bool off)
    {
#if DESKKITTY_TESTS
        if (SystemStatus.Laptop) return example = off;
#endif
        lock (Order)
        {
            var all = All();
            // After a new start it is not known which ones were switched off here.
            var known = all.Any(m => Mine.Contains(m.Id));
            foreach (var (id, volume) in all)
            {
                if (off)
                {
                    if (volume.GetMute(out var muted) == 0 && muted == 0 && volume.SetMute(1, 0) >= 0) Mine.Add(id);
                }
                else if (!known || Mine.Contains(id)) volume.SetMute(0, 0);
            }
            if (!off) Mine.Clear();
            return Off;
        }
    }

    private static List<(string Id, Native.IAudioEndpointVolume Volume)> All()
    {
        var all = new List<(string, Native.IAudioEndpointVolume)>();
        const int microphones = 1;
        const uint active = 1, inside = 23;
        try
        {
            var devices = (Native.IMMDeviceEnumerator)new Native.MMDeviceEnumerator();
            if (devices.EnumAudioEndpoints(microphones, active, out var list) != 0 || list.GetCount(out var count) != 0) return all;
            for (uint i = 0; i < count; i++)
            {
                var iid = typeof(Native.IAudioEndpointVolume).GUID;
                if (list.Item(i, out var device) == 0 && device.GetId(out var id) == 0 && device.Activate(ref iid, inside, 0, out var volume) == 0)
                    all.Add((id, (Native.IAudioEndpointVolume)volume));
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
        return all;
    }
}
