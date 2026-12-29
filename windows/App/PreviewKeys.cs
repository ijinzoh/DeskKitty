using System;
using System.Collections.Generic;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DeskKitty;

/// <summary>
/// Opens the preview with the space bar. The key is only taken while a list of files has the keyboard or the pointer
/// is on a file of the Dock, and Windows calls when that changes. All other keys and all writing never come here.
/// </summary>
internal sealed class PreviewKeys(DockFiles files)
{
    private const byte Space = 0x20, Escape = 0x1B, Up = 0x26, Down = 0x28, Enter = 0x0D;
    private enum From { Nothing, Explorer, Dock }

    private readonly HashSet<byte> held = [];
    private readonly DispatcherTimer follow = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly DispatcherTimer settle = new();
    private Native.WinEvent? called;
    private HwndSource? window;
    private nint fronts, focuses, front, source;
    private uint watched;
    private From from;
    private bool asking;
    private int missing, looks;

    public void Apply(bool on)
    {
        if (!on)
        {
            Stop();
            return;
        }
        if (window is not null) return;
        window = new(new HwndSourceParameters("DeskKitty 미리보기 단축키") { ParentWindow = new(-3), WindowStyle = 0, Width = 0, Height = 0 }); // Only for messages.
        window.AddHook((nint _, int message, nint id, nint _, ref bool handled) =>
        {
            if (message != 0x312) return IntPtr.Zero; // WM_HOTKEY
            handled = true;
            Pressed((byte)id);
            return IntPtr.Zero;
        });
        called = (_, what, changed, _, _, _, _) =>
        {
            Note($"event {what:x} of {changed:x}");
            if (what == 3)
            {
                // Windows can still name the window before it when asked now, so it is only asked a moment later.
                front = changed;
                looks = 0;
                Again();
            }
            Look();
        };
        fronts = Native.SetWinEventHook(3, 3, 0, called, 0, 0, 0); // Another window is in front.
        front = Native.GetForegroundWindow();
        settle.Tick += Settled;
        follow.Tick += Follow;
        PreviewWindow.Changed += Look;
        files.Pointed = Look;
        Look();
    }

    public void Stop()
    {
        if (window is null) return;
        if (from != From.Nothing) PreviewWindow.Leave();
        PreviewWindow.Changed -= Look;
        files.Pointed = null;
        settle.Tick -= Settled;
        settle.Stop();
        follow.Tick -= Follow;
        follow.Stop();
        Native.UnhookWinEvent(fronts);
        Watch(0);
        Hold();
        window.Dispose();
        window = null;
    }

    /// <summary>Looks again after 0.25, 0.5, 1 and 2 seconds.</summary>
    private void Again()
    {
        settle.Stop();
        settle.Interval = TimeSpan.FromMilliseconds(250 << looks);
        settle.Start();
    }

    /// <summary>
    /// A busy computer needs a moment until the new window really is in front and its list has the keyboard, and
    /// Windows does not call again then.
    /// </summary>
    private void Settled(object? sender, EventArgs e)
    {
        settle.Stop();
        var now = Native.GetForegroundWindow();
        if ((now != front || (ExplorerView.Is(now) && ExplorerView.List(now) == 0)) && ++looks < 4) Again();
        else front = now;
        Look();
    }

    /// <summary>
    /// Called once a second. Windows does not always tell that a window came back to the front, for example after
    /// a page of Windows itself closed, and the space bar would do nothing until the next click.
    /// </summary>
    public void Check()
    {
        if (window is null || settle.IsEnabled || Native.GetForegroundWindow() is not (not 0 and var now) || now == front) return;
        Note($"found {now:x} in front instead of {front:x}");
        front = now;
        looks = 0;
        Again();
        Look();
    }

#if DESKKITTY_TESTS
    /// <summary>As if another window were in front and Windows had not told that it is gone.</summary>
    public void Miss()
    {
        settle.Stop();
        front = 1;
        Look();
    }
#endif

    /// <summary>The keyboard, the window in front or the preview is another one than before.</summary>
    private void Look()
    {
        if (window is null) return;
        var explorer = ExplorerView.Is(front);
        uint process = 0;
        if (explorer) Native.GetWindowThreadProcessId(front, out process);
        Watch(process);
        var list = explorer ? ExplorerView.List(front) : 0;
        if (PreviewWindow.Shown is null) from = From.Nothing;
        // A name is written, or another window was opened.
        else if ((from == From.Explorer && list != source) || (from == From.Dock && !files.Open)) { PreviewWindow.Leave(); return; }
        else if (from == From.Dock && files.Aimed is { } other) Show(other);
        follow.IsEnabled = from == From.Explorer;
        if (from == From.Dock) Hold(Space, Escape, Up, Down, Enter);
        else if (from == From.Explorer) Hold(Space, Escape);
        else if (list != 0 || files.Aimed is not null) Hold(Space);
        else Hold();
        Note($"look {front:x} {(explorer ? "Explorer" : "other")} list {list:x} watched {watched} hook {focuses:x} from {from} keys {string.Join(" ", held)}");
    }

