using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// The bar at the top of the main monitor, with the Dock or alone: hidden icons, the language
/// of the keyboard, sound, network, battery and the clock. Like the menu bar of a Mac it is only white text on the
/// wallpaper, with the sizes and the order of the Mac, and every item opens its own window. Glass is under what was
/// clicked, and under text that would be hard to read.
/// </summary>
internal sealed class TopBar : Tile
{
    public const double High = 32;
    private const double Edge = 8, Pad = 10, Size = 18, Letter = 13;
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");

    public enum Kind { Hidden, Kitty, Letters, Sound, Network, Battery, Controls, Date }
    public sealed record Part(Kind Kind, Rect Area, string Text, string Name);

    private readonly WidgetWindow window;
    private readonly Strip strip;
    private readonly SystemStatus status;
    private readonly ControlPanel panel;
    private readonly Pane back = new(), under = new(), wall = new();
    private List<Part> parts = [];
    private DisplayInfo screen = Displays.Primary;
    private string? letters;
    private nint front;
    private DateTime asked;
    /// <summary>Whether the text is dark, and whether it needs glass.</summary>
    private (bool Dark, bool Plate) look;
    private Ground known = new(default, null, false, true, 0);
    private readonly Dictionary<string, double> widths = [];
    private (DateTime, Link, bool, double?, bool, string?, Box) told;
    private int hover = -1;
    private bool on, arrow;

    /// <summary>The menu for a right click.</summary>
    public required Func<IEnumerable<object?>> Options { get; init; }
    /// <summary>The menu of the cat.</summary>
    public required Func<IEnumerable<object?>> Kitty { get; init; }
    private ContextMenu? menu;
    private DateTime left;
    private static readonly Geometry Cat = Face();
    private static Geometry Face()
    {
        var cat = Tray.Cat();
        cat.Freeze();
        return cat;
    }

    public TopBar(SystemStatus status) : base("상단 바")
    {
        this.status = status;
        window = new("상단 바", this, Level.Top);
        strip = new(window.Handle, true);
        panel = new(status) { Closed = InvalidateVisual };
        HiddenIcons.Changed = InvalidateVisual;
    }

    /// <summary>It was switched on or off.</summary>
    public Action Switched { get; set; } = () => { };
    public bool On => on;
    public WidgetWindow Window => window;
    public ControlPanel Panel => panel;
    public IReadOnlyList<Part> Parts => parts;
    public string? Letters => letters;
    /// <summary>The color of the text.</summary>
    public int Ink => look.Dark ? Bubble.Ink : Paint.White;

    public void Apply(DisplayInfo at, bool show)
    {
        screen = at;
        if (on != show)
        {
            on = show;
            Switched();
        }
        if (!show)
        {
            panel.Close();
            window.SetVisible(false);
            strip.Release();
            raised = false;
            Displays.Under = null;
            return;
        }
        Place();
        Judge();
        Update();
    }

    /// <summary>Explorer started again and no longer knows about the strip.</summary>
    public void Forget()
    {
        strip.Forget();
        HiddenIcons.Forget();
    }

    /// <summary>Other bars can change the free space at any time.</summary>
    public void Place()
    {
        if (!on) return;
        var yields = Settings.Now.TopBarYield;
        double top;
        if (!yields || raised) top = strip.Hold(screen, High);
        else
        {
            var now = DateTime.UtcNow;
            if (strip.Release()) released = now;
            // Explorer can need a moment until the place is free again for it, too.
            top = (now - released).TotalSeconds < 2 ? window.Frame.Y : Displays.Ceiling(screen);
        }
        Displays.Under = yields ? top + Box.Round(High * screen.Scale) / screen.Scale : null;
        var next = new Box(screen.Frame.X, top, screen.Frame.W, High);
        if (next == window.Frame) return;
        window.Place(next);
        Judge();
    }

