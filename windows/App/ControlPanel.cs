using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// What an item of the top bar opens, on cards of glass: only the network, the sound or the battery, or all of them
/// together with the brightness, like the menus and the Control Center of a Mac.
/// </summary>
internal sealed class ControlPanel : Tile
{
    public enum View { All, Network, Sound, Battery }
    public enum Card { Network, Battery, Brightness, Sound, Quick, Networks, NetworkSettings, SoundSettings, BatterySettings }
    private const double Wide = 320, Gap = 8, Inside = 24, Line = 40 + 2 * Inside, Slider = 100, Button = 48, Round = 26, Shade = Bubble.Shade;
    private const int Blue = 0x0071e3;

    private readonly WidgetWindow window;
    private readonly SystemStatus status;
    private readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromMilliseconds(42) };
    private readonly Dictionary<Card, Pane> panes = [];
    private readonly TranslateTransform slide = new();
    private readonly Latest sound, light;
    private List<(Card Card, Rect Area)> cards = [];
    private DisplayInfo screen = Displays.Primary;
    private Scenery? behind;
    private double? brightness, volume;
    private Card? held;
    private int hover = -1, turn;
    private bool open;
    private GlassLook look = GlassLook.Night;
    private nint front;
    private double left, top;
    private string? name;

    public Action Closed { get; init; } = () => { };
    public bool Open => open;
    public View Shown { get; private set; }
    public WidgetWindow Window => window;
    public IReadOnlyList<(Card Card, Rect Area)> Cards => cards;
    public GlassLook Look => look;

    public ControlPanel(SystemStatus status) : base("와이파이, 배터리, 화면 밝기와 소리")
    {
        this.status = status;
        window = new("상단 바 조절", this, Level.Top);
        RenderTransform = slide;
        sound = new(SystemStatus.Volume);
        light = new(v => Brightness.Set(screen, v));
        watch.Tick += (_, _) => Watch();
        HwndSource.FromHwnd(window.Handle)!.AddHook((nint _, int message, nint _, nint _, ref bool _) =>
        {
            if (message == 0x312) Close(); // Esc
            return IntPtr.Zero;
        });
    }

    /// <summary>Opens it, or changes to other cards when it is open.</summary>
    /// <param name="left">Where it starts, if there is room to the right.</param>
    public async void Show(View view, DisplayInfo on, double left, double top)
    {
        var me = ++turn;
        var again = open;
        if (!again) front = Native.GetForegroundWindow();
        (screen, this.left, this.top, open, Shown, held, hover) = (on, left, top, true, view, null, -1);
        // A monitor that does not answer takes long, so its card comes later and what is known opens at once.
        var asked = Task.Run(() => (Name: view is View.All or View.Network ? SystemStatus.NetworkName() : null,
            Volume: view is View.All or View.Sound ? SystemStatus.Volume() : null, Light: view == View.All ? Brightness.Read(on) : null));
        await Task.WhenAny(asked, Task.Delay(250));
        if (me != turn) return;
        (name, volume, brightness) = asked.IsCompleted ? asked.Result : (null, null, null);
        Arrange();
        if (!again)
        {
            const uint once = 0x4000;
            Native.RegisterHotKey(window.Handle, 1, once, 0x1B);
            window.SetVisible(true);
            window.Raise();
            Move(true);
            watch.Start();
        }
        if (asked.IsCompleted) return;
        var late = await asked;
        if (me != turn) return;
        (name, volume, brightness) = late;
        Arrange();
    }

    public void Close()
    {
        if (!open) return;
        open = false;
        turn++;
        held = null;
        hover = -1;
        watch.Stop();
        Native.UnregisterHotKey(window.Handle, 1);
        Move(false);
        Closed();
    }

    private void Move(bool comes)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            BeginAnimation(OpacityProperty, null);
            slide.BeginAnimation(TranslateTransform.YProperty, null);
            (Opacity, slide.Y) = (1, 0);
            if (!comes) Gone();
            return;
        }
        var time = TimeSpan.FromMilliseconds(comes ? 260 : 220);
        var ease = new CubicEase { EasingMode = comes ? EasingMode.EaseOut : EasingMode.EaseIn };
        var fade = new DoubleAnimation(comes ? 1 : 0, time) { EasingFunction = ease };
        if (comes) fade.From = 0;
        else fade.Completed += (_, _) => { if (!open) Gone(); };
        BeginAnimation(OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(comes ? 0 : -8, time) { EasingFunction = ease, From = comes ? -8 : null });
    }

    private void Gone()
    {
        window.SetVisible(false);
        behind = null;
        panes.Clear();
    }

    private void Watch()
    {
        // A click beside it or another window in front closes it. The bar itself decides about its own clicks.
        if (Native.GetForegroundWindow() is not 0 and var now && now != front) { Close(); return; }
        if ((Native.GetAsyncKeyState(1) & 0x8000) == 0 && (Native.GetAsyncKeyState(2) & 0x8000) == 0 || held is not null) return;
        var at = Displays.Cursor(out _);
        var body = new Box(window.Frame.X + Shade, window.Frame.Y, window.Frame.W - 2 * Shade, window.Frame.H - Shade);
        if (!body.Contains(at) && at.Y > top - 8) Close();
    }

    // Look

    private void Arrange()
    {
        var next = new List<(Card, Rect)>();
        double x = Shade, y = Shade;
        void Add(Card card, double height)
        {
            next.Add((card, new(x, y, Wide, height)));
            y += height + Gap;
        }
        switch (Shown)
        {
            case View.Network:
                Add(Card.Network, Line);
                if (status.Network != Link.Wired) Add(Card.Networks, Button);
                Add(Card.NetworkSettings, Button);
                break;
            case View.Sound:
                if (volume is not null) Add(Card.Sound, Slider);
                Add(Card.SoundSettings, Button);
                break;
            case View.Battery:
                Add(Card.Battery, Line);
                Add(Card.BatterySettings, Button);
                break;
            default:
                if (status.Battery is null) Add(Card.Network, Line);
                else
                {
                    const double half = (Wide - Gap) / 2, tall = 136;
                    next.Add((Card.Network, new(x, y, half, tall)));
                    next.Add((Card.Battery, new(x + half + Gap, y, half, tall)));
                    y += tall + Gap;
                }
                if (brightness is not null) Add(Card.Brightness, Slider);
                if (volume is not null) Add(Card.Sound, Slider);
                Add(Card.Quick, Button);
                break;
        }
        y -= Gap;
        cards = next;
        var frame = new Box(Math.Min(left, screen.Frame.Right - 16 - Wide) - Shade, top - Shade, Wide + 2 * Shade, y + Shade);
        // A card that comes later is on a part of the screen that was not read before.
        if (!window.IsVisible || frame != window.Frame)
        {
            var hidden = window.IsVisible;
            if (hidden)
            {
                window.SetVisible(false);
                Native.DwmFlush(); // Until it is off the screen, it would be seen through its own glass.
            }
            var shot = Shot.Take(screen, frame);
            if (hidden) window.SetVisible(true);
            window.Place(frame);
            behind = shot?.Behind(shot.X, shot.Y, shot.W * 2, shot.H * 2, 7 * screen.Scale);
            look = GlassLook.Dusk(behind is null ? 1 : Brightest(behind));
        }
        AutomationProperties.SetHelpText(this, string.Join(", ", cards.Select(c => Title(c.Card) + " " + Detail(c.Card))));
        InvalidateVisual();
    }

    /// <summary>The text is white, so the glass is as dark as the brighter part of what is behind it needs.</summary>
    private static double Brightest(Scenery s)
    {
        var counts = new int[256];
        for (var i = 0; i < s.Soft.Length; i += 4) counts[(114 * s.Soft[i] + 587 * s.Soft[i + 1] + 299 * s.Soft[i + 2]) / 1000]++;
        int left = s.W * s.H / 7, value = 255;
        while (value > 0 && (left -= counts[value]) > 0) value--;
        return value / 255.0;
    }

    private string Title(Card card) => card switch
    {
        Card.Network => status.Network == Link.Wired ? "유선 인터넷" : "와이파이",
        Card.Battery => "배터리",
        Card.Brightness => "화면 밝기",
        Card.Sound => "소리",
        Card.Networks => "다른 네트워크 고르기",
        Card.NetworkSettings => "네트워크 설정",
        Card.SoundSettings => "소리 설정",
        Card.BatterySettings => "배터리 설정",
        _ => "Windows 빠른 설정",
    };

    private string Detail(Card card) => card switch
    {
        Card.Network => status.Network == Link.None ? "연결 안 됨" : status.Network == Link.Wireless && name is not null ? name : "연결됨",
        Card.Battery => $"{status.Battery * 100:0}%" + (status.Charging ? status.Filling ? ", 충전 중" : ", 전원 연결됨"
            : Shown == View.Battery && status.Left is { } t ? ", " + (t.TotalHours >= 1 ? $"{(int)t.TotalHours}시간 " : "") + $"{t.Minutes}분 남음" : ""),
        Card.Brightness => $"{brightness * 100:0}%",
        Card.Sound => $"{volume * 100:0}%",
        _ => "",
    };

    private double? Value(Card card) => card == Card.Brightness ? brightness : card == Card.Sound ? volume : null;

    private static bool Simple(Card card) => card >= Card.Quick;
    /// <summary>In its own window the network or the battery is only told, and buttons follow.</summary>
    private bool Usable(Card card) => Simple(card) || (Shown == View.All && Value(card) is null);

    /// <summary>Where the middle of the knob moves.</summary>
    private static (double From, double To, double Y) Track(Rect r) => (r.X + Inside + 28 + 18, r.Right - Inside - 18, r.Y + 64);

    protected override void OnRender(DrawingContext g)
    {
        var (x, y, _, _) = screen.ToPixels(window.Frame);
        for (var i = 0; i < cards.Count; i++)
        {
            var (card, r) = cards[i];
            if (!panes.TryGetValue(card, out var pane)) panes[card] = pane = new();
            var round = Math.Min(Round, r.Height / 2);
            pane.Draw(g, behind, new(x, y), screen.Scale, r, round, null, look, Rect.Inflate(r, Shade, Shade));
            if (i == hover && Usable(card)) g.Pill(r, round, Paint.Brush(Paint.White, 0.1));
        }
        OnGlass(Write);
    }

    protected override void Write(DrawingContext g)
    {
        const int ink = Paint.White;
        foreach (var (card, r) in cards)
        {
            switch (card)
            {
                case Card.Network or Card.Battery:
                    var low = r.Height <= Line; // One line, when it has the whole width.
                    var middle = new Point(r.X + Inside + 20, r.Y + Inside + 20);
                    var live = card == Card.Network && status.Network != Link.None;
                    g.DrawEllipse(Paint.Brush(live ? Blue : ink, live ? 1 : 0.16), null, middle, 20, 20);
                    if (card == Card.Network) g.Network(status.Network, middle.X, middle.Y, 22, live ? Paint.White : ink);
                    else g.Battery(middle.X, middle.Y, 24, status.Battery ?? 0, status.Charging, ink);
                    var (tx, ty) = low ? (middle.X + 20 + 16, r.Y + Inside + 10) : (r.X + Inside, r.Y + Inside + 58);
                    g.Label(Title(card), tx, ty, 14, FontWeights.SemiBold, ink);
                    g.Label(Detail(card), tx, ty + 20, 14, FontWeights.Normal, ink, max: r.Right - Inside - tx);
                    break;
                case >= Card.Quick:
                    g.Label(Title(card), r.X + Inside, r.Y + r.Height / 2, 14, FontWeights.SemiBold, ink);
                    g.Draw(Icon.Right, r.Right - Inside - 8, r.Y + r.Height / 2, 16, false, ink, stroke: 2.4);
                    break;
                default:
                    var value = Value(card) ?? 0;
                    g.Label(Title(card), r.X + Inside, r.Y + Inside + 10, 14, FontWeights.SemiBold, ink);
                    g.Label(Detail(card), r.Right - Inside, r.Y + Inside + 10, 14, FontWeights.Normal, ink, align: TextAlignment.Right);
                    var (from, to, line) = Track(r);
                    if (card == Card.Sound) g.Volume(value < 0.005, r.X + Inside + 10, line, 20, ink);
                    else g.Draw(Icon.Sun, r.X + Inside + 10, line, 20, false, ink, stroke: 2.1);
                    var knob = from + (to - from) * value;
                    g.Pill(new(from - 18, line - 4, to - from + 36, 8), 4, Paint.Brush(ink, 0.28));
                    g.Pill(new(from - 18, line - 4, knob - from + 18, 8), 4, Paint.Brush(ink));
                    for (var s = 3; s > 0; s--) g.Pill(new(knob - 18 - s * 0.6, line - 12 + 0.6, 36 + s * 1.2, 24 + s * 0.9), 12 + s * 0.6, Paint.Brush(0x001030, 0.07));
                    g.Pill(new(knob - 18, line - 12, 36, 24), 12, Knob, Paint.Line(0x001030, 0.14, 0.5));
                    break;
            }
        }
    }

    private static readonly Brush Knob = Frozen(new LinearGradientBrush(Color.FromArgb(0xFA, 255, 255, 255), Color.FromArgb(0xE0, 0xF2, 0xF6, 0xFC), 90));
    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    // Use

    private int Hit(Point p) => cards.FindIndex(c => c.Area.Contains(p));

    private void Slide(Card card, Point p)
    {
        var (from, to, _) = Track(cards.Find(c => c.Card == card).Area);
        var value = Math.Round(Math.Clamp((p.X - from) / (to - from), 0, 1), 2);
        if (value == Value(card)) return;
        if (card == Card.Sound) sound.Set((volume = value).Value);
        else light.Set((brightness = value).Value);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var p = e.GetPosition(this);
        // The upper half has only the name.
        if (Hit(p) is >= 0 and var i && Value(cards[i].Card) is not null && p.Y > cards[i].Area.Y + 44) Slide((held = cards[i].Card).Value, p);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (held is { } card) { Slide(card, p); return; }
        var i = Hit(p);
        if (i == hover) return;
        hover = i;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (hover < 0 || held is not null) return;
        hover = -1;
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var p = e.GetPosition(this);
        if (Hit(p) is not (>= 0 and var i) || Value(cards[i].Card) is not { } value) return;
        var (from, to, _) = Track(cards[i].Area);
        Slide(cards[i].Card, new(from + (to - from) * (value + Math.Sign(e.Delta) * 0.04), p.Y));
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => held = null;

    protected override void OnClick(Point p)
    {
        if (Hit(p) is not (>= 0 and var i) || !Usable(cards[i].Card)) return;
        var card = cards[i].Card;
        Close();
        if (card == Card.Quick) Native.Press(0x5B, 0x41);
        else Shell.Open(card switch
        {
            Card.Networks => "ms-availablenetworks:",
            Card.Network when status.Network != Link.Wired => "ms-availablenetworks:",
            Card.Network or Card.NetworkSettings => "ms-settings:network",
            Card.SoundSettings => "ms-settings:sound",
            _ => "ms-settings:powersleep",
        });
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) => e.Handled = true;

    /// <summary>Sets a value on another thread. While it is busy only the newest one waits.</summary>
    private sealed class Latest(Action<double> set)
    {
        private double? next;
        private bool busy;

        public async void Set(double value)
        {
            next = value;
            if (busy) return;
            busy = true;
            while (next is { } now)
            {
                next = null;
                await Task.Run(() => set(now));
            }
            busy = false;
        }
    }

#if DESKKITTY_TESTS
    public double? Sound => volume;
    public Native.POINT At(Card card, double part)
    {
        var (from, to, y) = Track(cards.Find(c => c.Card == card).Area);
        var p = PointToScreen(new(from + (to - from) * part, y));
        return new() { X = (int)p.X, Y = (int)p.Y };
    }
#endif
}
