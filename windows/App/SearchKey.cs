using System;
using System.Windows.Interop;

namespace DeskKitty;

/// <summary>The keys that open the search window from every application. Windows calls when they are pressed, so waiting costs nothing.</summary>
internal sealed class SearchKey(Action pressed)
{
    private const uint Alt = 1, Shift = 4, Once = 0x4000, Space = 0x20;
    private static readonly (string Name, uint With)[] Choices = [("Alt + Space", Alt), ("Alt + Shift + Space", Alt | Shift)];
    private HwndSource? window;
    private int held = -1;

    /// <summary>The keys that work now, or null while other applications have them all.</summary>
    public string? Name => held < 0 ? null : Choices[held].Name;

    /// <summary>Takes Alt + Space, or the other keys while an application such as PowerToys has it.</summary>
    public void Apply(bool on)
    {
        if (!on)
        {
            Stop();
            return;
        }
        if (window is null)
        {
            window = new(new HwndSourceParameters("DeskKitty 검색 단축키") { ParentWindow = new(-3), WindowStyle = 0, Width = 0, Height = 0 }); // Only for messages.
            window.AddHook((nint _, int message, nint _, nint _, ref bool handled) =>
            {
                if (message != 0x312) return IntPtr.Zero; // WM_HOTKEY
                handled = true;
                pressed();
                return IntPtr.Zero;
            });
        }
        for (var i = 0; i < Choices.Length && (held < 0 || i < held); i++)
        {
            if (!Native.RegisterHotKey(window.Handle, i + 1, Choices[i].With | Once, Space)) continue;
            if (held >= 0) Native.UnregisterHotKey(window.Handle, held + 1);
            held = i;
        }
    }

    public void Stop()
    {
        if (window is null) return;
        if (held >= 0) Native.UnregisterHotKey(window.Handle, held + 1);
        held = -1;
        window.Dispose();
        window = null;
    }
}