    /// <summary>Called several times a second.</summary>
    /// <param name="name">The application a window belongs to, or null when it is not a normal window.</param>
    /// <param name="aside">
    /// A maximized window needs the place. Then the bar only comes for the pointer, and the window begins below it
    /// meanwhile, as on a Mac. So the bar never covers the buttons of the window.
    /// </param>
    public void Look(bool covered, bool aside, Func<nint, string?> name)
    {
        if (!on || sliding) return;
        var called = !covered && aside && Called();
        var shown = !covered && (!aside || called);
        if (!shown) panel.Close();
        if (raised != called)
        {
            raised = called;
            InvalidateVisual();
            if (aside && !covered && window.IsVisible != raised && Glide()) return;
            Place();
        }
        if (window.IsVisible != shown)
        {
            window.SetVisible(shown);
            if (shown) window.Raise();
        }
        if (!shown) return;
        var now = Native.GetForegroundWindow();
        var other = now != front && now != 0;
        if (other)
        {
            front = now;
            var known = name(now);
            // Not for the menu of one of the icons, which is no application.
            if (known is not null || Apps.Class(now) is "Progman" or "WorkerW") HiddenIcons.Close();
        }
        // The key itself is not taken from the application. Its state is only asked for after it was pressed.
        var pressed = (Native.GetAsyncKeyState(0x15) & 0x8001) != 0;
        if (other || pressed || (DateTime.UtcNow - asked).TotalSeconds > 2)
        {
            asked = DateTime.UtcNow;
            letters = Keyboard(front) ?? letters;
        }
        Judge();
        Update();
    }

    /// <summary>The bar comes or goes while a picture of the windows glides to their new place. Returns false when that is not possible.</summary>
    private bool Glide()
    {
        if (!Animated) return false;
        var (x, y, w, _) = screen.ToPixels(window.Frame);
        var tall = (int)Box.Round(High * screen.Scale);
        var (_, _, _, all) = screen.ToPixels(screen.Frame);
        var desktop = Desk.Host;
        var moved = Desk.Order().TakeWhile(h => h != desktop).Where(h => MainDock.Large(h) && Native.IsWindowVisible(h) && !Native.IsIconic(h)
            && Native.GetWindowRect(h, out var r) && r.Left < x + w - 16 && r.Right > x + 16 && r.Top <= y + tall + 2 && r.Bottom > y + 4 * tall && !Apps.Cloaked(h)).ToList();
        if (moved.Count == 0) return false;
        Native.RECT area = new() { Left = x + w, Top = y, Right = x, Bottom = y };
        foreach (var h in moved)
        {
            Native.GetWindowRect(h, out var r);
            area.Left = Math.Min(area.Left, Math.Max(x, r.Left));
            area.Right = Math.Max(area.Right, Math.Min(x + w, r.Right));
            area.Bottom = Math.Max(area.Bottom, Math.Min(screen.ToPixels(screen.Frame).Y + all, r.Bottom));
        }
        if (Slide.Start(area, tall, raised, moved, Arrived) is not { } slide) return false;
        sliding = true;
        if (raised)
        {
            Update();
            Judge();
            window.SetVisible(true);
            slide.Under(window.Handle);
        }
        // First the bar is drawn. Then Explorer is asked, which can take a moment.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            slide.Go();
            Place();
        });
        return true;

        void Arrived(Action done) => Dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
        {
            sliding = false;
            if (!raised) window.SetVisible(false);
            else if (window.IsVisible) window.Raise();
            InvalidateVisual();
            done();
        });
    }

    /// <summary>The windows are on their way to their new place.</summary>
    private bool sliding;
#if DESKKITTY_TESTS
    public bool Sliding => sliding;
    /// <summary>The machines for the checks have animations switched off.</summary>
    public static bool Always { get; set; }
    private static bool Animated => Always || SystemParameters.ClientAreaAnimation;
#else
    private static bool Animated => SystemParameters.ClientAreaAnimation;
