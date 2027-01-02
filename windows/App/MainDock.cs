using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// The Dock at the bottom of the main monitor. It takes the place of the taskbar, so it also has the
/// Start button and the open applications. The clock can be shown in the corner of the screen.
/// </summary>
internal sealed class MainDock
{
    public enum Kind { Start, App, Downloads, Bin, Rule }

    public sealed class Item(Kind kind, string name, string icon = "")
    {
        public Kind Kind => kind;
        public string Name => name;
        public string Icon => icon;
        /// <summary>What starts it. Empty for the parts that are not applications.</summary>
        public string Start { get; init; } = "";
        public DockTarget? App { get; init; }
        public bool Kept { get; init; }
        public List<nint> Windows { get; } = [];
        public DockSlot Slot { get; init; } = new(DockLayout.Icon, true);
    }

    // The proportions of the Dock of a Mac, in units of the largest size, measured from the bottom of the window.
    private const double Below = 6, Tall = 80, Lift = 16, Head = 80, Round = 24;
    /// <summary>Between the first icon and the end of the bar.</summary>
    public const double Pad = 16;
    /// <summary>What maximized windows leave free.</summary>
    public const double Drop = Below + Tall + 4;
    private const string BinFolder = "shell:RecycleBinFolder";
    private static Settings S => Settings.Now;

