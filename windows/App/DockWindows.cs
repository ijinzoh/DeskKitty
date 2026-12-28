using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>
/// The open windows of an application above its icon, for one with several of them. It takes the place of
/// the name while the pointer is on the icon, and a click goes to a window.
/// </summary>
internal sealed class DockWindows : Tile
{
    private const double Row = 30, Inside = 6, Indent = 12, Under = Bubble.Tail + 5, Round = 15, Narrow = 170, Broad = 320, Letters = 13.5;
    private const int Chosen = 0x0a66e0;
    /// <summary>More of them are in the menu of the icon.</summary>
    public const int Most = 16;
    public const double Tallest = Bubble.Shade + 2 * Inside + Most * Row + Under;

    private readonly WidgetWindow window;
    private readonly Pane pane = new();
    private List<(nint Window, string Title)> rows = [];
    private Shot? clean;
    private Scenery? behind;
    private Box seen;
    private DisplayInfo screen = Displays.Primary;
    private double tip;
    private int hover = -1;

    /// <summary>A window was chosen.</summary>
    public required Action<nint> Choose { get; init; }
    /// <summary>A right click on the list.</summary>
    public required Action Ask { get; init; }
    public WidgetWindow Window => window;
    public IReadOnlyList<(nint Window, string Title)> Rows => rows;
    public bool Open => window.IsVisible;
    public int Hover => hover;
    /// <summary>The screen without the list. It is null while the list is closed.</summary>
    public Shot? Clean => Open ? clean : null;

    public DockWindows() : base("열린 창") => window = new("Dock 창 목록", this, Level.Top);

    /// <param name="x">The middle of the icon.</param>
    /// <param name="edge">Where the tail ends.</param>
    /// <param name="shot">Reads the screen before the list covers it.</param>
    public void Show(DisplayInfo on, string app, IEnumerable<nint> windows, double x, double rest, double edge, Func<Shot?> shot)
    {
        var next = windows.Take(Most).Select(h => (h, WindowTitle.Short(Apps.Title(h), app))).ToList();
        if (!next.SequenceEqual(rows))
        {
            rows = next;
            hover = Math.Min(hover, rows.Count - 1);
            AutomationProperties.SetHelpText(this, string.Join(", ", rows.Select(r => r.Title)));
            InvalidateVisual();
        }
        screen = on;
        if (!Open)
        {
            clean = shot();
            hover = -1;
        }
        var widest = rows.Max(r => Paint.Text(r.Title, Letters, FontWeights.Normal, Paint.Brush(Bubble.Ink)).Width);
        var w = Math.Ceiling(Math.Clamp(widest + 2 * (Inside + Indent) + 2, Narrow, Broad)) + 2 * Bubble.Shade;
        var h = Bubble.Shade + 2 * Inside + rows.Count * Row + Under;
        // It stays where it is while the icon moves a little with the pointer. Only the tail follows.
        var left = Math.Clamp(rest - w / 2, on.Frame.X - Bubble.Shade + 4, Math.Max(on.Frame.X, on.Frame.Right - w + Bubble.Shade - 4));
        var frame = new Box(Math.Round(left), Math.Round(edge + 5 - h), w, h);
        if (frame != seen || !Open)
        {
            seen = frame;
            window.Place(frame);
            var (px, py, pw, ph) = on.ToPixels(frame);
            behind = clean?.Behind(px, py, pw, ph, Bubble.Blur * on.Scale);
            InvalidateVisual();
        }
        var at = Math.Round(x - frame.X);
        if (at != tip)
        {
            tip = at;
            InvalidateVisual();
        }
        if (Open) return;
        window.SetVisible(true);
        window.Raise();
    }

    public void Close()
    {
        if (!Open) return;
        window.SetVisible(false);
        (hover, clean, behind) = (-1, null, null);
    }

    /// <summary>Whether a point is on the list or on the way to it from the icon, which ends at <paramref name="floor"/>.</summary>
    public bool Covers(Vec p, double floor) => Open && p.X >= seen.X + Bubble.Shade - 4 && p.X <= seen.Right - Bubble.Shade + 4
        && p.Y >= seen.Y + Bubble.Shade - 4 && p.Y <= floor;

    private Rect Body => new(Bubble.Shade, Bubble.Shade, Math.Max(0, ActualWidth - 2 * Bubble.Shade), Math.Max(0, ActualHeight - Bubble.Shade - Under));

    private Rect Place(int i) => new(Body.X + Inside, Body.Y + Inside + i * Row, Math.Max(0, Body.Width - 2 * Inside), Row);

    private int Hit(Point p)
    {
        for (var i = 0; i < rows.Count; i++) if (Place(i).Contains(p)) return i;
        return -1;
    }

    private void Light(int i)
    {
        if (hover == i) return;
        hover = i;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e) => Light(Hit(e.GetPosition(this)));
    protected override void OnMouseLeave(MouseEventArgs e) => Light(-1);

    protected override void OnClick(Point p)
    {
        if (Hit(p) is >= 0 and var i) Choose(rows[i].Window);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Ask();
    }

    protected override void OnRender(DrawingContext g)
    {
        if (rows.Count == 0 || ActualWidth < 2 * (Bubble.Shade + Round)) return;
        var (x, y, _, _) = screen.ToPixels(seen);
        pane.Draw(g, behind, new(x, y), screen.Scale, Body, Round, Bubble.Between(tip, Body, Round), GlassLook.Menu, new(0, 0, ActualWidth, ActualHeight));
        for (var i = 0; i < rows.Count; i++)
        {
            var r = Place(i);
            if (i == hover) g.Pill(r, 9, Paint.Brush(Chosen));
            g.Label(rows[i].Title, r.X + Indent, r.Y + Row / 2 - 0.5, Letters, FontWeights.Normal, i == hover ? Paint.White : Bubble.Ink, max: Math.Max(20, r.Width - 2 * Indent));
        }
    }

#if DESKKITTY_TESTS
    /// <summary>Where the tail points and the middle of a row, on the screen in pixels.</summary>
    public double Tip => PointToScreen(new(Bubble.Between(tip, Body, Round), 0)).X;
    public Native.POINT Middle(int i)
    {
        var r = Place(i);
        var p = PointToScreen(new(r.X + r.Width / 2, r.Y + r.Height / 2));
        return new() { X = (int)p.X, Y = (int)p.Y };
    }
#endif
}
