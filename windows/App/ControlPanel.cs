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
/// What an item of the top bar opens, on cards of glass: only the network, the sound, the battery or the month, or
/// everything together with Bluetooth and the brightness, like the menus and the Control Center of a Mac.
/// </summary>
internal sealed class ControlPanel : Tile
{
    public enum View { All, Network, Sound, Battery, Date }
    public enum Card { Network, Bluetooth, Battery, Brightness, Sound, Month, Quick, Networks, NetworkSettings, SoundSettings, BatterySettings, Notices }
    /// <summary>The sizes of the Control Center of macOS, measured on a Mac.</summary>
    public const double Wide = 292;
    private const double Gap = 8, Inside = 13, High = 62, Button = 30, Weeks = 78, Week = 28, Round = 20, Shade = Bubble.Shade;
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
    /// <summary>The arrow of the month below the pointer.</summary>
    private Rect? arrow;
    private bool open;
    private GlassLook look = GlassLook.Panel(1);
    private nint front;
    private double left, top;
    private string? name;
    /// <summary>Whether Bluetooth is on. It stays known, so that the next time everything is in its place at once.</summary>
    private bool? bluetooth;
    private IReadOnlyList<string> devices = [];
    /// <summary>The next click really switches Bluetooth off, although a device is connected. It could be the mouse.</summary>
    private bool warned;
    private int switched;
    /// <summary>The first day of the month on screen.</summary>
    private DateTime month;

    public Action Closed { get; init; } = () => { };
    public bool Open => open;
    public View Shown { get; private set; }
    public WidgetWindow Window => window;
    public IReadOnlyList<(Card Card, Rect Area)> Cards => cards;
    public GlassLook Look => look;

    public ControlPanel(SystemStatus status) : base("와이파이, 블루투스, 배터리, 화면 밝기, 소리와 달력")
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
        (warned, month, arrow) = (false, First(DateTime.Today), null);
        // A monitor that does not answer takes long, so its card comes later and what is known opens at once.
        var asked = Task.Run(() => (Name: view is View.All or View.Network ? SystemStatus.NetworkName() : null,
            Volume: view is View.All or View.Sound ? SystemStatus.Volume() : null, Light: view == View.All ? Brightness.Read(on) : null));
        if (view == View.All) Ask(me);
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

    private async void Ask(int me)
    {
        var known = await Task.Run(() => Bluetooth.On);
        if (me != turn) return;
        var other = known is null != bluetooth is null;
        bluetooth = known;
        if (cards.Count > 0 && window.IsVisible) { if (other) Arrange(); else InvalidateVisual(); }
        devices = known == true ? await Task.Run(() => Bluetooth.Connected) : [];
        if (me == turn) InvalidateVisual();
    }