    private readonly WidgetWindow window;
    private readonly Face face;
    private readonly Strip strip;
    private readonly DockCorner corner;
    private readonly TopBar top;
    public TopBar TopBar => top;
    /// <summary>The windows of the application under the pointer.</summary>
    private readonly DockWindows list;
    private readonly DockFiles files;
    private readonly SystemStatus status = new();
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(42) };
    private readonly DispatcherTimer scan = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly int explorerStarted = Native.RegisterWindowMessageW("TaskbarCreated"), shellTells = Native.RegisterWindowMessageW("SHELLHOOK");
    /// <summary>Windows that asked for attention, such as a chat with a new message, and were not in front since.</summary>
    private readonly Dictionary<nint, Alert> asking = [];

    private sealed class Alert(nint window)
    {
        public nint Window => window;
        public ScaleTransform Size { get; } = Arrival();
        private (string Title, nint Large, nint Small) face = Face(window);

        /// <summary>Whether it has another title or icon than the last time.</summary>
        public bool Changed()
        {
            var last = face;
            face = Face(window);
            return face != last;
        }

        private static (string, nint, nint) Face(nint window) => (Apps.Title(window), Icon(window, 1), Icon(window, 0));

        // A program that hangs is not waited for.
        private static nint Icon(nint window, nint size) => Native.SendMessageTimeoutW(window, 0x7F, size, 0, 2, 60, out var icon) != 0 ? icon : 0;

        /// <summary>Since when it looks as if the application itself has stopped asking.</summary>
        public DateTime? Quiet { get; set; }
    }
    private readonly List<string> visitors = [];
    private List<string>? standard;
    private List<Item> items = [];
    private DisplayInfo screen = Displays.Primary;
    private ContextMenu? menu;
    /// <summary>The icon whose menu is open.</summary>
    private Item? asked;
    private double scale = 1, floor, open, swell;
    private double? pointer;
    /// <summary>The screen above the bar before a name or a grown icon covers it.</summary>
    private Shot? clean;
    private Scenery? behind;
    private DateTime covered;
    /// <summary>Only the top bar is there, without the Dock.</summary>
    private bool alone;
    private readonly DispatcherTimer calm = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private int calls;
    private bool running, animating, touching, wanted, binFull, bright;
    private string drawn = "";
    private DateTime? entered;
    private DateTime looked, last, until, judged, stirred, counted;
    private Native.POINT seen;
    private Vec? followed;
    /// <summary>The icon under the pointer, since when, and whether its list was closed by a click.</summary>
    private Item? aimed;
    private DateTime aimedAt, touched;
    private bool dismissed;
    /// <summary>When the list of downloads opened, and the window that was in front then.</summary>
    private DateTime filesAt;
    private nint filesFront;
    private int clicks;
    private bool reading;

    /// <summary>The widget editor needs the whole screen.</summary>
    public Func<bool> Paused { get; init; } = () => false;
    public Action Settled { get; init; } = () => { };
    public Action OpenKitty { get; init; } = () => { };
    /// <summary>The menu of DeskKitty, for the Windows button. The cat is in the taskbar, which is away.</summary>
    public Func<IEnumerable<object?>> KittyItems { get; init; } = () => [];
    /// <summary>The same with its first line, for the cat in the top bar.</summary>
    public Func<IEnumerable<object?>> KittyMenu { get; init; } = () => [];
    public WidgetWindow Window => window;
    public IReadOnlyList<Item> Items => items;
    public bool Visible => window.IsVisible && open > 0.5;

    public MainDock()
    {
        face = new(this) { AllowDrop = true };
        RenderOptions.SetBitmapScalingMode(face, BitmapScalingMode.HighQuality); // Icons would have rough edges.
        window = new("Dock", face, Level.Top);
        strip = new(window.Handle);
        corner = new(status) { Options = (over, at) => menu = Menus.OpenAbove(over, at, Scene(over.Window.Frame.X + at.X, over.Window.Frame.Y + at.Y, over.Clean), [.. Options(), Menus.Line(), Menus.Item("DeskKitty 메뉴…", OpenKitty)]) };
        top = new(status) { Options = () => [.. TopOptions(), Menus.Line(), Menus.Item("DeskKitty 메뉴…", OpenKitty)], Kitty = () => KittyMenu() };
        list = new()
        {
            Choose = h => { Dismiss(); Apps.Show(h); },
            Ask = () => { if (Aimed is >= 0 and var i) OpenMenu(i, 0); },
        };
        files = new() { Closed = () => { asked = null; face.InvalidateVisual(); } };
        HwndSource.FromHwnd(window.Handle)!.AddHook((nint _, int message, nint what, nint which, ref bool _) =>
        {
            if (message == shellTells) Told((int)what, which);
            if (message == explorerStarted && (running || alone))
            {
                strip.Forget();
                top.Forget();
                window.Dispatcher.BeginInvoke(Apply);
            }
            return IntPtr.Zero;
        });
        watch.Tick += (_, _) => Poll();
        scan.Tick += (_, _) => Look();
        calm.Tick += (_, _) => Calm();
    }

    public void Apply()
    {
        if (!S.BottomDock)
        {
            Rest(Bar);
            if (Bar) Alone();
            return;
        }
        (alone, calm.IsEnabled) = (false, false);
        if (S.DockTaskbar) Taskbar.Show(); else Taskbar.Hide();
        if (S.HideBin) DesktopBin.Hide(); else DesktopBin.Show();
        if (!running && S.DockItems is { } kept)
        {
            // Up to preview 16 the Dock lost an application when its shortcut on the desktop was deleted.
            List<string> own = [.. kept.Select(Apps.Own)];
            if (!own.SequenceEqual(kept))
            {
                S.DockItems = own;
                Settings.Save();
            }
        }
        if (!running) Native.RegisterShellHookWindow(window.Handle);
        running = true;
        screen = Displays.Primary;
        DockArt.Refresh(screen);
        Rebuild();
        Fit();
        top.Apply(screen, Bar);
        watch.Start();
        scan.Start();
        Poll();
    }

    /// <summary>The top bar with the taskbar of Windows. It needs much less than the Dock.</summary>
    private void Alone()
    {
        if (!alone) foreach (var (h, _) in Apps.Open()) if (Large(h)) large.Add(h);
        alone = true;
        screen = Displays.Primary;
        DockArt.Refresh(screen);
        top.Apply(screen, true);
        calls = 0;
        calm.Start();
        Calm();
    }

    private void Calm()
    {
        top.Look(Paused() || Covered, Topped, Named);
        if (calls++ % 3 != 0) return;
        DockArt.Refresh(screen);
        status.Refresh(DateTime.UtcNow, () => { if (alone) top.Update(); });
        top.Place();
    }

    public void Stop() => Rest(false);

    /// <param name="bar">The top bar stays where it is, so that no window moves twice.</param>
    private void Rest(bool bar)
    {
        standard = null; // The taskbar is shown now, so its applications can change.
        if (running)
        {
            running = false;
            Native.DeregisterShellHookWindow(window.Handle);
            asking.Clear();
            watch.Stop();
            scan.Stop();
            Animate(false);
            (open, swell, pointer, wanted) = (0, 0, null, false);
            list.Close();
            files.Close();
            aimed = null;
            window.SetVisible(false);
            corner.Show(0);
            strip.Release();
            Displays.Kept = 0;
        }
        if (!bar)
        {
            alone = false;
            calm.Stop();
            top.Apply(screen, false);
        }
        Taskbar.Show(); // Also after a crash of the previous run.
        DesktopBin.Show();
    }

    // Contents

    private List<string> Kept => S.DockItems ?? (standard ??= Apps.Standard());

    private void Keep(List<string>? list)
    {
        S.DockItems = list;
        Settings.Save();
        Rebuild();
        Fit();
    }

    public bool Holds(string item) => Kept.Any(k => Apps.Same(k, item));

    public void Add(string item, int? at = null)
    {
        item = Apps.Lasting(item);
        if (Holds(item)) return;
        item = Apps.Own(item);
        if (Holds(item)) return;
        List<string> list = [.. Kept];
        list.Insert(Math.Clamp(at ?? list.Count, 0, list.Count), item);
        Keep(list);
    }

    public void Remove(string item) => Keep([.. Kept.Where(k => !Apps.Same(k, item))]);

    private static nint Root(nint h) => Native.GetAncestor(h, 3);

    /// <summary>What Windows also tells the taskbar. A window that blinks there gets a red dot below its icon until it is in front.</summary>
    private void Told(int what, nint which)
    {
        const int front = 4, drawn = 6, high = 0x8000;
        if (what is not (front or front | high or drawn or drawn | high) || what == drawn && asking.Count == 0) return;
        var h = Root(which);
        asking.TryGetValue(h, out var known);
        switch (what)
        {
            case drawn | high:
                if (known is not null) known.Quiet = null;
                else if (h != 0 && h != Root(Native.GetForegroundWindow()))
                {
                    asking[h] = new(which);
                    face.InvalidateVisual();
                }
                break;
            case drawn:
                // Between two blinks, when the application stops it, for example because the message was read on a phone, and for a new title or icon.
                if (known?.Window == which && !known.Changed()) known.Quiet ??= DateTime.UtcNow;
                break;
            default:
                if (asking.Remove(h)) face.InvalidateVisual();
                break;
        }
    }

    /// <summary>Longer than between two blinks, which are 0.5 s apart unless Windows is set to a slower cursor.</summary>
    private static readonly TimeSpan Calmed = TimeSpan.FromSeconds(1.8);

    /// <summary>The dot swells once when it comes, so that it is noticed without anything that keeps moving.</summary>
    private static ScaleTransform Arrival()
    {
        var size = new ScaleTransform(1, 1);
        if (!SystemParameters.ClientAreaAnimation) return size;
        var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
        var grow = new DoubleAnimationUsingKeyFrames
        {
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(0.6, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                new EasingDoubleKeyFrame(1.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(180)), ease),
                new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(480)), ease),
            },
        };
        size.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        size.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        return size;
    }

    private ScaleTransform? Asks(Item item)
    {
        if (asking.Count > 0)
            foreach (var h in item.Windows)
                if (asking.TryGetValue(Root(h), out var size)) return size.Size;
        return null;
    }

    private void Rebuild()
    {
        if (asking.Count > 0)
        {
            var front = Root(Native.GetForegroundWindow());
            var now = DateTime.UtcNow;
            foreach (var h in asking.Where(a => a.Key == front || !Native.IsWindow(a.Key) || now - a.Value.Quiet > Calmed).Select(a => a.Key).ToList()) asking.Remove(h);
        }
        List<(nint Window, DockTarget App)> windows = Apps.Open();
        var next = new List<Item>
        {
            // It is not an application, so it is behind a line and stays in the middle of the bar while icons grow.
            new(Kind.Start, "Windows 시작") { Slot = new(DockLayout.Icon, false) },
            new(Kind.Rule, "") { Slot = new(1, false) },
        };
        foreach (var kept in Kept.Where(k => Apps.Exists(k) && !(Off && Apps.Same(k, dragged!))))
            next.Add(new(Kind.App, Apps.Name(kept), kept) { Start = kept, App = Apps.Target(kept), Kept = true });
        // Open applications that are not kept come after the others behind a line, in the order in which they were opened.
        var guests = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
        foreach (var (h, app) in windows)
        {
            if (next.FirstOrDefault(i => i.App?.Runs(app) == true) is { } known) known.Windows.Add(h);
            else
            {
                var start = Apps.Item(app);
                if (!guests.TryGetValue(start, out var guest))
                    guests[start] = guest = new(Kind.App, Apps.Name(start), start) { Start = start, App = app };
                guest.Windows.Add(h);
            }
        }
        visitors.RemoveAll(v => !guests.ContainsKey(v));
        visitors.AddRange(guests.Keys.Where(k => !visitors.Contains(k, StringComparer.OrdinalIgnoreCase)));
        if (visitors.Count > 0) next.Add(new(Kind.Rule, "") { Slot = new(1, false) });
        next.AddRange(visitors.Select(v => guests[v]));
        next.Add(new(Kind.Rule, "") { Slot = new(1, false) });
        if (S.DockDownloads) next.Add(new(Kind.Downloads, "다운로드", Shell.Downloads));
        next.Add(new(Kind.Bin, "휴지통", BinFolder));
        // Windows counts every deleted file for the answer.
        if ((DateTime.UtcNow - counted).TotalSeconds > 3)
        {
            counted = DateTime.UtcNow;
            var bin = new Native.SHQUERYRBINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.SHQUERYRBINFO>() };
            var full = Native.SHQueryRecycleBinW(null, ref bin) == 0 && bin.count > 0;
            if (full != binFull) DockArt.Forget(BinFolder);
            binFull = full;
        }
        items = next;
        var look = string.Join('|', items.Select(i => $"{i.Kind}{i.Start}{i.Windows.Count > 0}{Asks(i) is not null}"))
            + $"{DateTime.Now:yyyyMMddHHmm}{binFull}{status.Network}{status.Muted}{status.Battery}{status.Charging}";
        if (look == drawn) return;
        drawn = look;
        face.InvalidateVisual();
        corner.Update();
    }

    private void Look()
    {
        if (dragged is not null) return;
        var before = Total;
        Rebuild();
        if (DockArt.Refresh(screen))
        {
            Fit(); // Also chooses the color of the marks.
            corner.Update();
        }
        status.Refresh(DateTime.UtcNow, () => { if (running) { Rebuild(); Fit(); } });
        // Other bars and the taskbar can change the free space at any time.
        if (before != Total || Reserve() != floor) Fit();
        top.Place();
    }

    // Place

    private double Total => DockLayout.Total([.. items.Select(i => i.Slot)]);
    private double Wide => window.Frame.W / scale;
    private double High => window.Frame.H / scale;
    private double Left => (Wide - Total) / 2;
    public (double X, double W)[] Slots => DockLayout.Place([.. items.Select(i => i.Slot)], Left, pointer, swell);

    /// <summary>The taskbar has its own clock.</summary>
    private static bool Clock => S.DockClock && !S.DockTaskbar && !Bar;
    private static bool Bar => Replaces ? S.TopBar : S.TopBarAlone;
    /// <summary>The Dock is in the place of the taskbar.</summary>
    private static bool Replaces => S.BottomDock && !S.DockTaskbar;

    /// <summary>For the menus: with and without the taskbar it is remembered separately.</summary>
    public static bool BarOn
    {
        get => Bar;
        set { if (Replaces) S.TopBar = value; else S.TopBarAlone = value; }
    }

    private double Reserve()
    {
        Displays.Kept = Yields ? Drop * scale : 0;
        if (!S.DockAutoHide && !Yields) return strip.Hold(screen, Drop * scale);
        strip.Release();
        return Taskbar.Away ? screen.Frame.Bottom : screen.Work.Bottom;
    }

    private void Fit()
    {
        var total = Total + 2 * Pad;
        // A full Dock is a little smaller, so that its ends stay on the screen while icons grow.
        // It is in the middle of the screen, or beside the clock when it does not fit there.
        var grown = total + (S.DockGrow ? 2 * DockLayout.Spread : 0);
        var right = screen.Frame.Right - (Clock ? corner.Room : 0) - 8;
        scale = Math.Min(S.DockSize / 100.0, (right - screen.Frame.X - 8) / grown);
        floor = Reserve();
        var middle = Math.Min(screen.Frame.MidX, right - grown * scale / 2);
        var w = Math.Min(2 * (middle - screen.Frame.X), (total + 190) * scale);
        var h = (Below + Tall + Head) * scale;
        window.Place(new(middle - w / 2, floor - h, w, h));
        var bar = new Rect(middle - total * scale / 2, floor - (Below + Tall) * scale, total * scale, Tall * scale);
        bright = DockArt.Bright(bar, new(screen.Frame.X, screen.Frame.Y, screen.Frame.W, screen.Frame.H));
        corner.Place(screen, floor, floor - (Below + Tall / 2) * scale);
        face.InvalidateVisual();
    }

    // Movement

    private void Poll()
    {
        Taskbar.Keep();
        if (animating) return;
        var now = DateTime.UtcNow;
        Native.GetCursorPos(out var p);
        var still = p.X == seen.X && p.Y == seen.Y && open == (wanted ? 1 : 0) && swell == 0 && !touching && !((S.DockAutoHide || Aside) && wanted)
            && !list.Open && !Asking && dragged is null && entered is null;
        // Nothing happens most of the time. Another application can still fill the screen.
        if (still && (now - judged).TotalSeconds < 0.25) return;
        if ((now - looked).TotalSeconds >= 0.25)
        {
            looked = now;
            top.Look(Paused() || Covered, Topped, Named);
        }
        (seen, judged) = (p, now);
        Step(now);
    }

    /// <summary>The application of a window or of the one that opened it.</summary>
    private string? Named(nint h)
    {
        var owner = Native.GetAncestor(h, 3);
        if (items.Find(i => i.Windows.Contains(h) || i.Windows.Contains(owner)) is { } item) return item.Name;
        return Apps.Class(h) is "Progman" or "WorkerW" ? "바탕 화면" : null;
    }

    private void Rendered(object? sender, EventArgs e) => Step(DateTime.UtcNow);

    private void Animate(bool on)
    {
        if (on == animating) return;
        animating = on;
        if (on) CompositionTarget.Rendering += Rendered;
        else CompositionTarget.Rendering -= Rendered;
    }

    private void Step(DateTime now)
    {
        Native.GetCursorPos(out var p);
        Vec? at = Displays.At(p.X, p.Y) is { } d && d.Id == screen.Id ? screen.ToLayout(p.X, p.Y) : null;
        Track(at, now, Native.Pressing(1));
    }

    /// <summary>One frame. <paramref name="at"/> is null while the pointer is on another monitor.</summary>
    public void Track(Vec? at, DateTime now, bool pressed = false)
    {
        var elapsed = Math.Clamp((now - last).TotalSeconds, 0, 0.05);
        last = now;
        if (Asking || dragged is not null || Paused()) list.Close();
        if (Elsewhere(at, pressed)) files.Close();
        var busy = Asking || dragged is not null || list.Open;
        wanted = Wanted(at, now, pressed, busy);
        if (wanted && !window.IsVisible)
        {
            Look();
            face.InvalidateVisual();
            window.SetVisible(true);
            window.Raise();
        }
        var over = false;
        // On the way from the icon to the list and in it, the icon stays as it is.
        var held = wanted && list.Open && at is { } t && list.Covers(t, floor - (Below + Tall) * scale);
        if (held) over = true;
        else if (wanted && open > 0.5 && !Asking && at is { } q)
        {
            var slots = Slots;
            var (x, y) = ((q.X - window.Frame.X) / scale, (q.Y - window.Frame.Y) / scale);
            over = (dragged is not null && !Off) || (dragged is null && x > slots[0].X - Pad && x < slots[^1].X + slots[^1].W + Pad
                && y >= High - Below - Tall - (swell > 0.1 ? 34 : 0) && q.Y <= floor + 1);
            if (over) pointer = x;
        }
        if (over) touched = now;
        else if (wanted && list.Open && (now - touched).TotalSeconds < 0.25) over = held = true; // The pointer may come back.
        if (over && (now - covered).TotalSeconds > 0.12)
        {
            clean = Shot.Take(screen, new(window.Frame.X, window.Frame.Y, window.Frame.W, Head * scale));
            behind = clean?.Behind(clean.X, clean.Y, clean.W * 2, clean.H * 2, Bubble.Blur * scale * screen.Scale);
        }
        if (over || swell > 0 || Asking) covered = now;
        var (oldOpen, oldSwell) = (open, swell);
        open = Near(open, wanted ? 1 : 0, elapsed, 13);
        swell = Near(swell, over && S.DockGrow ? 1 : 0, elapsed, 16);
        if (swell == 0 && !over) pointer = null;
        var hover = held ? Aimed : over ? Hit((at!.Value.X - window.Frame.X) / scale) : -1;
        face.Hover = hover >= 0 && items[hover].Kind != Kind.Rule ? hover : -1;
        Aim(hover, now);
        if (open == 0 && !wanted) window.SetVisible(false);
        corner.OverWindows = S.DockAutoHide || Aside;
        corner.Show(Clock ? open : 0);
        touching = over;
        if (at != followed) (followed, stirred) = (at, now);
        var moving = over && (now - stirred).TotalSeconds < 0.4; // A pointer that rests on the Dock costs nothing.
        if (moving || open != oldOpen || swell != oldSwell) face.InvalidateVisual();
        Animate(running && (moving || open != (wanted ? 1 : 0) || swell != (over && S.DockGrow ? 1 : 0)));
    }

    private int Aimed => items.FindIndex(i => Alike(aimed, i));

    /// <summary>Shows the windows of an application with more than one while the pointer is on its icon.</summary>
    private void Aim(int hover, DateTime now)
    {
        if (hover < 0 || items[hover] is not { Kind: Kind.App } item || dragged is not null || Asking)
        {
            aimed = null;
            Unlist();
            return;
        }
        if (!Alike(aimed, item)) (aimed, aimedAt, dismissed) = (item, now, false);
        var windows = item.Windows.Where(Native.IsWindow).ToList();
        if (windows.Count < 2 || dismissed) Unlist();
        // Not while the pointer only passes. Once a list is open, the next one comes at once.
        else if (list.Open || (now - aimedAt).TotalSeconds > 0.2)
        {
            var was = list.Open;
            var (x, w) = Slots[hover];
            var rest = DockLayout.Place([.. items.Select(i => i.Slot)], Left, null, 0)[hover];
            var top = floor - (Below + Lift + DockLayout.Icon + (S.DockGrow ? DockLayout.Swell : 0) + 3) * scale;
            list.Show(screen, item.Name, windows, window.Frame.X + (x + w / 2) * scale, window.Frame.X + (rest.X + rest.W / 2) * scale, top, () => Above(DockWindows.Tallest));
            if (!was) face.InvalidateVisual();
        }
    }

    /// <summary>The screen above the bar before a list covers it, without the name.</summary>
    private Shot? Above(double tall)
    {
        var high = Math.Min(tall + 40, floor - screen.Frame.Y);
        var shot = Shot.Take(screen, new(window.Frame.X - 200, floor - (Below + Tall) * scale - high, window.Frame.W + 400, high));
        if (clean is not null) shot?.Put(clean);
        return shot;
    }

    public DockFiles Files => files;

    /// <summary>A menu or the list of downloads is open. The icons are small meanwhile.</summary>
    private bool Asking => menu?.IsOpen == true || files.Open;

    /// <summary>Something else was clicked or came to the front, which closes the list of downloads.</summary>
    private bool Elsewhere(Vec? at, bool pressed)
    {
        Native.Pressing(2);
        var clicked = pressed || Native.Clicks != clicks;
        clicks = Native.Clicks;
        if (!files.Open || files.Dragging) return false;
        if (Paused() || !items.Exists(i => i.Kind == Kind.Downloads)) return true;
        if (Native.GetForegroundWindow() is not 0 and var front && front != filesFront) return true;
        if (!clicked) return false;
        if (at is { } over && PreviewWindow.Covers(over)) return false;
        // The Dock itself closes it when it gets the click, because another click on the folder must not open it again.
        return at is not { } p || !files.Covers(p, floor) && !(p.Y >= floor - (Below + Tall) * scale && p.X >= window.Frame.X && p.X <= window.Frame.Right);
    }

    private async void OpenFiles()
    {
        if (reading) return;
        reading = true;
        try
        {
            var (found, icons, drawn) = await DockFiles.Read(Shell.Downloads);
            var i = items.FindIndex(n => n.Kind == Kind.Downloads);
            if (i < 0 || !running || !wanted || menu?.IsOpen == true) return;
            var rest = DockLayout.Place([.. items.Select(n => n.Slot)], Left, null, 0)[i];
            (asked, filesAt, filesFront) = (items[i], DateTime.UtcNow, Native.GetForegroundWindow());
            files.Show(screen, found, icons, drawn, window.Frame.X + (rest.X + rest.W / 2) * scale, floor - (Below + Tall) * scale - 1, () => Above(DockFiles.Tallest));
            face.InvalidateVisual();
        }
        finally { reading = false; }
    }

    private void Unlist()
    {
        if (!list.Open) return;
        list.Close();
        face.InvalidateVisual();
    }

    /// <summary>The list stays away until the pointer has left the icon.</summary>
    private void Dismiss()
    {
        dismissed = true;
        Unlist();
    }

    private static double Near(double value, double goal, double elapsed, double speed)
    {
        if (!SystemParameters.ClientAreaAnimation) return goal;
        value += (goal - value) * (1 - Math.Exp(-elapsed * speed));
        return Math.Abs(goal - value) < 0.004 ? goal : value;
    }

    private bool Wanted(Vec? at, DateTime now, bool pressed, bool busy)
    {
        if (!running || Paused()) return false;
        if (busy && wanted) return true;
        if (!S.DockAutoHide && !Aside && !Covered) return true;
        var full = Covered;
        if (full && !S.DockFullScreen) { entered = null; return false; }
        full |= Desk.Bare(Native.GetForegroundWindow());
        if (wanted)
        {
            if (at is { } p && p.Y > floor - 135 * scale) until = now.AddSeconds(0.35);
            return now < until;
        }
        // Dragging a window or selecting text to the edge must not open it.
        var edge = !pressed && at is { } q && q.Y >= floor - 3 && (Taskbar.Away || q.Y < floor + 2);
        if (!edge) { entered = null; return false; }
        entered ??= now;
        // Many games look like a video to Windows, and there the pointer often touches the edge for a moment.
        if ((now - entered.Value).TotalSeconds < (full ? 0.5 : 0.14)) return false;
        if (Native.SHQueryUserNotificationState(out var state) == 0 && state is 3 or 4 || full && Native.PointerTaken) return false; // A game or a presentation.
        until = now.AddSeconds(0.65);
        return true;
    }

    private bool Covered => Desk.Fills(Native.GetForegroundWindow(), screen);

    /// <summary>The Dock keeps no place of its own and goes away for a window that needs it. With the taskbar both keep their places.</summary>
    private static bool Yields => S.DockYield && !S.DockAutoHide && Replaces && Taskbar.Away;

    /// <summary>The top bar is an empty black strip above a maximized window.</summary>
    private static bool TopYields => S.TopBarYield && Bar;

    /// <summary>Whether a window needs the place of the Dock, and whether a maximized one is below the top bar.</summary>
    private (bool Low, bool High) aside;
    private DateTime weighed;
    /// <summary>Without the Dock nobody lists the windows, so the large ones are remembered when they are in front.</summary>
    private readonly HashSet<nint> large = [];

    private void Weigh()
    {
        var now = DateTime.UtcNow;
        if ((now - weighed).TotalSeconds < 0.25) return;
        weighed = now;
        var front = Native.GetForegroundWindow();
        if (alone)
        {
            large.RemoveWhere(h => !Native.IsWindow(h));
            if (Large(front)) large.Add(front);
        }
        aside = (Yields && Reached(front, false), TopYields && Reached(front, true));
    }

    /// <summary>A maximized window, or one at a side of the screen, reaches down to the Dock.</summary>
    private bool Aside
    {
        get
        {
            if (!Yields) return false;
            Weigh();
            return aside.Low;
        }
    }

    /// <summary>A maximized window is below the top bar.</summary>
    private bool Topped
    {
        get
        {
            if (!TopYields) return false;
            Weigh();
            return aside.High;
        }
    }

    private bool Reached(nint front, bool top)
    {
        if (Reaches(front, top)) return true;
        // Also behind a smaller window, so that the Dock does not come and go with every dialog.
        var found = (alone ? large : items.SelectMany(i => i.Windows)).Where(h => Reaches(h, top)).ToList();
        if (found.Count == 0) return false;
        // "Show desktop" does not put them away, but raises the desktop above them.
        var order = Desk.Order();
        var desktop = order.IndexOf(Desk.Host);
        return found.Exists(h => order.IndexOf(h) is >= 0 and var i && (desktop < 0 || i < desktop));
    }

    private static bool Large(nint h) => h != 0 && (Native.IsZoomed(h) || Arranged(h));

    private bool Reaches(nint h, bool top)
    {
        if (!Large(h) || !Native.IsWindowVisible(h) || Native.IsIconic(h) || !Native.GetWindowRect(h, out var r)) return false;
        if (top)
        {
            if (!Native.IsZoomed(h)) return false;
            var (left, _, wide, _) = screen.ToPixels(screen.Frame);
            var (_, edge, _, high) = screen.ToPixels(this.top.Window.Frame);
            edge += high;
            return r.Left < left + wide - 16 && r.Right > left + 16 && r.Top <= edge + 2 && r.Bottom > edge + 100 && !Apps.Cloaked(h);
        }
        var half = (Total / 2 + Pad) * scale;
        var (x, y, w, tall) = screen.ToPixels(new(window.Frame.MidX - half, floor - Drop * scale, 2 * half, Drop * scale));
        // A window on a monitor below begins at the edge, one on a monitor beside it only touches this one.
        return r.Left < x + w && r.Right > x && r.Top < y && r.Bottom >= y + tall - 2 && !Apps.Cloaked(h);
    }

    private static bool Arranged(nint h)
    {
        try { return Native.IsWindowArranged(h); }
        catch (EntryPointNotFoundException) { return false; }
    }

    /// <summary>The item at a horizontal position, with half of the gap on both sides.</summary>
    public int Hit(double x) => Array.FindIndex(Slots, s => x >= s.X - DockLayout.Gap / 2 && x < s.X + s.W + DockLayout.Gap / 2);

    /// <summary>The middle between the lower and the upper edge of the bar at an item.</summary>
    private Point Heart(int i, (double X, double W)[] slots) => new(slots[i].X + slots[i].W / 2, High - Below - Tall / 2);

    // Actions

    private void Click(int i)
    {
        var item = items[i];
        Dismiss();
        if (files.Open)
        {
            // Many people click a folder twice.
            if (item.Kind == Kind.Downloads && (DateTime.UtcNow - filesAt).TotalSeconds < 0.5) return;
            files.Close();
            if (item.Kind == Kind.Downloads) return;
        }
        switch (item.Kind)
        {
            case Kind.Start: Native.Press(0x5B); break;
            case Kind.Downloads: OpenFiles(); break;
            case Kind.Bin: Shell.Open(BinFolder); break;
            case Kind.App: Switch(item); break;
        }
    }

    /// <summary>Start it, bring it to the front, go to its next window or put it away.</summary>
    private static void Switch(Item item)
    {
        var windows = item.Windows.Where(Native.IsWindow).ToList();
        var front = Native.GetForegroundWindow();
        if (windows.Count == 0) Shell.Open(item.Start);
        else if (!windows.Contains(front)) Apps.Show(windows.FirstOrDefault(h => !Native.IsIconic(h), windows[0]));
        else if (windows.Count > 1) Apps.Show(windows[^1]); // The list goes from front to back.
        else Native.ShowWindowAsync(front, 6);
    }

    private void OpenMenu(int i, double x)
    {
        var item = i >= 0 ? items[i] : null;
        var (listed, filed) = (list.Clean, files.Clean);
        Unlist();
        files.Close();
        // Icons are small again while a menu is open.
        if (item is not (null or { Kind: Kind.Rule }) && DockLayout.Place([.. items.Select(n => n.Slot)], Left, null, 0)[i] is var rest) x = rest.X + rest.W / 2;
        var at = new Point(x * scale, (High - Below - Tall) * scale - 1);
        menu = Menus.OpenAbove(face, at, Scene(window.Frame.X + at.X, window.Frame.Y + at.Y, listed, filed, clean), item?.Kind switch
        {
            Kind.Start => [.. StartMenu()],
            Kind.App => AppMenu(item),
            Kind.Bin => [Menus.Item("열기", () => Shell.Open(BinFolder)), Menus.Item("휴지통 비우기…", () => Native.SHEmptyRecycleBinW(0, null, 0), enabled: binFull)],
            _ => [.. Options(), Menus.Line(), Menus.Item("DeskKitty 메뉴…", OpenKitty)],
        });
        asked = item;
        menu.Closed += (sender, _) =>
        {
            if (sender != menu) return; // Another one is already open.
            asked = null;
            face.InvalidateVisual();
        };
        face.InvalidateVisual();
    }

    /// <summary>The screen where a menu and what opens beside it can be, without the name that is shown now.</summary>
    private Shot? Scene(double x, double y, params Shot?[] clean)
    {
        var shot = Shot.Take(screen, new(x - 560, y - 860, 1400, 870));
        foreach (var part in clean) if (part is not null) shot?.Put(part);
        return shot;
    }

    /// <summary>The list is made again all the time, so the items themselves are different.</summary>
    private static bool Alike(Item? a, Item b) => a is not null && a.Kind != Kind.Rule && a.Kind == b.Kind && a.Start == b.Start;

    private IEnumerable<object?> StartMenu() => [.. Power(), Menus.Line(), Menus.Group("DeskKitty", Icon.Cat, KittyItems())];

    public static IEnumerable<object?> Power()
    {
        static void Sure(string title, string accept, string command)
        {
            if (Sheet.Confirm(title, "저장하지 않은 작업이 있으면 먼저 저장하세요.", accept)) Shell.Open(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), command, hidden: true);
        }
        // What is used most is at the top. A click on the button opens the Start menu, so that is not here.
        yield return Menus.Item("전원 끄기…", () => Sure("PC를 끌까요?", "전원 끄기", "/s /hybrid /t 0"), icon: Icon.Power);
        yield return Menus.Group("잠금, 절전, 다시 시작", Icon.Moon,
            Menus.Item("잠금", () => Native.LockWorkStation(), icon: Icon.Lock),
            Menus.Item("절전", () => Native.SetSuspendState(false, false, false), icon: Icon.Moon),
            Menus.Item("다시 시작…", () => Sure("PC를 다시 시작할까요?", "다시 시작", "/r /t 0"), icon: Icon.Restart),
            Menus.Item("로그아웃…", () => Sure("로그아웃할까요?", "로그아웃", "/l"), icon: Icon.Leave));
        yield return Menus.Line();
        yield return Menus.Item("빠른 설정 (와이파이, 소리)", () => Native.Press(0x5B, 0x41), icon: Icon.Wireless);
        yield return Menus.Item("Windows 설정", () => Shell.Open("ms-settings:"), icon: Icon.Gear);
        yield return Menus.Item("알림과 달력", () => Shell.Open("ms-actioncenter:"), icon: Icon.Bell);
        yield return Menus.Item("작업 관리자", () => Shell.Open(Path.Combine(Environment.SystemDirectory, "taskmgr.exe")), icon: Icon.Pulse);
    }

    private IEnumerable<object?> AppMenu(Item item)
    {
        var windows = item.Windows.Where(Native.IsWindow).ToList();
        var front = Native.GetForegroundWindow();
        foreach (var h in windows)
        {
            var title = Apps.Title(h);
            yield return Menus.Item(title.Length > 44 ? title[..43] + "…" : title.Length == 0 ? item.Name : title, () => Apps.Show(h), h == front);
        }
        if (windows.Count > 0) yield return Menus.Line();
        yield return item.Kept ? Menus.Item("Dock에서 제거", () => Remove(item.Start)) : Menus.Item("Dock에 추가", () => Add(item.Start));
        yield return Menus.Group("Dock 설정", Options());
        yield return Menus.Line();
        yield return Menus.Item(windows.Count > 0 ? "새로 열기" : "열기", () => Shell.Open(item.Start));
        if (windows.Count > 0) yield return Menus.Item(windows.Count > 1 ? "창 모두 닫기" : "닫기", () =>
        {
            foreach (var h in windows) Native.PostMessageW(h, 0x10, 0, 0);
        });
    }

    private void Set(Action edit)
    {
        edit();
        Settings.Save();
        Apply();
        Settled();
    }

    private IEnumerable<object?> TopOptions()
    {
        yield return Menus.Item("Windows 설정", () => Shell.Open("ms-settings:"), icon: Icon.Gear);
        yield return Menus.Item("작업 관리자", () => Shell.Open(Path.Combine(Environment.SystemDirectory, "taskmgr.exe")), icon: Icon.Pulse);
        yield return Menus.Line();
        yield return Menus.Item("창을 최대화하면 상단 바를 검은 줄로", () => Set(() => S.TopBarYield = !S.TopBarYield), S.TopBarYield);
        yield return Menus.Item("상단 바 끄기", () => Set(() => BarOn = false));
    }

    public IEnumerable<object?> Options()
    {
        yield return Menus.Item("앱 추가…", () => AppPicker.Open(new("Dock", Holds, i => Add(i), Remove), screen));
        yield return Menus.Item("앱 구성을 처음으로 되돌리기", () => { standard = null; Keep(null); }, enabled: S.DockItems is not null);
        yield return Menus.Line();
        yield return Menus.Item("Dock 자동으로 숨기기", () => Set(() => S.DockAutoHide = !S.DockAutoHide), S.DockAutoHide);
        yield return Menus.Item("창을 최대화하면 Dock 숨기기", () => Set(() => S.DockYield = !S.DockYield), S.DockYield, enabled: !S.DockAutoHide && !S.DockTaskbar);
        yield return Menus.Item("전체 화면에서도 Dock 열기", () => Set(() => S.DockFullScreen = !S.DockFullScreen), S.DockFullScreen);
        yield return Menus.Item("아이콘 확대 효과", () => Set(() => S.DockGrow = !S.DockGrow), S.DockGrow);
        yield return Menus.Item("다운로드 폴더 보이기", () => Set(() => S.DockDownloads = !S.DockDownloads), S.DockDownloads);
        yield return Menus.Item("바탕 화면 휴지통 숨기기", () => Set(() => S.HideBin = !S.HideBin), S.HideBin);
        yield return Menus.Item("상단 바 보이기", () => Set(() => BarOn = !BarOn), BarOn);
        yield return Menus.Item("구석에 시계와 인터넷 보이기", () => Set(() => S.DockClock = !S.DockClock), S.DockClock, enabled: !S.DockTaskbar && !S.TopBar);
        yield return Menus.Item("Windows 작업 표시줄 보이기", () => Set(() => S.DockTaskbar = !S.DockTaskbar), S.DockTaskbar);
        yield return Menus.Group("Dock 크기", new[] { ("작게", 70), ("중간", 85), ("크게", 100) }.Select(o =>
            (object)Menus.Item(o.Item1, () => Set(() => S.DockSize = o.Item2), S.DockSize == o.Item2)));
        yield return Menus.Line();
        yield return Menus.Item("Dock 끄기", () => Set(() => S.BottomDock = false));
    }

    // Order

    private string? dragged;
    /// <summary>The icon under the pointer after it was dragged off the Dock.</summary>
    private WidgetWindow? loose;
    private bool Off => loose is not null;

    /// <summary>Kept applications change places while one of them is dragged. Far above the Dock it leaves.</summary>
    /// <param name="y">How far the pointer is above the bar.</param>
    private void Drag(Item icon, double x, double y)
    {
        var item = icon.Start;
        dragged = item;
        // The way back is a little longer, so that it does not flicker at the border.
        if (y > (Off ? 40 : 60) || (Off && x < 0) || (Off && x > Wide))
        {
            if (!Off)
            {
                loose = new("Dock 앱", new Loose(icon), Level.Top) { Transient = true };
                loose.PassThrough(true);
                Rebuild();
                Fit();
            }
            Native.GetCursorPos(out var p);
            if (Displays.At(p.X, p.Y) is not { } d) return;
            var at = d.ToLayout(p.X, p.Y);
            loose!.Place(new(at.X - Loose.W / 2, at.Y - Loose.H + Loose.Size / 2, Loose.W, Loose.H));
            loose.SetVisible(true);
            return;
        }
        if (Off) Back();
        var over = Hit(x);
        if (over < 0 || items[over] is not { Kept: true } other || Apps.Same(other.Start, item)) return;
        List<string> list = [.. Kept];
        int from = list.FindIndex(k => Apps.Same(k, item)), to = list.IndexOf(other.Start);
        if (from < 0 || to < 0) return;
        list.RemoveAt(from);
        list.Insert(to, item);
        S.DockItems = list;
        Rebuild();
    }

    private void Back()
    {
        loose?.Close();
        loose = null;
        Rebuild();
        Fit();
    }

    /// <summary>Only letting go removes an application. When something else takes the mouse away, it returns.</summary>
    private void Dropped(bool letGo)
    {
        if (dragged is not { } item) return;
        var gone = Off && letGo;
        dragged = null;
        if (Off) Back();
        if (gone) Remove(item); else Settings.Save();
    }

    private sealed class Loose(Item item) : FrameworkElement
    {
        public const double W = 120, H = 116, Size = 60;
        private readonly Pane label = new();

        protected override void OnRender(DrawingContext g)
        {
            var r = new Rect((W - Size) / 2, H - Size, Size, Size);
            if (DockArt.Tile(item.Icon) is { } image) g.DrawImage(image, r);
            else g.Pill(r, Size * DockArt.Corner, Paint.Brush(Paint.White, 0.6));
            Bubble.Label(g, label, null, new(), VisualTreeHelper.GetDpi(this).DpiScaleX, W, "제거", W / 2, H - Size - 3);
        }
    }

    private sealed class Face(MainDock dock) : Tile("Dock")
    {
        private readonly GlassBar bar = new();
        private readonly Pane name = new();
        private int hover = -1;
        private Item? pressed;
        private Point start;
        private bool moved, held;

        public int Hover
        {
            get => hover;
            set
            {
                if (hover == value) return;
                hover = value;
                InvalidateVisual();
            }
        }

        private double X(Point p) => p.X / dock.scale;

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            start = e.GetPosition(this);
            (pressed, moved) = (dock.Hit(X(start)) is >= 0 and var i ? dock.items[i] : null, false);
            held = true;
            InvalidateVisual();
            base.OnMouseLeftButtonDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || pressed is not { Kept: true }) return;
            var p = e.GetPosition(this);
            if (!moved && Math.Abs(p.X - start.X) < 10 && Math.Abs(p.Y - start.Y) < 14) return;
            moved = true;
            dock.Drag(pressed, X(p), dock.High - Below - Tall - p.Y / dock.scale);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            dock.Dropped(true);
            base.OnMouseLeftButtonUp(e);
            (pressed, moved) = (null, false);
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            dock.Dropped(false);
            held = false;
            InvalidateVisual();
        }

        protected override void OnClick(Point p)
        {
            if (moved) return;
            if (dock.Hit(X(p)) is not (>= 0 and var i))
            {
                dock.files.Close();
                return;
            }
            // The list may have changed between pressing and letting go.
            if (pressed is { } first && (first.Kind != dock.items[i].Kind || first.Start != dock.items[i].Start)) return;
            dock.Click(i);
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            e.Handled = true;
            var x = X(e.GetPosition(this));
            dock.OpenMenu(dock.Hit(x), x);
        }

        private static readonly string[] Kinds = [".exe", ".lnk", ".url", ".appref-ms"];

        private static List<string> Programs(DragEventArgs e) => e.Data.GetData(DataFormats.FileDrop) is string[] files
            ? [.. files.Where(f => Kinds.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))] : [];

        protected override void OnDragOver(DragEventArgs e)
        {
            e.Effects = Programs(e).Count > 0 ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        }

        protected override void OnDrop(DragEventArgs e)
        {
            e.Handled = true;
            var over = dock.Hit(X(e.GetPosition(this)));
            int? at = over >= 0 && dock.items[over] is { Kept: true } next ? dock.Kept.IndexOf(next.Start) : null;
            foreach (var file in Programs(e)) dock.Add(file, at);
        }

        private static readonly Brush Glow = Glowing();

        private static Brush Glowing()
        {
            static Color Red(byte a) => Color.FromArgb(a, 0xff, 0x3b, 0x30);
            var glow = new RadialGradientBrush { GradientStops = { new(Red(190), 0.3), new(Red(70), 0.6), new(Red(0), 1) } };
            glow.Freeze();
            return glow;
        }

        /// <summary>Below an open application. It is red and glows while a window asks for attention.</summary>
        private static void Dot(DrawingContext g, Point at, int ink, ScaleTransform? asks)
        {
            if (asks is null)
            {
                g.DrawEllipse(Paint.Brush(ink), null, at, 2, 2);
                return;
            }
            g.PushTransform(new TranslateTransform(at.X, at.Y));
            g.PushTransform(asks);
            g.DrawEllipse(Glow, null, new(), 8, 8);
            g.DrawEllipse(Paint.Brush(0xff3b30), null, new(), 3.2, 3.2);
            g.Pop();
            g.Pop();
        }

        /// <summary>It is pressed or its menu is open, so it is darker.</summary>
        private bool Down(int i, Item item) => Alike(dock.asked, item) || (held && !moved && hover == i && Alike(pressed, item));

        protected override void OnRender(DrawingContext g)
        {
            if (dock.items.Count == 0 || dock.open == 0) return;
            var slots = dock.Slots;
            var bottom = dock.High - Below;
            g.PushTransform(new ScaleTransform(dock.scale, dock.scale));
            g.PushTransform(new TranslateTransform(0, (1 - dock.open) * (Tall + Below + 4)));
            var (left, top, _, _) = dock.screen.ToPixels(dock.window.Frame);
            var (origin, scale) = (new Point(left, top), dock.scale * dock.screen.Scale);
            bar.Draw(g, origin, scale, new(slots[0].X - Pad, bottom - Tall, slots[^1].X + slots[^1].W - slots[0].X + 2 * Pad, Tall), Round, dock.Wide);
            var ink = dock.bright ? 0x1b2130 : Paint.White;
            for (var i = 0; i < slots.Length; i++)
            {
                var (x, w) = slots[i];
                var item = dock.items[i];
                var r = new Rect(x, bottom - Lift - w, w, w);
                switch (item.Kind)
                {
                    case Kind.Rule: g.Pill(new(x, bottom - Tall / 2 - 30, 1, 60), 0.5, Paint.Brush(ink, 0.34)); break;
                    case Kind.Start:
                        if (hover == i) g.Pill(r, w * DockArt.Corner, Paint.Brush(ink, 0.13)); // It does not grow, so this shows that it can be clicked.
                        DockArt.Start(g, dock.Heart(i, slots), scale, ink, Down(i, item) ? 0.5 : 0.95);
                        break;
                    default:
                        if ((item.Kind == Kind.App ? DockArt.Tile(item.Icon) : DockArt.Alone(item.Icon)) is { } image) g.DrawImage(image, r);
                        else
                        {
                            g.Pill(r, w * DockArt.Corner, Paint.Brush(Paint.White, 0.2));
                            g.Label(item.Name[..1], x + w / 2, r.Y + r.Height / 2, w * 0.4, FontWeights.Bold, align: TextAlignment.Center);
                        }
                        if (item.Windows.Count > 0) Dot(g, new(x + w / 2, bottom - 6), ink, dock.Asks(item));
                        break;
                }
                if (item.Kind != Kind.Start && Down(i, item))
                {
                    var icon = item.Kind == Kind.App ? DockArt.Tile(item.Icon) : DockArt.Alone(item.Icon);
                    if (icon is not null) g.PushOpacityMask(new ImageBrush(icon));
                    g.DrawRectangle(Paint.Brush(0x000000, 0.42), null, r);
                    if (icon is not null) g.Pop();
                }
            }
            if (hover >= 0 && hover < slots.Length && !dock.list.Open) Bubble.Label(g, name, dock.behind, origin, scale, dock.Wide, dock.items[hover].Name, slots[hover].X + slots[hover].W / 2,
                bottom - (dock.items[hover].Kind == Kind.Start ? Tall : Lift + slots[hover].W) - 3);
            g.Pop();
            g.Pop();
        }
    }

