using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>A list in a bubble of glass above an icon of the Dock. It never takes the keyboard from an application.</summary>
internal abstract class DockList : Tile
{
    protected const double Inside = 6;
    private const double Under = Bubble.Tail + 5, Round = 15;
    private const int Chosen = 0x0a66e0;

    private readonly WidgetWindow window;
    private readonly Pane pane = new();
    private Shot? clean;
    private Scenery? behind;
    private Box seen;
    private DisplayInfo screen = Displays.Primary;
    private double tip;
    private int hover = -1;

    protected DockList(string name, string title) : base(name) => window = new(title, this, Level.Top);

    public WidgetWindow Window => window;
    public bool Open => window.IsVisible;
    /// <summary>The row under the pointer, or -1.</summary>
    public int Hover => hover;
    /// <summary>The screen without the list. It is null while the list is closed.</summary>
    public Shot? Clean => Open ? clean : null;

    // What is in it

    protected abstract int Rows { get; }
    /// <summary>The size of what is inside the bubble.</summary>
    protected abstract Size Room { get; }
    /// <summary>The top and height of a row, from the first one.</summary>
    protected abstract (double Top, double Height) Line(int i);
    protected abstract void Paint(DrawingContext g, int i, Rect r, bool chosen);
    protected abstract void Pick(int i);
    /// <summary>What is not a row.</summary>
    protected virtual void Paint(DrawingContext g, Rect inside) { }

    /// <summary>What was above the Dock when a list opens has to be as tall as the tallest one.</summary>
    protected static double Tall(double inside) => Bubble.Shade + 2 * Inside + inside + Under;

    /// <param name="x">The middle of the icon, where the tail is.</param>
    /// <param name="rest">The middle of the icon while the pointer is not on the Dock.</param>
    /// <param name="edge">Where the tail ends.</param>
    /// <param name="shot">Reads the screen before the list covers it.</param>
    protected void Show(DisplayInfo on, double x, double rest, double edge, Func<Shot?> shot)
    {
        screen = on;
        if (!Open)
        {
            clean = shot();
            hover = -1;
        }
        hover = Math.Min(hover, Rows - 1);
        var w = Math.Ceiling(Room.Width) + 2 * (Bubble.Shade + Inside);
        var h = Tall(Room.Height);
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

    public virtual void Close()
    {
        if (!Open) return;
        window.SetVisible(false);
        (hover, clean, behind) = (-1, null, null);
    }

    /// <summary>Whether a point is on the list or on the way to it from the icon, which ends at <paramref name="floor"/>.</summary>
    public bool Covers(Vec p, double floor) => Open && p.X >= seen.X + Bubble.Shade - 4 && p.X <= seen.Right - Bubble.Shade + 4
        && p.Y >= seen.Y + Bubble.Shade - 4 && p.Y <= floor;

    private Rect Body => new(Bubble.Shade, Bubble.Shade, Math.Max(0, ActualWidth - 2 * Bubble.Shade), Math.Max(0, ActualHeight - Bubble.Shade - Under));

    private Rect Place(int i)
    {
        var (top, height) = Line(i);
        return new(Body.X + Inside, Body.Y + Inside + top, Math.Max(0, Body.Width - 2 * Inside), height);
    }

    protected int Hit(Point p)
    {
        for (var i = 0; i < Rows; i++) if (Place(i).Contains(p)) return i;
        return -1;
    }

    /// <summary>Another row is chosen.</summary>
    protected virtual void Lit() { }

    /// <summary>The top of the bubble, in units of the layout.</summary>
    public double Top => seen.Y + Bubble.Shade;
    public DisplayInfo Screen => screen;

    protected void Light(int i)
    {
        if (hover == i) return;
        hover = i;
        InvalidateVisual();
        Lit();
    }

    protected override void OnMouseMove(MouseEventArgs e) => Light(Hit(e.GetPosition(this)));
    protected override void OnMouseLeave(MouseEventArgs e) => Light(-1);

    protected override void OnClick(Point p)
    {
        if (Hit(p) is >= 0 and var i) Pick(i);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e) => e.Handled = true;

    protected override void OnRender(DrawingContext g)
    {
        if (Rows == 0 || ActualWidth < 2 * (Bubble.Shade + Round)) return;
        var (x, y, _, _) = screen.ToPixels(seen);
        pane.Draw(g, behind, new(x, y), screen.Scale, Body, Round, Bubble.Between(tip, Body, Round), GlassLook.Menu, new(0, 0, ActualWidth, ActualHeight));
        for (var i = 0; i < Rows; i++)
        {
            var r = Place(i);
            if (i == hover) g.Pill(r, 9, DeskKitty.Paint.Brush(Chosen));
            Paint(g, i, r, i == hover);
        }
        Paint(g, Rect.Inflate(Body, -Inside, -Inside));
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
