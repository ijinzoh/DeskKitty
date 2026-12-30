using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace DeskKitty;

/// <summary>The cat in the notification area. It is not there while the top bar has one.</summary>
internal sealed class Tray : IDisposable
{
    private const uint Add = 0, Change = 1, Remove = 2, Message = 1, Picture32 = 2, Tip = 4, Info = 16;
    private const int Told = 0x8000 + 78;
    private readonly HwndSource window = new(new HwndSourceParameters("DeskKitty 고양이", 0, 0) { WindowStyle = unchecked((int)0x80000000) });
    private readonly int explorerStarted = Native.RegisterWindowMessageW("TaskbarCreated");
    private nint icon;
    private bool? light;
    /// <summary>What a click on the last message does. Without it the menu opens.</summary>
    private Action? told;
    /// <summary>Whether it is wanted, and whether it is there. A message needs it for a moment.</summary>
    private bool wanted, there;
    private readonly DispatcherTimer lent = new() { Interval = TimeSpan.FromSeconds(60) };

    public Tray(Action menu)
    {
        window.AddHook((nint _, int message, nint _, nint what, ref bool _) =>
        {
            // The left button, the right button, and a click on the message.
            const int over = 0x404, clicked = 0x405; // The message went away by itself, or was clicked.
            if (message == Told && ((int)what & 0xffff) is over or clicked) window.Dispatcher.BeginInvoke(Settle);
            if (message == Told && ((int)what & 0xffff) is 0x202 or 0x205 or 0x405)
            {
                window.Dispatcher.BeginInvoke(((int)what & 0xffff) == 0x405 && told is { } does ? does : menu);
                told = null;
            }
            else if (message == explorerStarted && there) Send(Add, Message | Picture32 | Tip); // Explorer started again and forgot it.
            return IntPtr.Zero;
        });
        lent.Tick += (_, _) => Settle();
        Recolor();
    }

    public void Show(bool on)
    {
        wanted = on;
        if (on || !lent.IsEnabled) Settle();
    }

    public void Settle()
    {
        lent.Stop();
        Put(wanted);
    }

    private void Put(bool on)
    {
        if (on == there) return;
        there = on;
        Send(on ? Add : Remove, on ? Message | Picture32 | Tip : 0);
    }

#if DESKKITTY_TESTS
    /// <summary>What Windows says. It cannot change an icon that it does not have.</summary>
    public bool There => Send(Change, Tip);
#endif

    private bool Send(uint what, uint parts, string title = "", string text = "")
    {
        var data = new Native.NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<Native.NOTIFYICONDATA>(), hWnd = window.Handle, uID = 1, uFlags = parts,
            uCallbackMessage = Told, hIcon = icon, szTip = "DeskKitty", szInfo = text, szInfoTitle = title,
        };
        return Native.Shell_NotifyIconW(what, ref data);
    }

    /// <summary>Follow the taskbar theme, which can differ from the application theme.</summary>
    public void Recolor()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        var next = key?.GetValue("SystemUsesLightTheme") is 1;
        if (next == light) return;
        light = next;
        var old = icon;
        icon = Render(next ? 0x202020 : Paint.White);
        Send(Change, Picture32);
        if (old != 0) Native.DestroyIcon(old);
    }

    public void Tell(string title, string text, Action clicked)
    {
        told = clicked;
        if (!there) lent.Start();
        Put(true);
        Send(Change, Info, title, text);
    }

    public void Welcome() => Send(Change, Info,
        "DeskKitty가 실행 중입니다", "작업 표시줄 오른쪽 ∧ 안의 고양이를 누르거나 위젯을 우클릭하면 메뉴가 열립니다.");

    /// <summary>The same head, eyes and muzzle as the macOS menu bar icon.</summary>
    public static Geometry Cat()
    {
        var head = Geometry.Parse("M4,52 C2,70 1,90 5,92 C10,95 26,83 33,77 C44,80 56,80 67,77 C74,83 90,95 95,92 C99,90 98,70 96,52 C109,16 75,9 50,9 C25,9 -9,16 4,52 Z");
        var chin = Geometry.Parse("M50,48 C45,40 49,26 29,20 C11,14 14,3 5,-3 C28,-9 70,-9 90,-4 C87,11 83,14 67,19 C52,24 56,38 50,48 Z");
        Geometry shape = head;
        foreach (var x in new[] { 26.0, 62 })
            shape = Geometry.Combine(shape, new EllipseGeometry(new Rect(x, 35, 12, 20)), GeometryCombineMode.Exclude, null);
        shape = Geometry.Combine(shape, chin, GeometryCombineMode.Exclude, null);
        shape = Geometry.Combine(shape, new EllipseGeometry(new Rect(45, 21, 10, 8)), GeometryCombineMode.Union, null);
        return shape;
    }

    public static BitmapSource Picture(int size, int hex)
    {
        var visual = new DrawingVisual();
        using (var g = visual.RenderOpen())
        {
            var k = size / 106.0;
            g.PushTransform(new MatrixTransform(k, 0, 0, -k, size * 0.028, size * 0.98));
            g.DrawGeometry(Paint.Brush(hex), null, Cat());
        }
        var image = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        return image;
    }

    private static nint Render(int hex)
    {
        using var png = new MemoryStream();
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(Picture(32, hex)) } };
        encoder.Save(png);
        var bits = png.ToArray(); // Windows makes icons from this format too.
        return Native.CreateIconFromResourceEx(bits, bits.Length, true, 0x30000, 32, 32, 0);
    }

    public void Dispose()
    {
        lent.Stop();
        Put(false);
        if (icon != 0) Native.DestroyIcon(icon);
        icon = 0;
        window.Dispose();
    }
}

/// <summary>Per-user start at sign-in. Off until the user turns it on.</summary>
internal static class AutoStart
{
    private const string Path = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "DeskKitty";
    private static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool On
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Path);
            return key?.GetValue(Name) is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(Path);
            if (value) key.SetValue(Name, Command); else key.DeleteValue(Name, false);
        }
    }

    /// <summary>Point an existing entry at this copy after the app folder was moved.</summary>
    public static void Repair()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Path);
        if (key?.GetValue(Name) is string old && old != Command && !File.Exists(old.Trim('"'))) On = true;
    }
}
