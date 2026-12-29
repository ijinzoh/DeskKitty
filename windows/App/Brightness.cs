using System;
using System.Management;
using System.Runtime.InteropServices;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>The brightness of the main screen. All of it can take a moment, so none of it is for the thread of the windows.</summary>
internal static class Brightness
{
    /// <summary>From 0 to 1, or null when the screen cannot be controlled.</summary>
    public static double? Read(DisplayInfo screen)
    {
#if DESKKITTY_TESTS
        if (SystemStatus.Laptop) return 0.7;
#endif
        if (screen.BuiltIn)
        {
            double? found = null;
            Ask("SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active = TRUE", o => found ??= Convert.ToDouble(o["CurrentBrightness"]) / 100);
            return found;
        }
        double? level = null;
        Monitor(screen, (h, low, now, high) => level ??= (now - low) / (double)(high - low));
        return level;
    }

    public static void Set(DisplayInfo screen, double level)
    {
        level = Math.Clamp(level, 0, 1);
        // Some panels are black at 0.
        if (screen.BuiltIn) Ask("SELECT * FROM WmiMonitorBrightnessMethods WHERE Active = TRUE", o => o.InvokeMethod("WmiSetBrightness", [0u, (byte)Math.Max(1, Math.Round(level * 100))]));
        else Monitor(screen, (h, low, _, high) => Native.SetMonitorBrightness(h, low + (uint)Math.Round(level * (high - low))));
    }

    /// <summary>The panel of a laptop.</summary>
    private static void Ask(string question, Action<ManagementObject> each)
    {
        try
        {
            using var search = new ManagementObjectSearcher(@"root\wmi", question);
            using var all = search.Get();
            foreach (ManagementObject o in all) using (o) each(o);
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException) { }
    }

    /// <summary>Other monitors are asked through their cable (DDC/CI). Many do not answer.</summary>
    private static void Monitor(DisplayInfo screen, Action<nint, uint, uint, uint> each)
    {
        var (x, y, w, h) = screen.ToPixels(screen.Frame);
        var monitor = Native.MonitorFromPoint(new() { X = x + w / 2, Y = y + h / 2 }, 2);
        if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count) || count == 0) return;
        var all = new Native.PHYSICAL_MONITOR[count];
        if (!Native.GetPhysicalMonitorsFromHMONITOR(monitor, count, all)) return;
        foreach (var one in all)
        {
            if (Native.GetMonitorBrightness(one.Handle, out var low, out var now, out var high) && high > low) each(one.Handle, low, now, high);
            Native.DestroyPhysicalMonitor(one.Handle);
        }
    }
}