    /// <summary>Asks Windows to call when the keyboard goes to another part of Explorer, while Explorer is in front.</summary>
    private void Watch(uint process)
    {
        if (process == watched) return;
        if (focuses != 0) Native.UnhookWinEvent(focuses);
        watched = process;
        focuses = process == 0 ? 0 : Native.SetWinEventHook(0x8005, 0x8005, 0, called!, process, 0, 0); // EVENT_OBJECT_FOCUS
    }

    private void Hold(params byte[] keys)
    {
        foreach (var key in new List<byte>(held))
            if (Array.IndexOf(keys, key) < 0 && Native.UnregisterHotKey(window!.Handle, key)) held.Remove(key);
        const uint once = 0x4000;
        foreach (var key in keys)
            if (!held.Contains(key) && Native.RegisterHotKey(window!.Handle, key, key is Up or Down ? 0 : once, key)) held.Add(key);
    }

    private void Pressed(byte key)
    {
        if (from == From.Nothing)
        {
            if (key == Space) Open();
            return;
        }
        switch (key)
        {
            case Up: files.Go(-1); break;
            case Down: files.Go(1); break;
            case Enter when PreviewWindow.Shown is { } path: Finish(path); break;
            default: PreviewWindow.Leave(); break;
        }
    }

    private async void Open()
    {
        if (files.Aimed is { } path)
        {
            from = From.Dock;
            Show(path);
            return;
        }
        var list = ExplorerView.List(Native.GetForegroundWindow());
        if (list == 0) Pass();
        else if (!asking)
        {
            asking = true;
            var chosen = await ExplorerView.Ask(list);
            asking = false;
            Note($"space on {list:x}: {chosen ?? "nothing"}, now {ExplorerView.List(Native.GetForegroundWindow()):x}");
            if (window is null || PreviewWindow.Shown is not null) return;
            if (chosen is null) Pass();
            else if (ExplorerView.List(Native.GetForegroundWindow()) == list)
            {
                (from, source, missing) = (From.Explorer, list, 0);
                Show(chosen);
            }
        }
    }

    /// <summary>The key was not for the preview, so the window in front gets it.</summary>
    private void Pass()
    {
        Hold();
        Native.Press(Space);
        Look();
    }

    private void Show(string path)
    {
        var screen = files.Open ? files.Screen : null;
        if (screen is null)
        {
            Native.GetWindowRect(Native.GetForegroundWindow(), out var r);
            // The desktop is one window on all screens. There the pointer tells which one is used.
            Displays.Cursor(out var pointed);
            screen = ExplorerView.Desktop(Native.GetForegroundWindow()) ? pointed : Displays.At((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2) ?? pointed;
        }
        PreviewWindow.Show(path, screen, files.Open ? files.Top : double.MaxValue, Finish);
    }

    private void Finish(string path)
    {
        PreviewWindow.Leave();
        files.Close();
        Shell.Open(path);
    }

    /// <summary>The arrow keys go to Explorer. What it selects is shown.</summary>
    private async void Follow(object? sender, EventArgs e)
    {
        if (asking || from != From.Explorer) return;
        if (ExplorerView.List(Native.GetForegroundWindow()) != source)
        {
            PreviewWindow.Leave();
            return;
        }
        asking = true;
        var list = source;
        var chosen = await ExplorerView.Ask(list);
        asking = false;
        if (from != From.Explorer || list != source || PreviewWindow.Shown is null) return;
        // Nothing is selected for a moment while Explorer changes.
        missing = chosen is null ? missing + 1 : 0;
        if (missing > 2) PreviewWindow.Leave();
        else if (chosen is not null) Show(chosen);
    }

#if DESKKITTY_TESTS
    public string Held => string.Join(" ", held);
    public static readonly List<string> Notes = [];
#endif

    [System.Diagnostics.Conditional("DESKKITTY_TESTS")]
    private static void Note(string text)
    {
#if DESKKITTY_TESTS
        Notes.Add($"{DateTime.Now:ss.fff} {text}");
#endif
    }
}