    private async void Switch()
    {
        if (bluetooth is not { } was) return;
        if (was && devices.Count > 0 && !warned)
        {
            warned = true;
            InvalidateVisual();
            return;
        }
        var (me, mine) = (turn, ++switched);
        (warned, bluetooth) = (false, !was);
        if (was) devices = [];
        InvalidateVisual();
        if (!await Task.Run(() => Bluetooth.Set(!was)))
        {
            if (me != turn || mine != switched) return;
            Close();
            Shell.Open("ms-settings:bluetooth");
            return;
        }
        // Devices come back by themselves, but not at once.
        for (var i = 0; !was && i < 4; i++)
        {
            await Task.Delay(1500);
            if (me != turn || mine != switched) return;
            devices = await Task.Run(() => Bluetooth.Connected);
            if (me != turn || mine != switched) return;
            InvalidateVisual();
        }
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
        void Add(Card card)
        {
            next.Add((card, new(x, y, Wide, High)));
            y += High + Gap;
        }
        void Buttons(params Card[] those)
        {
            var wide = those.Select(c => Math.Ceiling(Paint.Text(Title(c), 12, FontWeights.SemiBold, Paint.Brush(0)).Width) + 28).ToArray();
            var at = x + (Wide - wide.Sum() - Gap * (wide.Length - 1)) / 2;
            for (var i = 0; i < wide.Length; at += wide[i++] + Gap) next.Add((those[i], new(Math.Round(at), y, wide[i], Button)));
            y += Button + Gap;
        }
        switch (Shown)
        {
            case View.Network:
                Add(Card.Network);
                if (status.Network != Link.Wired) Buttons(Card.Networks, Card.NetworkSettings);
                else Buttons(Card.NetworkSettings);
                break;
            case View.Sound:
                if (volume is not null) Add(Card.Sound);
                Buttons(Card.SoundSettings);
                break;
            case View.Battery:
                Add(Card.Battery);
                Buttons(Card.BatterySettings);
                break;
            case View.Date:
                next.Add((Card.Month, new(x, y, Wide, Weeks + 6 * Week)));
                y += Weeks + 6 * Week + Gap;
                Buttons(Card.Notices);
                break;
            default:
                Card? beside = bluetooth is not null ? Card.Bluetooth : status.Battery is not null ? Card.Battery : null;
                if (beside is not { } second) Add(Card.Network);
                else
                {
                    const double half = (Wide - Gap) / 2;
                    next.Add((Card.Network, new(x, y, half, High)));
                    next.Add((second, new(x + half + Gap, y, half, High)));
                    y += High + Gap;
                    if (second == Card.Bluetooth && status.Battery is not null) Add(Card.Battery);
                }
                if (brightness is not null) Add(Card.Brightness);
                if (volume is not null) Add(Card.Sound);
                Buttons(Card.Quick);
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
            look = GlassLook.Panel(behind is null ? 1 : behind.Brightest());
        }
        AutomationProperties.SetHelpText(this, string.Join(", ", cards.Select(c => Title(c.Card) + " " + Detail(c.Card))));
        InvalidateVisual();
    }

