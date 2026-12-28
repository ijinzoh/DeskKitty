using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// Network, sound, battery and the clock in the lower right corner. A Mac has them in its menu bar, so they are
/// not in the Dock itself.
/// </summary>
internal sealed class DockCorner : Tile
{
    private const double Edge = 14, Clock = 78, Each = 30, Wide = 250, High = 118, Below = 6, Tall = 44;
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
    private static readonly Effect Shade = Frozen(new DropShadowEffect { BlurRadius = 7, ShadowDepth = 0.5, Opacity = 0.55, Color = Colors.Black });
    private readonly SystemStatus status;
    private readonly WidgetWindow window;
    private readonly List<(Rect Area, string Name, Action Open)> parts = [];
    private readonly GlassBar bar = new();
    private readonly Pane pane = new();
    private Scenery? behind;
    private DisplayInfo display = Displays.Primary;
    private Rect screen;
    private double middle;
    private bool plate, light;
    private int hover = -1;

    /// <summary>Opens the menu of the Dock above a point.</summary>
    public required Action<DockCorner, Point> Options { get; init; }
    public WidgetWindow Window => window;
    public IReadOnlyList<(Rect Area, string Name, Action Open)> Parts => parts;

    public DockCorner(SystemStatus status) : base("인터넷, 소리와 시계")
    {
        this.status = status;
        window = new("Dock 시계", this, Level.Top);
    }

    private int Icons => status.Battery is null ? 2 : 3;
    /// <summary>What the Dock leaves free for it.</summary>
    public double Room => Edge + Clock + Icons * Each + 18;

    /// <summary><paramref name="center"/> is the middle of the Dock and <paramref name="floor"/> the lowest line. Over windows it needs a plate.</summary>
    public void Place(DisplayInfo on, double floor, double center, bool overWindows)
    {
        display = on;
        var all = on.Frame;
        window.Place(new(all.Right - Wide, floor - High, Wide, High));
        screen = new(all.X - all.Right + Wide, all.Y - floor + High, all.W, all.H);
        middle = High - (floor - center);
        plate = overWindows;
        Update();
    }

    /// <summary>The Dock comes and goes with <paramref name="open"/> from 0 to 1.</summary>
    public void Show(double open)
    {
        if (open > 0) Opacity = open;
        else hover = -1;
        window.SetVisible(open > 0);
    }

    public void Update()
    {
        parts.Clear();
        var x = Wide - Edge - Clock;
        var now = DateTime.Now;
        void Add(double width, string name, Action open)
        {
            parts.Add((new(x, middle - Tall / 2, width, Tall), name, open));
            x -= Each;
        }
        static void Quick() => Native.Press(0x5B, 0x41);
        Add(Clock, now.ToString("M월 d일 dddd", Korean), () => Shell.Open("ms-actioncenter:")); // Notifications and the calendar.
        if (status.Battery is { } level) Add(Each, $"배터리 {level * 100:0}%" + (status.Charging ? ", 충전 중" : ""), Quick);
        Add(Each, status.Muted ? "소리 꺼짐" : "소리 켜짐", Quick);
        Add(Each, status.Network switch { Link.Wireless => "와이파이 연결됨", Link.Wired => "유선 인터넷 연결됨", _ => "인터넷 연결 안 됨" }, Quick);
        // Dark letters on a light wallpaper, like the menu bar of a Mac.
        light = !plate && DockArt.Light(All, screen) > 0.66;
        Effect = plate || light ? null : Shade;
        AutomationProperties.SetHelpText(this, string.Join(", ", parts.ConvertAll(p => p.Name)));
        InvalidateVisual();
    }

    /// <summary>The screen behind it without a name.</summary>
    public Shot? Clean { get; private set; }

    private Point Origin
    {
        get
        {
            var (x, y, _, _) = display.ToPixels(window.Frame);
            return new(x, y);
        }
    }

    private Rect All => Rect.Union(parts[^1].Area, parts[0].Area);
    private int Hit(Point p) => parts.FindIndex(a => a.Area.Contains(p));

    /// <summary>The part whose name is shown, or -1.</summary>
    public int Hover
    {
        get => hover;
        set
        {
            if (hover == value) return;
            if (hover < 0)
            {
                // Before the name covers it.
                Clean = Shot.Take(display, window.Frame);
                behind = Clean?.Behind(Clean.X, Clean.Y, Clean.W * 2, Clean.H * 2, Bubble.Blur * display.Scale);
            }
            hover = value;
            InvalidateVisual();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e) => Hover = Hit(e.GetPosition(this));
    protected override void OnMouseLeave(MouseEventArgs e) => Hover = -1;

    protected override void OnClick(Point p)
    {
        if (Hit(p) is >= 0 and var i) parts[i].Open();
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Hover = -1;
        Options(this, new(e.GetPosition(this).X, middle - Tall / 2 - 6));
    }

    protected override void OnRender(DrawingContext g)
    {
        if (parts.Count == 0) return;
        var ink = light ? 0x1b2130 : Paint.White;
        if (plate) bar.Draw(g, Origin, display.Scale, Rect.Inflate(All, 4, 0), Tall / 2, Wide);
        else g.DrawRectangle(Paint.Brush(Paint.White, 0.01), null, All); // Nothing at all could not be clicked.
        if (hover >= 0 && hover < parts.Count) g.Pill(parts[hover].Area, 10, Paint.Brush(ink, 0.14));

        double At(int i) => parts[i].Area.X + Each / 2;
        var right = parts[0].Area.Right - 6;
        var now = DateTime.Now;
        g.Label(now.ToString("tt h:mm", Korean), right, middle - 9, 13.5, FontWeights.SemiBold, ink, align: TextAlignment.Right);
        g.Label($"{now.Month}월 {now.Day}일", right, middle + 9, 12.5, FontWeights.Medium, ink, align: TextAlignment.Right);
        var next = 1;
        if (status.Battery is { } level)
        {
            var x = At(next++);
            g.Draw(Icon.Battery, x, middle, 19, false, ink);
            const double k = 19 / 24.0;
            var fill = level < 0.2 && !status.Charging ? (light ? 0xc4362c : 0xffa7a0) : status.Charging ? (light ? 0x1d7a52 : 0xb3edd6) : ink;
            g.Pill(new(x - 9.5 + 4.4 * k, middle - 2.6 * k, Math.Max(1.5, 12.2 * k * level), 5.2 * k), 0.8, Paint.Brush(fill));
        }
        g.Draw(status.Muted ? Icon.Muted : Icon.Sound, At(next++), middle, 19, false, ink);
        g.Draw(status.Network switch { Link.Wireless => Icon.Wireless, Link.Wired => Icon.Wired, _ => Icon.Offline }, At(next), middle, 19, false, ink);
        if (hover >= 0 && hover < parts.Count)
        {
            var area = parts[hover].Area;
            Bubble.Label(g, pane, behind, Origin, display.Scale, Wide, parts[hover].Name, area.X + area.Width / 2, area.Y - 2);
        }
    }

    private static Effect Frozen(Effect effect)
    {
        effect.Freeze();
        return effect;
    }
}
