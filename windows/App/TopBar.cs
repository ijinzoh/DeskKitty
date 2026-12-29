using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// The bar at the top of the main monitor while the Dock is in the place of the taskbar: the Windows button,
/// the language of the keyboard, hidden icons, network, sound, battery and the clock. Like the menu bar of a Mac it
/// is only text on the wallpaper, with the sizes and the order of the Mac, and every item opens its own window. Glass is under what was clicked, and under text that would be hard to read.
/// </summary>
internal sealed class TopBar : Tile
{
    public const double High = 32;
    private const double Edge = 8, Pad = 10, Size = 18, Letter = 13;
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");

    public enum Kind { Start, Hidden, Letters, Sound, Network, Battery, Controls, Date }
    public sealed record Part(Kind Kind, Rect Area, string Text, string Name);

    private readonly WidgetWindow window;
    private readonly Strip strip;
    private readonly SystemStatus status;
    private readonly ControlPanel panel;
    private readonly Pane left = new(), right = new(), under = new();
    private List<Part> parts = [];
    private DisplayInfo screen = Displays.Primary;
    private string? letters;
    private nint front;
    private DateTime asked;
    /// <summary>Whether the text on the left and on the right is dark, and whether it needs glass.</summary>
    private (bool Dark, bool Plate) first, last;
    private Ground start = new(default, null, false, true, 0), end = new(default, null, false, true, 0);
    private readonly Dictionary<string, double> widths = [];
    private (DateTime, Link, bool, double?, bool, string?, Box) told;
    private int hover = -1;
    private bool on, arrow;

    /// <summary>The menu for a right click.</summary>
    public required Func<IEnumerable<object?>> Options { get; init; }
    /// <summary>The menu for a right click on the Windows button.</summary>
    public required Func<IEnumerable<object?>> StartOptions { get; init; }

    public TopBar(SystemStatus status) : base("상단 바")
    {
        this.status = status;
        window = new("상단 바", this, Level.Top);
        strip = new(window.Handle, true);
        panel = new(status) { Closed = InvalidateVisual };
    }

    public WidgetWindow Window => window;
    public ControlPanel Panel => panel;
    public IReadOnlyList<Part> Parts => parts;
    public string? Letters => letters;
    /// <summary>The color of the text at the right end.</summary>
    public int Ink => last.Dark ? Bubble.Ink : Paint.White;

