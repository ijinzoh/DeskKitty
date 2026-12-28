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
using System.Windows.Threading;
using DeskKitty.Core;
using Forms = System.Windows.Forms;

namespace DeskKitty;

/// <summary>
/// The Dock at the bottom of the main monitor. It takes the place of the taskbar, so it also has the
/// Start button, the open applications and the clock.
/// </summary>
internal sealed class MainDock
{
    public enum Kind { Start, App, Downloads, Bin, Status, Rule }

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

    // In units of the largest size, measured from the bottom of the window.
    private const double Below = 8, Tall = 76, Lift = 13, Head = 80, Round = 24;
    /// <summary>Between the first icon and the end of the bar.</summary>
    public const double Pad = 11;
    /// <summary>What maximized windows leave free.</summary>
    public const double Drop = Below + Tall + 4;
    private const string BinFolder = "shell:RecycleBinFolder";
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private static Settings S => Settings.Now;

    private readonly WidgetWindow window;
    private readonly Face face;
    private readonly Strip strip;
    private readonly SystemStatus status = new();
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(42) };
    private readonly DispatcherTimer scan = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly int explorerStarted = Native.RegisterWindowMessageW("TaskbarCreated");
    private readonly List<string> visitors = [];
    private List<string>? standard;
    private List<Item> items = [];
    private DisplayInfo screen = Displays.Primary;
    private ContextMenu? menu;
    private double scale = 1, floor, open, swell;
    private double? pointer;
    private bool running, animating, wanted, binFull;
    private string clock = "", day = "", drawn = "";
    private DateTime? entered;
    private DateTime last, until;

    /// <summary>The widget editor needs the whole screen.</summary>
    public Func<bool> Paused { get; init; } = () => false;
    public Action Settled { get; init; } = () => { };
    public Action OpenKitty { get; init; } = () => { };
    public WidgetWindow Window => window;
    public IReadOnlyList<Item> Items => items;
    public bool Visible => window.IsVisible && open > 0.5;

    public MainDock()
    {
        face = new(this) { AllowDrop = true };
        RenderOptions.SetBitmapScalingMode(face, BitmapScalingMode.HighQuality); // Icons would have rough edges.
        window = new("Dock", face, Level.Top);
        strip = new(window.Handle);
        HwndSource.FromHwnd(window.Handle)!.AddHook((nint _, int message, nint _, nint _, ref bool _) =>
        {
            if (message == explorerStarted && running)
            {
                strip.Forget();
                window.Dispatcher.BeginInvoke(Apply);
            }
            return 0;
        });
        watch.Tick += (_, _) => Poll();
        scan.Tick += (_, _) => Look();
    }

    public void Apply()
    {
        if (!S.BottomDock)
        {
            Stop();
            return;
        }
        if (S.DockTaskbar) Taskbar.Show(); else Taskbar.Hide();
        running = true;
        screen = Displays.Primary;
        DockArt.Refresh(screen.Frame);
        Rebuild();
        Fit();
        watch.Start();
        scan.Start();
        Poll();
    }

    public void Stop()
    {
        if (running)
        {
            running = false;
            watch.Stop();
            scan.Stop();
            Animate(false);
            (open, swell, pointer, wanted) = (0, 0, null, false);
            window.SetVisible(false);
            strip.Release();
        }
        Taskbar.Show(); // Also after a crash of the previous run.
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

    public bool Holds(string item) => Kept.Any(k => Same(k, item));

    private static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase) || Apps.Target(a).Runs(Apps.Target(b));

    public void Add(string item, int? at = null)
    {
        item = Apps.Lasting(item);
        if (Holds(item)) return;
        List<string> list = [.. Kept];
        list.Insert(Math.Clamp(at ?? list.Count, 0, list.Count), item);
        Keep(list);
    }

    public void Remove(string item) => Keep([.. Kept.Where(k => !Same(k, item))]);

    private void Rebuild()
    {
        List<(nint Window, DockTarget App)> windows = Apps.Open();
        var next = new List<Item>
        {
            new(Kind.Start, "Windows 시작"), new(Kind.Rule, "") { Slot = new(1, false) },
        };
        foreach (var kept in Kept.Where(Apps.Exists))
            next.Add(new(Kind.App, Apps.Name(kept), kept) { Start = kept, App = Apps.Target(kept), Kept = true });
        // Open applications that are not kept come after the others, in the order in which they were opened.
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
        next.AddRange(visitors.Select(v => guests[v]));
        next.Add(new(Kind.Rule, "") { Slot = new(1, false) });
        next.Add(new(Kind.Downloads, "다운로드", Shell.Downloads));
        next.Add(new(Kind.Bin, "휴지통", BinFolder));
        next.Add(new(Kind.Rule, "") { Slot = new(1, false) });
        next.Add(new(Kind.Status, "시계와 빠른 설정") { Slot = new(status.Battery is null ? 148 : 178, false) });
        var bin = new Native.SHQUERYRBINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.SHQUERYRBINFO>() };
        var full = Native.SHQueryRecycleBinW(null, ref bin) == 0 && bin.count > 0;
        if (full != binFull) DockArt.Forget(BinFolder);
        binFull = full;
        var now = DateTime.Now;
        (clock, day) = (now.ToString("tt h:mm", Korean), $"{now.Month}월 {now.Day}일");
        items = next;
        var look = string.Join('|', items.Select(i => $"{i.Kind}{i.Start}{i.Windows.Count > 0}"))
            + $"{clock}{day}{binFull}{status.Network}{status.Muted}{status.Battery}{status.Charging}";
        if (look == drawn) return;
        drawn = look;
        face.InvalidateVisual();
    }

    private void Look()
    {
        if (dragged is not null) return;
        var before = Total;
        Rebuild();
        if (DockArt.Refresh(screen.Frame)) face.InvalidateVisual();
        status.Refresh(DateTime.UtcNow, () => { if (running) { Rebuild(); Fit(); } });
        // Other bars and the taskbar can change the free space at any time.
        if (before != Total || Reserve() != floor) Fit();
    }

    // Place

    private double Total => DockLayout.Total([.. items.Select(i => i.Slot)]);
    private double Wide => window.Frame.W / scale;
    private double High => window.Frame.H / scale;
    private double Left => (Wide - Total) / 2;
    public (double X, double W)[] Slots => DockLayout.Place([.. items.Select(i => i.Slot)], Left, pointer, swell);

    private double Reserve()
    {
        if (!S.DockAutoHide) return strip.Hold(screen, Drop * scale);
        strip.Release();
        return Taskbar.Away ? screen.Frame.Bottom : screen.Work.Bottom;
    }

    private void Fit()
    {
        var total = Total + 2 * Pad;
        // A full Dock is a little smaller, so that its ends stay on the screen while icons grow.
        scale = Math.Min(S.DockSize / 100.0, (screen.Frame.W - 16) / (total + (S.DockGrow ? 2 * DockLayout.Spread : 0)));
        floor = Reserve();
        var w = Math.Min(screen.Frame.W, (total + 190) * scale);
        var h = (Below + Tall + Head) * scale;
        window.Place(new(screen.Frame.MidX - w / 2, floor - h, w, h));
        face.InvalidateVisual();
    }

    // Movement

    private void Poll()
    {
        Taskbar.Keep();
        if (!animating) Step(DateTime.UtcNow);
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
        Track(at, now, (Native.GetAsyncKeyState(1) & 0x8000) != 0);
    }

    /// <summary>One frame. <paramref name="at"/> is null while the pointer is on another monitor.</summary>
    public void Track(Vec? at, DateTime now, bool pressed = false)
    {
        var elapsed = Math.Clamp((now - last).TotalSeconds, 0, 0.05);
        last = now;
        var busy = menu?.IsOpen == true || dragged is not null;
        wanted = Wanted(at, now, pressed, busy);
        if (wanted && !window.IsVisible)
        {
            Look();
            face.InvalidateVisual();
            window.SetVisible(true);
            window.Raise();
        }
        var over = false;
        if (wanted && open > 0.5 && menu?.IsOpen != true && at is { } q)
        {
            var slots = Slots;
            var (x, y) = ((q.X - window.Frame.X) / scale, (q.Y - window.Frame.Y) / scale);
            over = dragged is not null || (x > slots[0].X - Pad && x < slots[^1].X + slots[^1].W + Pad
                && y >= High - Below - Tall - (swell > 0.1 ? 34 : 0) && q.Y <= floor + 1);
            if (over) pointer = x;
        }
        var (oldOpen, oldSwell) = (open, swell);
        open = Near(open, wanted ? 1 : 0, elapsed, 13);
        swell = Near(swell, over && S.DockGrow ? 1 : 0, elapsed, 16);
        if (swell == 0 && !over) pointer = null;
        var hover = over ? Hit((at!.Value.X - window.Frame.X) / scale) : -1;
        face.Hover = hover >= 0 && items[hover].Slot.Grows ? hover : -1;
        if (open == 0 && !wanted) window.SetVisible(false);
        if (over || open != oldOpen || swell != oldSwell) face.InvalidateVisual();
        Animate(running && (over || open != (wanted ? 1 : 0) || swell > 0));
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
        if (!S.DockAutoHide && !Covered) return true;
        if (wanted)
        {
            if (at is { } p && p.Y > floor - 135 * scale) until = now.AddSeconds(0.35);
            return now < until;
        }
        // Dragging a window or selecting text to the edge must not open it.
        var edge = !pressed && at is { } q && q.Y >= floor - 3 && (Taskbar.Away || q.Y < floor + 2);
        if (!edge) { entered = null; return false; }
        entered ??= now;
        if ((now - entered.Value).TotalSeconds < 0.14) return false;
        if (Native.SHQueryUserNotificationState(out var state) == 0 && state is 3 or 4) return false; // A game or a presentation.
        until = now.AddSeconds(0.65);
        return true;
    }

    /// <summary>A video or a browser fills the whole monitor. A maximized window still has a title bar.</summary>
    private bool Covered
    {
        get
        {
            const long caption = 0xC00000;
            var h = Native.GetForegroundWindow();
            if (h == 0 || !Native.GetWindowRect(h, out var r)) return false;
            var (x, y, w, t) = screen.ToPixels(screen.Frame);
            if (r.Left > x || r.Top > y || r.Right < x + w || r.Bottom < y + t) return false;
            if (((long)Native.GetWindowLongPtr(h, -16) & caption) == caption) return false;
            Native.GetWindowThreadProcessId(h, out var process);
            // The desktop, the Start menu and the task switcher also fill the monitor.
            return process != Environment.ProcessId && Apps.Class(h) is not ("Progman" or "WorkerW" or "Windows.UI.Core.CoreWindow"
                or "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame" or "ForegroundStaging" or "Shell_TrayWnd");
        }
    }

    /// <summary>The item at a horizontal position, with half of the gap on both sides.</summary>
    public int Hit(double x) => Array.FindIndex(Slots, s => x >= s.X - DockLayout.Gap / 2 && x < s.X + s.W + DockLayout.Gap / 2);

    // Actions

    private void Click(int i, double x)
    {
        var item = items[i];
        switch (item.Kind)
        {
            case Kind.Start: Native.Press(0x5B); break;
            case Kind.Downloads: Shell.Open(Shell.Downloads); break;
            case Kind.Bin: Shell.Open(BinFolder); break;
            case Kind.Status:
                if (x > Slots[i].X + item.Slot.Width - 84) Shell.Open("ms-actioncenter:"); // Notifications and the calendar.
                else Native.Press(0x5B, 0x41); // Network, sound and battery.
                break;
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
        var top = new Rect(Math.Max(0, x - 24) * scale, (High - Below - Tall - 6) * scale, 1, 1);
        menu = Menus.OpenAbove(face, top, item?.Kind switch
        {
            Kind.Start => Power(),
            Kind.App => AppMenu(item),
            Kind.Bin => [Menus.Item("열기", () => Shell.Open(BinFolder)), Menus.Item("휴지통 비우기…", () => Native.SHEmptyRecycleBinW(0, null, 0), enabled: binFull)],
            _ => [.. Options(), Menus.Line(), Menus.Item("DeskKitty 메뉴…", OpenKitty)],
        });
    }

    public static IEnumerable<object?> Power()
    {
        static void Sure(string title, string accept, string command)
        {
            if (Sheet.Confirm(title, "저장하지 않은 작업이 있으면 먼저 저장하세요.", accept)) Shell.Open(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), command, hidden: true);
        }
        yield return Menus.Title("Windows");
        yield return Menus.Item("시작 메뉴 열기", () => Native.Press(0x5B));
        yield return Menus.Item("Windows 설정", () => Shell.Open("ms-settings:"));
        yield return Menus.Item("작업 관리자", () => Shell.Open(Path.Combine(Environment.SystemDirectory, "taskmgr.exe")));
        yield return Menus.Line();
        yield return Menus.Item("잠금", () => Native.LockWorkStation());
        yield return Menus.Item("절전", () => Forms.Application.SetSuspendState(Forms.PowerState.Suspend, false, false));
        yield return Menus.Item("로그아웃…", () => Sure("로그아웃할까요?", "로그아웃", "/l"));
        yield return Menus.Item("다시 시작…", () => Sure("PC를 다시 시작할까요?", "다시 시작", "/r /t 0"));
        yield return Menus.Item("전원 끄기…", () => Sure("PC를 끌까요?", "전원 끄기", "/s /hybrid /t 0"));
    }

    private IEnumerable<object?> AppMenu(Item item)
    {
        yield return Menus.Title(item.Name);
        var windows = item.Windows.Where(Native.IsWindow).ToList();
        var front = Native.GetForegroundWindow();
        foreach (var h in windows)
        {
            var title = Apps.Title(h);
            yield return Menus.Item(title.Length > 44 ? title[..43] + "…" : title.Length == 0 ? item.Name : title, () => Apps.Show(h), h == front);
        }
        if (windows.Count > 0) yield return Menus.Line();
        yield return Menus.Item(windows.Count > 0 ? "새로 열기" : "열기", () => Shell.Open(item.Start));
        yield return Menus.Item("Dock에 유지", () => { if (item.Kept) Remove(item.Start); else Add(item.Start); }, item.Kept);
        if (windows.Count > 0) yield return Menus.Item(windows.Count > 1 ? "창 모두 닫기" : "닫기", () =>
        {
            foreach (var h in windows) Native.PostMessageW(h, 0x10, 0, 0);
        });
        yield return Menus.Line();
        yield return Menus.Group("Dock 설정", Options());
    }

    public IEnumerable<object?> Options()
    {
        void Set(Action edit)
        {
            edit();
            Settings.Save();
            Apply();
            Settled();
        }
        yield return Menus.Item("앱 추가…", () => AppPicker.Open(this, screen));
        yield return Menus.Item("앱 구성을 처음으로 되돌리기", () => { standard = null; Keep(null); }, enabled: S.DockItems is not null);
        yield return Menus.Line();
        yield return Menus.Item("Dock 자동으로 숨기기", () => Set(() => S.DockAutoHide = !S.DockAutoHide), S.DockAutoHide);
        yield return Menus.Item("아이콘 확대 효과", () => Set(() => S.DockGrow = !S.DockGrow), S.DockGrow);
        yield return Menus.Item("Windows 작업 표시줄 보이기", () => Set(() => S.DockTaskbar = !S.DockTaskbar), S.DockTaskbar);
        yield return Menus.Group("Dock 크기", new[] { ("작게", 70), ("중간", 85), ("크게", 100) }.Select(o =>
            (object)Menus.Item(o.Item1, () => Set(() => S.DockSize = o.Item2), S.DockSize == o.Item2)));
        yield return Menus.Line();
        yield return Menus.Item("Dock 끄기", () => Set(() => S.BottomDock = false));
    }

    // Order

    private string? dragged;

    /// <summary>Kept applications change places while one of them is dragged.</summary>
    private void Drag(string item, double x)
    {
        dragged = item;
        var over = Hit(x);
        if (over < 0 || items[over] is not { Kept: true } other || Same(other.Start, item)) return;
        List<string> list = [.. Kept];
        int from = list.FindIndex(k => Same(k, item)), to = list.IndexOf(other.Start);
        if (from < 0 || to < 0) return;
        list.RemoveAt(from);
        list.Insert(to, item);
        S.DockItems = list;
        Rebuild();
    }

    private void Dropped()
    {
        dragged = null;
        Settings.Save();
    }

    private sealed class Face(MainDock dock) : Tile("Dock")
    {
        private int hover = -1;
        private Item? pressed;
        private Point start;
        private bool moved;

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
            base.OnMouseLeftButtonDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed || pressed is not { Kept: true }) return;
            var p = e.GetPosition(this);
            if (!moved && Math.Abs(p.X - start.X) < 10) return;
            moved = true;
            dock.Drag(pressed.Start, X(p));
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e); // Also ends a drag, because the mouse is no longer captured.
            (pressed, moved) = (null, false);
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            if (dock.dragged is not null) dock.Dropped();
        }

        protected override void OnClick(Point p)
        {
            if (moved || dock.Hit(X(p)) is not (>= 0 and var i)) return;
            // The list may have changed between pressing and letting go.
            if (pressed is { } first && (first.Kind != dock.items[i].Kind || first.Start != dock.items[i].Start)) return;
            dock.Click(i, X(p));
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

        protected override void OnRender(DrawingContext g)
        {
            if (dock.items.Count == 0 || dock.open == 0) return;
            var slots = dock.Slots;
            var bottom = dock.High - Below;
            g.PushTransform(new ScaleTransform(dock.scale, dock.scale));
            g.PushTransform(new TranslateTransform(0, (1 - dock.open) * (Tall + Below + 4)));
            var (s, f, k) = (dock.screen.Frame, dock.window.Frame, dock.scale);
            DockArt.Bar(g, new(slots[0].X - Pad, bottom - Tall, slots[^1].X + slots[^1].W - slots[0].X + 2 * Pad, Tall),
                new((s.X - f.X) / k, (s.Y - f.Y) / k, s.W / k, s.H / k), Round);
            for (var i = 0; i < slots.Length; i++)
            {
                var (x, w) = slots[i];
                var item = dock.items[i];
                var r = new Rect(x, bottom - Lift - w, w, w);
                switch (item.Kind)
                {
                    case Kind.Rule: g.Pill(new(x, bottom - Lift - 46, 1, 40), 0.5, Paint.Brush(Paint.White, 0.34)); break;
                    case Kind.Start: g.DrawImage(DockArt.Start, r); break;
                    case Kind.Status: Status(g, x, w, bottom - Tall / 2); break;
                    default:
                        if ((item.Kind == Kind.App ? DockArt.Tile(item.Icon) : DockArt.Alone(item.Icon)) is { } image) g.DrawImage(image, r);
                        else
                        {
                            g.Pill(r, w * DockArt.Corner, Paint.Brush(Paint.White, 0.2));
                            g.Label(item.Name[..1], x + w / 2, r.Y + r.Height / 2, w * 0.4, FontWeights.Bold, align: TextAlignment.Center);
                        }
                        if (item.Windows.Count > 0) g.DrawEllipse(Paint.Brush(Paint.White), null, new(x + w / 2, bottom - 6.5), 2, 2);
                        break;
                }
            }
            if (hover >= 0 && hover < slots.Length) Caption(g, dock.Wide, dock.items[hover].Name, slots[hover].X + slots[hover].W / 2, bottom - Lift - slots[hover].W - 31);
            g.Pop();
            g.Pop();
        }

        private static void Caption(DrawingContext g, double wide, string name, double x, double y)
        {
            var text = Paint.Text(name, 14, FontWeights.SemiBold, Paint.Brush(Paint.White));
            var w = text.Width + 24;
            x = Math.Max(w / 2 + 2, Math.Min(x, wide - w / 2 - 2));
            g.Pill(new(x - w / 2, y - 1, w, 28), 9, Paint.Brush(0x2a2f42, 0.97), Paint.Line(Paint.White, 0.27, 1));
            g.DrawText(text, new(x - text.Width / 2, y + 13 - text.Height / 2));
        }

        private void Status(DrawingContext g, double x, double w, double y)
        {
            var s = dock.status;
            var at = x + 13;
            g.Draw(s.Network switch { Link.Wireless => Icon.Wireless, Link.Wired => Icon.Wired, _ => Icon.Offline }, at, y, 20, false);
            g.Draw(s.Muted ? Icon.Muted : Icon.Sound, at + 29, y, 20, false);
            if (s.Battery is { } level)
            {
                g.Draw(Icon.Battery, at + 58, y, 20, false);
                var k = 20 / 24.0;
                var low = level < 0.2 && !s.Charging;
                g.Pill(new(at + 48 + 4.4 * k, y - 2.6 * k, Math.Max(1.5, 12.2 * k * level), 5.2 * k), 0.8, Paint.Brush(low ? 0xffa7a0 : s.Charging ? 0xb3edd6 : Paint.White));
            }
            g.Label(dock.clock, x + w - 4, y - 10, 14, FontWeights.SemiBold, align: TextAlignment.Right);
            g.Label(dock.day, x + w - 4, y + 10, 13, FontWeights.Medium, align: TextAlignment.Right);
        }
    }

#if DESKKITTY_TESTS
    /// <summary>The middle of an item on the screen in pixels.</summary>
    public Native.POINT Middle(int i)
    {
        var (x, w) = Slots[i];
        var p = face.PointToScreen(new((x + w / 2) * scale, (High - Below - Lift - 20) * scale));
        return new() { X = (int)p.X, Y = (int)p.Y };
    }

    public ContextMenu? Menu => menu;
    public double Scale => scale;
    public double Top => window.Frame.Y + (High - Below - Tall) * scale;
#endif
}
