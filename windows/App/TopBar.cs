using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// The bar at the top of the main monitor, with the Dock or alone: hidden icons, the language
/// of the keyboard, sound, network, battery and the clock. Like the menu bar of a Mac it is only white text on the
/// wallpaper, with the sizes and the order of the Mac, and every item opens its own window. Glass is under what was
/// clicked, and under text that would be hard to read. Windows always begin below it. Above a maximized one it is a
/// black strip, as on a MacBook in full screen, and the items are only there while the pointer is on it.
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
    private readonly Pane back = new(), under = new();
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
        var next = new Box(screen.Frame.X, strip.Hold(screen, High), screen.Frame.W, High);
        if (next == window.Frame) return;
        window.Place(next);
        Judge();
    }

    /// <summary>Called several times a second.</summary>
    /// <param name="name">The application a window belongs to, or null when it is not a normal window.</param>
    /// <param name="full">There is a maximized window below it.</param>
    public void Look(bool covered, bool full, Func<nint, string?> name)
    {
        if (!on) return;
        if (covered) panel.Close();
        if (window.IsVisible == covered)
        {
            window.SetVisible(!covered);
            if (!covered) window.Raise();
        }
        if (covered) return;
        if (full != black.On)
        {
            black.Set(full);
            items.Set(!full || Used);
            Judge();
            InvalidateVisual();
        }
        // The strip can also appear below a pointer that does not move.
        else if (full && items.On != (Used || (DateTime.UtcNow - used).TotalSeconds < 0.3))
        {
            items.Set(!items.On);
            InvalidateVisual();
        }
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

    /// <summary>Something that comes and goes softly.</summary>
    private sealed class Fade(bool on)
    {
        private AnimationClock? clock;
        public bool On { get; private set; } = on;

        public void Set(bool on)
        {
            if (On == on) return;
            On = on;
            clock = SystemParameters.ClientAreaAnimation ? new DoubleAnimation(on ? 0 : 1, on ? 1 : 0, TimeSpan.FromMilliseconds(140)).CreateClock() : null;
        }

        public void Push(DrawingContext g) => g.PushOpacity(On ? 1 : 0, clock);
    }

    /// <summary>The strip above a maximized window, and what is written in it.</summary>
    private readonly Fade black = new(false), items = new(true);
#if DESKKITTY_TESTS
    public bool Black => black.On;
    public bool Lit => items.On;
#endif
    private DateTime used;
    private ContextMenu? options;

    /// <summary>The pointer is on the bar, or something is open that belongs to it.</summary>
    private bool Used
    {
        get
        {
            Native.GetCursorPos(out var p);
            var (x, y, w, h) = screen.ToPixels(window.Frame);
            var now = p.X >= x && p.X < x + w && p.Y >= y && p.Y < y + h || panel.Open || menu?.IsOpen == true || options?.IsOpen == true || HiddenIcons.Open;
            if (now) used = DateTime.UtcNow;
            return now;
        }
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        used = DateTime.UtcNow;
        if (items.On) return;
        items.Set(true);
        InvalidateVisual();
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
        var next = black.On ? (false, false) : (known.Dark, !known.Clear || Over(area));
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
        Cursor = i >= 0 ? Cursors.Hand : Cursors.Arrow;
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
        black.Push(g);
        g.DrawRectangle(Paint.Brush(0), null, new(0, 0, window.Frame.W, High));
        g.Pop();
        if (look.Plate) Glass(back, Items);
        for (var i = 0; i < parts.Count; i++)
        {
            var area = parts[i].Area;
            g.DrawRectangle(Paint.Brush(Paint.White, 0.01), null, area); // Nothing at all could not be clicked.
            var open = parts[i].Kind == Kind.Hidden ? HiddenIcons.Shown : parts[i].Kind == Kind.Kitty ? menu?.IsOpen == true : panel.Open && Of(parts[i].Kind) == panel.Shown;
            if (open && !black.On) Glass(under, area);
            else if (open || i == hover) g.Pill(new(area.X, 3, area.Width, High - 6), 13, Paint.Brush(Ink, open ? 0.26 : 0.16));
        }
        OnGlass(Write, !look.Dark && !black.On);
    }

    protected override void Write(DrawingContext g)
    {
        var ink = Ink;
        items.Push(g);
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
        g.Pop();
    }
}