    private string Title(Card card) => card switch
    {
        Card.Network => status.Network == Link.Wired ? "유선 인터넷" : "와이파이",
        Card.Bluetooth => "블루투스",
        Card.Month => $"{month.Year}년 {month.Month}월",
        Card.Notices => "Windows 알림",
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
            : (Shown == View.Battery || bluetooth is not null) && status.Left is { } t ? ", " + (t.TotalHours >= 1 ? $"{(int)t.TotalHours}시간 " : "") + $"{t.Minutes}분 남음" : ""),
        Card.Bluetooth => warned ? "다시 누르면 끔" : bluetooth != true ? "꺼짐" : devices.Count == 0 ? "켜짐" : devices.Count == 1 ? devices[0] : $"기기 {devices.Count}개",
        Card.Brightness => $"{brightness * 100:0}%",
        Card.Sound => $"{volume * 100:0}%",
        _ => "",
    };

    private double? Value(Card card) => card == Card.Brightness ? brightness : card == Card.Sound ? volume : null;

    private static bool Simple(Card card) => card >= Card.Quick;
    /// <summary>In its own window the network or the battery is only told, and buttons follow.</summary>
    private bool Usable(Card card) => Simple(card) || (Shown == View.All && Value(card) is null);

    private static DateTime First(DateTime day) => new(day.Year, day.Month, 1);
    private static Rect Circle(Rect r) => new(r.X + Inside, r.Y + (r.Height - 36) / 2, 36, 36);
    /// <summary>The arrows beside the name of the month.</summary>
    private static (Rect Back, Rect Next) Arrows(Rect r) => (new(r.Right - 8 - 72, r.Y + 6, 36, 36), new(r.Right - 8 - 36, r.Y + 6, 36, 36));

    /// <summary>The line between the two icons of a slider.</summary>
    private static (double From, double To, double Y) Track(Rect r) => (r.X + Inside + 24, r.Right - Inside - 28, r.Y + 42);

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
                case Card.Network or Card.Bluetooth or Card.Battery:
                    var middle = new Point(r.X + Inside + 18, r.Y + r.Height / 2);
                    var live = card == Card.Network ? status.Network != Link.None : card == Card.Bluetooth && bluetooth == true;
                    g.DrawEllipse(Paint.Brush(live ? Blue : ink, live ? 1 : 0.16), null, middle, 18, 18);
                    if (card == Card.Network) g.Network(status.Network, middle.X, middle.Y, 20, live ? Paint.White : ink);
                    else if (card == Card.Bluetooth) g.Bluetooth(middle.X, middle.Y, 21, ink);
                    else g.Battery(middle.X, middle.Y, 22, status.Battery ?? 0, status.Charging, ink);
                    var tx = middle.X + 18 + 8;
                    g.Label(Title(card), tx, middle.Y - 8, 13, FontWeights.SemiBold, ink);
                    // In half the width there is only room for the number. The flash in the battery tells the rest.
                    g.Label(r.Width < Wide && card == Card.Battery ? $"{status.Battery * 100:0}%" : Detail(card), tx, middle.Y + 9, 12, FontWeights.Normal, ink, max: r.Right - 8 - tx);
                    break;
                case Card.Month:
                    Draw(g, r);
                    break;
                case >= Card.Quick:
                    g.Label(Title(card), r.X + r.Width / 2, r.Y + r.Height / 2, 12, FontWeights.SemiBold, ink, align: TextAlignment.Center);
                    break;
                default:
                    var value = Value(card) ?? 0;
                    var used = held == card || (held is null && hover >= 0 && hover < cards.Count && cards[hover].Card == card);
                    g.Label(Title(card), r.X + Inside, r.Y + 19, 13, FontWeights.SemiBold, ink);
                    var (from, to, line) = Track(r);
                    double low = r.X + Inside + 7, high = r.Right - Inside - 9;
                    if (card == Card.Sound)
                    {
                        g.Volume(value < 0.005, low + 2, line, 16, ink, waves: false);
                        g.Volume(false, high, line, 18, ink);
                    }
                    else
                    {
                        g.Draw(Icon.Sun, low, line, 14, false, ink, stroke: 2.2);
                        g.Draw(Icon.Sun, high, line, 19, false, ink, stroke: 2.2);
                    }
                    g.Pill(new(from, line - 2, to - from, 4), 2, Paint.Brush(ink, 0.28));
                    g.Pill(new(from, line - 2, (to - from) * value, 4), 2, Paint.Brush(ink));
                    if (!used) break;
                    // As on the Mac the knob only comes with the pointer, and the number with it.
                    g.Label(Detail(card), r.Right - Inside, r.Y + 19, 12, FontWeights.Normal, ink, align: TextAlignment.Right);
                    var knob = Math.Clamp(from + (to - from) * value, from + 11, to - 11);
                    for (var s = 3; s > 0; s--) g.Pill(new(knob - 11 - s * 0.6, line - 7 + 0.6, 22 + s * 1.2, 14 + s * 0.9), 7 + s * 0.6, Paint.Brush(0x001030, 0.07));
                    g.Pill(new(knob - 11, line - 7, 22, 14), 7, Knob, Paint.Line(0x001030, 0.14, 0.5));
                    break;
            }
        }
    }

    private void Draw(DrawingContext g, Rect r)
    {
        const string names = "일월화수목금토";
        g.Label(Title(Card.Month), r.X + Inside + 6, r.Y + 24, 14, FontWeights.SemiBold, Paint.White);
        var (back, next) = Arrows(r);
        foreach (var (area, icon) in new[] { (back, Icon.Left), (next, Icon.Right) })
        {
            var middle = new Point(area.X + area.Width / 2, area.Y + area.Height / 2);
            if (arrow == area) g.DrawEllipse(Paint.Brush(Paint.White, 0.18), null, middle, 14, 14);
            g.Draw(icon, middle.X, middle.Y, 15, false, Paint.White, stroke: 2.4);
        }
        var (start, step) = (TodoList.MonthStart(month), (r.Width - 2 * Inside) / 7);
        for (var i = 0; i < 7; i++) g.Label($"{names[i]}", r.X + Inside + (i + 0.5) * step, r.Y + 55, 11, FontWeights.SemiBold, Paint.White, 0.75, TextAlignment.Center);
        for (var i = 0; i < TodoList.MonthDays; i++)
        {
            var day = start.AddDays(i);
            double x = r.X + Inside + (i % 7 + 0.5) * step, y = r.Y + Weeks - 5 + (i / 7 + 0.5) * Week;
            var today = day == DateTime.Today;
            if (today) g.Head(x, y, 26, 0.34); // As in the calendar widget.
            g.Label($"{day.Day}", x, y, 13, today ? FontWeights.Bold : FontWeights.SemiBold, Paint.White, day.Month == month.Month ? 1 : 0.4, TextAlignment.Center);
        }
    }

    private void Turn(int months)
    {
        month = months == 0 ? First(DateTime.Today) : month.AddMonths(months);
        AutomationProperties.SetHelpText(this, Title(Card.Month));
        InvalidateVisual();
    }

    private static readonly Brush Knob = Frozen(new LinearGradientBrush(Color.FromArgb(0xFA, 255, 255, 255), Color.FromArgb(0xE0, 0xF2, 0xF6, 0xFC), 90));
    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    // Use

    /// <summary>The buttons are as low as on a Mac, but easier to hit than they look.</summary>
    private int Hit(Point p) => cards.FindIndex(c => (Simple(c.Card) ? Rect.Inflate(c.Area, Gap / 2, Gap) : c.Area).Contains(p));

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
        if (Hit(p) is >= 0 and var i && Value(cards[i].Card) is not null && p.Y > cards[i].Area.Y + 28) Slide((held = cards[i].Card).Value, p);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (held is { } card) { Slide(card, p); return; }
        var i = Hit(p);
        Rect? over = null;
        if (i >= 0 && cards[i].Card == Card.Month)
        {
            var (back, next) = Arrows(cards[i].Area);
            over = back.Contains(p) ? back : next.Contains(p) ? next : null;
        }
        if (i == hover && over == arrow) return;
        (hover, arrow) = (i, over);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (hover < 0 || held is not null) return;
        (hover, arrow) = (-1, null);
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var p = e.GetPosition(this);
        if (Hit(p) is not (>= 0 and var i)) return;
        if (cards[i].Card == Card.Month) { Turn(-Math.Sign(e.Delta)); return; }
        if (Value(cards[i].Card) is not { } value) return;
        var (from, to, _) = Track(cards[i].Area);
        Slide(cards[i].Card, new(from + (to - from) * (value + Math.Sign(e.Delta) * 0.04), p.Y));
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        held = null;
        hover = Hit(e.GetPosition(this)); // It can have ended beside the card.
        InvalidateVisual();
    }

    protected override void OnClick(Point p)
    {
        if (Hit(p) is not (>= 0 and var i)) return;
        var (card, area) = cards[i];
        if (card == Card.Month)
        {
            var (back, next) = Arrows(area);
            if (back.Contains(p)) Turn(-1);
            else if (next.Contains(p)) Turn(1);
            else if (p.Y < back.Bottom) Turn(0); // The name of the month goes back to today.
            return;
        }
        if (!Usable(card)) return;
        // As on the Mac the circle switches it and the rest shows more.
        if (card == Card.Bluetooth && p.X < Circle(area).Right + 4) { Switch(); return; }
        Close();
        if (card == Card.Quick) Native.Press(0x5B, 0x41);
        else Shell.Open(card switch
        {
            Card.Networks => "ms-availablenetworks:",
            Card.Network when status.Network != Link.Wired => "ms-availablenetworks:",
            Card.Network or Card.NetworkSettings => "ms-settings:network",
            Card.Bluetooth => "ms-settings:bluetooth",
            Card.Notices => "ms-actioncenter:",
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
    public DateTime Month => month;
    public string Told(Card card) => Detail(card);
    public Point Toggle => Middle(Circle(cards.Find(c => c.Card == Card.Bluetooth).Area));
    public Point Next => Middle(Arrows(cards.Find(c => c.Card == Card.Month).Area).Next);
    private static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
    public Native.POINT At(Card card, double part)
    {
        var (from, to, y) = Track(cards.Find(c => c.Card == card).Area);
        var p = PointToScreen(new(from + (to - from) * part, y));
        return new() { X = (int)p.X, Y = (int)p.Y };
    }
#endif
}