#endif
    /// <summary>It was called to a maximized window, which makes room for it.</summary>
    private bool raised;
    private DateTime released;
    private DateTime? entered;
    private DateTime until;
    private int clicks;
    /// <summary>Something at the upper edge was clicked, such as the button that closes a maximized window.</summary>
    private bool taken;
    private ContextMenu? options;

    /// <summary>The pointer stays at the upper edge, or the bar is in use.</summary>
    private bool Called()
    {
        var now = DateTime.UtcNow;
        var pressed = Native.Pressing(1) | Native.Pressing(2);
        var clicked = pressed || Native.Clicks != clicks;
        clicks = Native.Clicks;
        Native.GetCursorPos(out var p);
        double? y = Displays.At(p.X, p.Y) is { } d && d.Id == screen.Id ? screen.ToLayout(p.X, p.Y).Y : null;
        var used = panel.Open || menu?.IsOpen == true || options?.IsOpen == true || HiddenIcons.Open;
        if (raised || used && window.IsVisible)
        {
            entered = null;
            // Not while the pointer is on its way to a button or tab of the window, which would move away from it.
            const double title = 48;
            if (used || pressed || y < window.Frame.Bottom + title) until = now.AddSeconds(0.3);
            return now < until;
        }
        if (!(y < window.Frame.Y + 2)) { (entered, taken) = (null, false); return false; }
        taken |= clicked;
        if (taken || Closing(p)) { entered = null; return false; }
        entered ??= now;
        if ((now - entered.Value).TotalSeconds < 0.5) return false;
        // A game or a presentation.
        if (Native.SHQueryUserNotificationState(out var state) == 0 && state is 3 or 4 || Desk.Bare(Native.GetForegroundWindow()) && Native.PointerTaken) return false;
        until = now.AddSeconds(0.6);
        return true;
    }

    /// <summary>The pointer is where a window has the buttons that close it and make it smaller.</summary>
    private bool Closing(Native.POINT p)
    {
        const double buttons = 160;
        var under = Native.GetAncestor(Native.WindowFromPoint(p), 2);
        return Apps.Class(under) is not ("Progman" or "WorkerW") && Native.GetWindowRect(under, out var r) && p.X >= r.Right - buttons * screen.Scale;
    }

    /// <summary>한, A or the language of another keyboard. Null when the window does not tell.</summary>
    private static string? Keyboard(nint window)
    {
        var thread = Native.GetWindowThreadProcessId(window, out _);
        var language = (int)Native.GetKeyboardLayout(thread) & 0xFFFF;
        if (language == 0) return null;
        if (language != 0x412)
        {
            try { return CultureInfo.GetCultureInfo(language).TwoLetterISOLanguageName.ToUpperInvariant(); }
            catch (CultureNotFoundException) { return null; }
        }
        var info = new Native.GUITHREADINFO { cbSize = Marshal.SizeOf<Native.GUITHREADINFO>() };
        var focus = Native.GetGUIThreadInfo(thread, ref info) && info.hwndFocus != 0 ? info.hwndFocus : window;
        var writer = Native.ImmGetDefaultIMEWnd(focus);
        const uint control = 0x283, orNothing = 2;
        const nint mode = 1;
        return writer != 0 && Native.SendMessageTimeoutW(writer, control, mode, 0, orNothing, 40, out var state) != 0 ? (state & 1) != 0 ? "한" : "A" : null;
    }

    // Look

    private Rect All => new(screen.Frame.X, screen.Frame.Y, screen.Frame.W, screen.Frame.H);
    private Rect Items
    {
        get
        {
            var all = Rect.Empty;
            foreach (var p in parts) all.Union(p.Area);
            return all;
        }
    }

    /// <summary>White, as everything on the glass, except on a wallpaper that is nearly white. Glass where neither can be read.</summary>
    private void Judge()
    {
        if (parts.Count == 0) return;
        var area = Items;
        area.Offset(window.Frame.X, window.Frame.Y);
        if (known.Area != area || known.Picture != DockArt.Above) known = Read(area);
        var next = (known.Dark, !known.Clear || !raised && Over(area));
        if (next == look) return;
        look = next;
        InvalidateVisual();
    }

    /// <summary>The wallpaper under some text. It is only read again when one of the two changes.</summary>
    /// <param name="Dark">Too bright for white text, even with its shadow.</param>
    /// <param name="Clear">It is easy enough without glass.</param>
    private sealed record Ground(Rect Area, Scenery? Picture, bool Dark, bool Clear, double Light);

    private Ground Read(Rect area)
    {
        double least = 1, most = 0, sum = 0;
        const int slices = 8;
        const double bright = 0.8;
        for (var i = 0; i < slices; i++)
        {
            var gray = DockArt.Light(new(area.X + area.Width * i / slices, area.Y, area.Width / slices, area.Height), All);
            (least, most, sum) = (Math.Min(least, gray), Math.Max(most, gray), sum + gray);
        }
        var dark = sum / slices > bright;
        return new(area, DockArt.Above, dark, dark ? least > 0.55 : most <= bright, most);
    }

    /// <summary>A window was moved under the text.</summary>
    private bool Over(Rect area)
    {
        if (front == 0 || Native.IsIconic(front) || Apps.Class(front) is "Progman" or "WorkerW" || !Native.GetWindowRect(front, out var r)) return false;
        var (x, y, w, h) = screen.ToPixels(new(area.X, area.Y, area.Width, area.Height));
        return r.Top < y + h - 9 * screen.Scale && r.Bottom > y && r.Left < x + w && r.Right > x;
    }

    /// <summary>The taskbar has its own arrow while it is shown.</summary>
    private static bool Arrow => Taskbar.Away && HiddenIcons.Known;

    public void Update()
    {
        if (!on) return;
        var now = DateTime.Now;
        // Almost always nothing is different, and this is asked several times a second.
        var state = (now.Date.AddMinutes((int)now.TimeOfDay.TotalMinutes), status.Network, status.Muted, status.Battery, status.Charging, letters, window.Frame);
        if (state == told && Arrow == arrow) return;
        (told, arrow) = (state, Arrow);
        var next = new List<Part>();
        var x = window.Frame.W - Edge;
        void Add(Kind kind, double width, string text, string name)
        {
            x -= width + 2 * Pad;
            next.Add(new(kind, new(x, 0, width + 2 * Pad, High), text, name));
        }
        var time = now.ToString("tt h:mm", Korean); // The date is in the calendar widget and in what it opens.
        Add(Kind.Date, Wide(time), time, now.ToString("M월 d일 dddd", Korean) + ", 달력");
        Add(Kind.Controls, Size, "", "제어 센터");
        // How full it is can be seen. The number is in the window that it opens.
        if (status.Battery is { } b) Add(Kind.Battery, 26, "", $"배터리 {b * 100:0}%" + (status.Charging ? ", 전원 연결됨" : ""));
        // As on the Mac there is nothing to see for a cable. The control center tells about it.
        if (status.Network != Link.Wired) Add(Kind.Network, Size, "", status.Network == Link.Wireless ? "와이파이 연결됨" : "인터넷 연결 안 됨");
        Add(Kind.Sound, Size, "", status.Muted ? "소리 꺼짐" : "소리 켜짐");
        if (letters is { } l) Add(Kind.Letters, l.Length > 1 ? 24 : Size, l, l == "한" ? "한글 입력" : l == "A" ? "영문 입력" : "키보드 " + l);
        Add(Kind.Kitty, Size, "", "DeskKitty 메뉴"); // Beside the items of Windows, where a Mac has the ones of applications.
        if (Arrow) Add(Kind.Hidden, Size, "", "숨은 아이콘");
        parts = next;
        if (panel.Open) panel.InvalidateVisual();
        AutomationProperties.SetHelpText(this, string.Join(", ", parts.ConvertAll(p => p.Name)));
        Judge();
        InvalidateVisual();

        double Wide(string text)
        {
            if (widths.TryGetValue(text, out var known)) return known;
            if (widths.Count > 50) widths.Clear(); // Every minute has another text.
            return widths[text] = Math.Ceiling(Paint.Text(text, Letter, FontWeights.SemiBold, Paint.Brush(0)).Width);
        }
    }

    // Use

    private int Hit(Point p) => parts.FindIndex(a => a.Area.Contains(p));

    private void Light(int i)
    {
        if (hover == i) return;
        hover = i;
        // Once one window is open, the pointer alone opens the others, as on the Mac.
        if (panel.Open && i >= 0 && Of(parts[i].Kind) is { } other && other != panel.Shown) Open(parts[i], other);
        InvalidateVisual();
    }

    private static ControlPanel.View? Of(Kind kind) => kind switch
    {
        Kind.Network => ControlPanel.View.Network,
        Kind.Sound => ControlPanel.View.Sound,
        Kind.Battery => ControlPanel.View.Battery,
        Kind.Controls => ControlPanel.View.All,
        Kind.Date => ControlPanel.View.Date,
        _ => null,
    };

    private void Open(Part part, ControlPanel.View view) => panel.Show(view, screen, window.Frame.X + part.Area.X, window.Frame.Bottom + 8);

    protected override void OnMouseMove(MouseEventArgs e) => Light(Hit(e.GetPosition(this)));
    protected override void OnMouseLeave(MouseEventArgs e) => Light(-1);

    protected override void OnClick(Point p)
    {
        if (Hit(p) is not (>= 0 and var i)) { panel.Close(); return; }
        var part = parts[i];
        if (Of(part.Kind) is { } view)
        {
            if (panel.Open && panel.Shown == view) panel.Close(); else Open(part, view);
            InvalidateVisual();
            return;
        }
        panel.Close();
        switch (part.Kind)
        {
            case Kind.Kitty: OpenKitty(part); break;
            case Kind.Letters:
                if (letters is "한" or "A") Native.Press(0x15); else Native.Press(0x5B, 0x20);
                asked = default;
                break;
            case Kind.Hidden: HiddenIcons.Toggle(screen, window.Frame.X + part.Area.Right, window.Frame.Bottom + 8); break;
        }
        InvalidateVisual();
    }

    private void OpenKitty(Part part)
    {
        // The press of a second click has already closed it.
        if ((DateTime.UtcNow - left).TotalSeconds < 0.4) return;
        menu = Menus.OpenBelow(this, part.Area, screen, Kitty());
        menu.Closed += (_, _) =>
        {
            left = DateTime.UtcNow;
            InvalidateVisual();
        };
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        panel.Close();
        if (Hit(e.GetPosition(this)) is >= 0 and var i && parts[i].Kind == Kind.Kitty)
        {
            OpenKitty(parts[i]);
            InvalidateVisual();
            return;
        }
        options = Menus.OpenGlass(Options());
    }

    protected override void OnRender(DrawingContext g)
    {
        if (parts.Count == 0) return;
        var (x, y, _, _) = screen.ToPixels(window.Frame);
        void Glass(Pane pane, Rect area) => pane.Draw(g, DockArt.Above, new(x, y), screen.Scale, new(area.X, 3, area.Width, High - 6), 13, null,
            look.Dark ? GlassLook.Drop : GlassLook.Panel(known.Light) with { Edge = 8, Bend = 12 }, new(area.X - 8, 0, area.Width + 16, High));
        // Between the windows and the edge there can be others. The wallpaper looks the same there as on the desktop.
        if (raised || sliding) wall.Draw(g, DockArt.Above, new(x, y), screen.Scale, new(-40, -40, window.Frame.W + 80, High + 80), 0, null, new(1, 0, 0, 1, 0, 0), new(0, 0, window.Frame.W, High));
        if (look.Plate) Glass(back, Items);
        for (var i = 0; i < parts.Count; i++)
        {
            var area = parts[i].Area;
            g.DrawRectangle(Paint.Brush(Paint.White, 0.01), null, area); // Nothing at all could not be clicked.
            if (parts[i].Kind == Kind.Hidden ? HiddenIcons.Shown : parts[i].Kind == Kind.Kitty ? menu?.IsOpen == true : panel.Open && Of(parts[i].Kind) == panel.Shown) Glass(under, area);
            else if (i == hover) g.Pill(new(area.X, 3, area.Width, High - 6), 13, Paint.Brush(Ink, 0.16));
        }
        OnGlass(Write, !look.Dark);
    }

    protected override void Write(DrawingContext g)
    {
        var ink = Ink;
        foreach (var part in parts)
        {
            var area = part.Area;
            double at = area.X + Pad, middle = High / 2;
            switch (part.Kind)
            {
                case Kind.Date: g.Label(part.Text, at, middle, Letter, FontWeights.SemiBold, ink); break;
                case Kind.Letters:
                    g.Pill(new(at, middle - 8, area.Width - 2 * Pad, 16), 4.5, Paint.Brush(ink));
                    g.Label(part.Text, area.X + area.Width / 2, middle, 10.5, FontWeights.Bold, ink == Paint.White ? Bubble.Ink : Paint.White, align: TextAlignment.Center);
                    break;
                case Kind.Kitty:
                    const double cat = 17;
                    g.PushTransform(new MatrixTransform(cat / 106, 0, 0, -cat / 106, at + (Size - cat) / 2 + cat * 0.028, middle + cat * 0.48));
                    g.DrawGeometry(Paint.Brush(ink), null, Cat);
                    g.Pop();
                    break;
                case Kind.Hidden: g.Draw(Icon.Up, at + Size / 2, middle, Size, false, ink, stroke: 2.6); break;
                case Kind.Network: g.Network(status.Network, at + Size / 2, middle, Size, ink); break;
                case Kind.Sound: g.Volume(status.Muted, at + Size / 2, middle, Size, ink); break;
                case Kind.Controls: g.Switches(at + Size / 2, middle, Size, ink); break;
                case Kind.Battery: g.Battery(at + 13, middle, 26, status.Battery ?? 0, status.Charging, ink); break;
            }
        }
    }
}