#if DESKKITTY_TESTS
    public bool Marked(int i) => Asks(items[i]) is not null;

    /// <summary>The middle of the dot below an item on the screen in pixels.</summary>
    public Native.POINT Dot(int i)
    {
        var (x, w) = Slots[i];
        var p = face.PointToScreen(new((x + w / 2) * scale, (High - Below - 6) * scale));
        return new() { X = (int)p.X, Y = (int)p.Y };
    }

    /// <summary>The middle of an item on the screen in pixels.</summary>
    public Native.POINT Middle(int i)
    {
        var (x, w) = Slots[i];
        var p = face.PointToScreen(new((x + w / 2) * scale, (High - Below - Lift - 20) * scale));
        return new() { X = (int)p.X, Y = (int)p.Y };
    }

    /// <summary>How far the Windows logo is from the end of the bar, the line beside it and the upper and lower edge, in pixels.</summary>
    public (double Left, double Right, double Up, double Down) Around
    {
        get
        {
            var (slots, k) = (Slots, scale * screen.Scale);
            var logo = DockArt.Panes(Heart(0, slots), k);
            var low = High - Below;
            return ((logo.X - slots[0].X + Pad) * k, (slots[1].X - logo.Right) * k, (logo.Y - low + Tall) * k, (low - logo.Bottom) * k);
        }
    }

    public ContextMenu? Menu => menu;
    public bool Leaving => Off;
    public DockWindows Windows => list;
    public DockCorner Corner => corner;
    public bool Bright => bright;
    public double Scale => scale;
    public double Top => window.Frame.Y + (High - Below - Tall) * scale;
#endif
}
