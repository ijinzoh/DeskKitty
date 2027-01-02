using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using DeskKitty.Core;

namespace DeskKitty;

internal static class Displays
{
    public static List<DisplayInfo> All { get; private set; } = [];
    public static DisplayInfo Primary => All[0];

    /// <summary>
    /// The height at the bottom of the main monitor that DeskKitty itself leaves to the Dock. Windows does not know
    /// about it, so that a maximized window can use it while the widgets and menus still stay above the Dock.
    /// </summary>
    public static double Kept { get; set; }
    /// <summary>
    /// The lower line of the top bar while it gives its place to maximized windows, or null. It stays the same while
    /// such a window makes room for the bar, so that no widget moves then.
    /// </summary>
    public static double? Under { get; set; }

    /// <summary>Where the free part of the main monitor begins for Windows, now.</summary>
    public static double Ceiling(DisplayInfo screen)
    {
        var info = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
        return Native.GetMonitorInfoW(Native.MonitorFromWindow(0, 1), ref info) ? screen.ToLayout(0, info.rcWork.Top).Y : screen.Frame.Y;
    }

    /// <summary>Returns true when a monitor, resolution, scale or taskbar area changed.</summary>
    public static bool Refresh()
    {
        var next = Read();
        if (next.Count == 0 || next.SequenceEqual(All)) return false;
        All = next;
        return true;
    }

    public static Vec Cursor(out DisplayInfo display)
    {
        Native.GetCursorPos(out var p);
        display = At(p.X, p.Y) ?? Primary;
        return display.ToLayout(p.X, p.Y);
    }

    /// <summary>The monitor that contains a physical point.</summary>
    public static DisplayInfo? At(int x, int y) => All.FirstOrDefault(d =>
        x >= d.Frame.X && y >= d.Frame.Y && x < d.Frame.X + d.Frame.W * d.Scale && y < d.Frame.Y + d.Frame.H * d.Scale);

    /// <summary>Whether the taskbar or a bar has a place of its own on the monitor of a window now.</summary>
    public static bool Reserved(nint window)
    {
        var info = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
        return Native.GetMonitorInfoW(Native.MonitorFromWindow(window, 2), ref info) && !info.rcWork.Equals(info.rcMonitor);
    }

    public static DisplayInfo For(Box box) => All[Math.Max(0, DisplayLayout.Region(box, [.. All.Select(d => d.Frame)]))];

    private static List<DisplayInfo> Read()
    {
        var list = new List<(bool Primary, DisplayInfo Info)>();
        var panels = InternalPanels();
        Native.EnumDisplayMonitors(0, 0, (monitor, _, _, _) =>
        {
            var info = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (!Native.GetMonitorInfoW(monitor, ref info)) return true;
            var scale = Native.GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi > 0 ? Math.Max(1, dpi / 96.0) : 1;
            Box Convert(Native.RECT r) => new(
                info.rcMonitor.Left + (r.Left - info.rcMonitor.Left) / scale,
                info.rcMonitor.Top + (r.Top - info.rcMonitor.Top) / scale,
                (r.Right - r.Left) / scale, (r.Bottom - r.Top) / scale);
            var device = new Native.DISPLAY_DEVICE { cb = Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            var id = Native.EnumDisplayDevicesW(info.szDevice, 0, ref device, 1) && device.DeviceID.Length > 0
                ? device.DeviceID : info.szDevice;
            var inside = panels.Contains(info.szDevice);
            var main = (info.dwFlags & 1) != 0;
            var (frame, work) = (Convert(info.rcMonitor), Convert(info.rcWork));
            if (main && (Kept > 0 || Under is not null))
            {
                var top = Under ?? work.Y;
                var bottom = Kept > 0 ? Math.Min(work.Bottom, frame.Bottom - Box.Round(Kept * scale) / scale) : work.Bottom;
                work = new(work.X, top, work.W, bottom - top);
            }
            list.Add((main, new(inside ? "internal" : id, frame, work, scale, inside)));
            return true;
        }, 0);
        return DisplayInfo.Distinct([.. list.OrderByDescending(d => d.Primary).Select(d => d.Info)]);
    }

    /// <summary>GDI device names of built-in laptop panels.</summary>
    private static HashSet<string> InternalPanels()
    {
        const int pathSize = 72, modeSize = 64;
        var result = new HashSet<string>();
        if (Native.GetDisplayConfigBufferSizes(2, out var paths, out var modes) != 0) return result;
        var path = new byte[paths * pathSize];
        if (Native.QueryDisplayConfig(2, ref paths, path, ref modes, new byte[modes * modeSize], 0) != 0) return result;
        for (var i = 0; i < paths; i++)
        {
            var at = i * pathSize;
            // LVDS, embedded DisplayPort, embedded UDI and "internal".
            if (BitConverter.ToUInt32(path, at + 36) is not (6 or 11 or 13 or 0x80000000)) continue;
            var packet = new byte[84];
            BitConverter.GetBytes(1).CopyTo(packet, 0);
            BitConverter.GetBytes(packet.Length).CopyTo(packet, 4);
            Array.Copy(path, at, packet, 8, 12);
            if (Native.DisplayConfigGetDeviceInfo(packet) == 0)
                result.Add(Encoding.Unicode.GetString(packet, 20, 64).TrimEnd('\0'));
        }
        return result;
    }
}