    public void Apply(DisplayInfo at, bool show)
    {
        screen = at;
        on = show;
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
    public void Look(bool covered, Func<nint, string?> name)
    {
        if (!on) return;
        if (covered) panel.Close();
        if (window.IsVisible == covered)
        {
            window.SetVisible(!covered);
            if (!covered) window.Raise();
        }
        if (covered) return;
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
    private Rect Group(bool end)
    {
        var all = Rect.Empty;
        foreach (var p in parts) if (p.Kind == Kind.Start != end) all.Union(p.Area);
        return all;
    }

    /// <summary>Black or white, whichever is easier to read on the wallpaper, and glass where neither is good enough.</summary>
    private void Judge()
    {
        if (parts.Count == 0) return;
        var before = (first, last);
        first = Of(ref start, Group(false));
        last = Of(ref end, Group(true));
        if (before != (first, last)) InvalidateVisual();

        (bool, bool) Of(ref Ground known, Rect area)
        {
            if (area.IsEmpty) return (false, false);
            area.Offset(window.Frame.X, window.Frame.Y);
            if (known.Area != area || known.Picture != DockArt.Above) known = Read(area);
            return known.Clear && !Over(area) ? (known.Dark, false) : (known.Light > 0.35, true);
        }
    }

    /// <summary>The wallpaper under some text. It is only read again when one of the two changes.</summary>
    /// <param name="Dark">Dark text is easier to read than white text.</param>
    /// <param name="Clear">It is easy enough without glass.</param>
    private sealed record Ground(Rect Area, Scenery? Picture, bool Dark, bool Clear, double Light);

    private Ground Read(Rect area)
    {
        double black = 99, white = 99, sum = 0;
        const int slices = 8;
        for (var i = 0; i < slices; i++)
        {
            var gray = DockArt.Light(new(area.X + area.Width * i / slices, area.Y, area.Width / slices, area.Height), All);
            var light = Math.Pow(gray, 2.2);
            (black, white, sum) = (Math.Min(black, (light + 0.05) / 0.062), Math.Min(white, 1.05 / (light + 0.05)), sum + gray);
        }
        return new(area, DockArt.Above, black > white, Math.Max(black, white) >= 4.5, sum / slices);
    }

    /// <summary>A window was moved under the text.</summary>
    private bool Over(Rect area)
    {
        if (front == 0 || Native.IsIconic(front) || Apps.Class(front) is "Progman" or "WorkerW" || !Native.GetWindowRect(front, out var r)) return false;
        var (x, y, w, h) = screen.ToPixels(new(area.X, area.Y, area.Width, area.Height));
        return r.Top < y + h - 9 * screen.Scale && r.Bottom > y && r.Left < x + w && r.Right > x;
    }

    public void Update()
    {
        if (!on) return;
        var now = DateTime.Now;
        // Almost always nothing is different, and this is asked several times a second.
        var state = (now.Date.AddMinutes((int)now.TimeOfDay.TotalMinutes), status.Network, status.Muted, status.Battery, status.Charging, letters, window.Frame);
        if (state == told && HiddenIcons.Known == arrow) return;
        (told, arrow) = (state, HiddenIcons.Known);
        var next = new List<Part>();
        var x = window.Frame.W - Edge;
        void Add(Kind kind, double width, string text, string name)
        {
            x -= width + 2 * Pad;
            next.Add(new(kind, new(x, 0, width + 2 * Pad, High), text, name));
        }
        var date = now.ToString("M월 d일 (ddd) tt h:mm", Korean);
        Add(Kind.Date, Wide(date), date, now.ToString("M월 d일 dddd", Korean) + ", 알림과 달력");
        Add(Kind.Controls, Size, "", "제어 센터");
        // How full it is can be seen. The number is in the window that it opens.
        if (status.Battery is { } b) Add(Kind.Battery, 26, "", $"배터리 {b * 100:0}%" + (status.Charging ? ", 전원 연결됨" : ""));
        Add(Kind.Network, Size, "", status.Network switch { Link.Wireless => "와이파이 연결됨", Link.Wired => "유선 인터넷 연결됨", _ => "인터넷 연결 안 됨" });
        Add(Kind.Sound, Size, "", status.Muted ? "소리 꺼짐" : "소리 켜짐");
        if (letters is { } l) Add(Kind.Letters, l.Length > 1 ? 24 : Size, l, l == "한" ? "한글 입력" : l == "A" ? "영문 입력" : "키보드 " + l);
        if (HiddenIcons.Known) Add(Kind.Hidden, Size, "", "숨은 아이콘");
        next.Add(new(Kind.Start, new(Edge, 0, Size + 2 * Pad, High), "", "시작"));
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
            case Kind.Start: Native.Press(0x5B); break;
            case Kind.Letters:
                if (letters is "한" or "A") Native.Press(0x15); else Native.Press(0x5B, 0x20);
                asked = default;
                break;
            case Kind.Hidden: HiddenIcons.Toggle(screen, window.Frame.X + part.Area.Right, window.Frame.Bottom + 8); break;
            case Kind.Date: Shell.Open("ms-actioncenter:"); break;
        }
        InvalidateVisual();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        panel.Close();
        Menus.OpenGlass(Hit(e.GetPosition(this)) is >= 0 and var i && parts[i].Kind == Kind.Start ? StartOptions() : Options());
    }

    protected override void OnRender(DrawingContext g)
    {
        if (parts.Count == 0) return;
        var (x, y, _, _) = screen.ToPixels(window.Frame);
        void Glass(Pane pane, Rect area, bool dark) => pane.Draw(g, DockArt.Above, new(x, y), screen.Scale, new(area.X, 3, area.Width, High - 6), 13, null,
            dark ? GlassLook.Drop : GlassLook.Night, new(area.X - 8, 0, area.Width + 16, High));
        if (first.Plate) Glass(left, Group(false), first.Dark);
        if (last.Plate) Glass(right, Group(true), last.Dark);
        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var area = part.Area;
            var ink = (part.Kind == Kind.Start ? first : last).Dark ? Bubble.Ink : Paint.White;
            var open = panel.Open && Of(part.Kind) == panel.Shown;
            g.DrawRectangle(Paint.Brush(Paint.White, 0.01), null, area); // Nothing at all could not be clicked.
            if (open) Glass(under, area, last.Dark);
            else if (i == hover) g.Pill(new(area.X, 3, area.Width, High - 6), 13, Paint.Brush(ink, 0.12));
            double at = area.X + Pad, middle = High / 2;
            switch (part.Kind)
            {
                case Kind.Start:
                    // Whole pixels, or one of the four panes looks larger than the others.
                    double side = Math.Round(6.6 * screen.Scale) / screen.Scale, gap = Math.Max(1, Math.Round(1.3 * screen.Scale)) / screen.Scale;
                    double l = Math.Round((area.X + area.Width / 2 - side - gap / 2) * screen.Scale) / screen.Scale, t = Math.Round((middle - side - gap / 2) * screen.Scale) / screen.Scale;
                    foreach (var dx in new[] { 0, side + gap })
                        foreach (var dy in new[] { 0, side + gap })
                            g.Pill(new(l + dx, t + dy, side, side), 1.1, Paint.Brush(ink));
                    break;
                case Kind.Date: g.Label(part.Text, at, middle, Letter, FontWeights.SemiBold, ink); break;
                case Kind.Letters:
                    g.Pill(new(at, middle - 8, area.Width - 2 * Pad, 16), 4.5, Paint.Brush(ink));
                    g.Label(part.Text, area.X + area.Width / 2, middle, 10.5, FontWeights.Bold, ink == Paint.White ? Bubble.Ink : Paint.White, align: TextAlignment.Center);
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
