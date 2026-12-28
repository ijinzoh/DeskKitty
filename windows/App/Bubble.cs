using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>The bubble of glass behind the menus and the names of the Dock. Its tail points at an icon.</summary>
internal sealed class Bubble : Decorator
{
    /// <summary>Around the bubble, for its shadow.</summary>
    public const double Shade = 14;
    /// <summary>How much what is behind it is blurred.</summary>
    public const double Blur = 12;
    private const double Inside = 6, Round = 15;
    /// <summary>The height of the tail.</summary>
    public const double Tail = 9;
    public const int Ink = 0x1d1d1f;
    private double tip = double.NaN;

    /// <summary>With a tail at the bottom.</summary>
    public bool Pointed { get; set; }

    /// <summary>Where the tail is. In the middle until it is set.</summary>
    public double Tip
    {
        get => tip;
        set
        {
            tip = value;
            InvalidateVisual();
        }
    }

    /// <summary>The screen behind the menu that is open now, without the menu.</summary>
    public static Shot? Behind { get; set; }

    private readonly Pane pane = new();
    private double Under => Pointed ? Tail + 5 : Shade;

    public Bubble() => Loaded += (_, _) =>
    {
        InvalidateVisual();
        // A menu beside another one gets its place on the screen only after it has opened.
        if (Parent is Popup popup && !watched)
        {
            watched = true;
            popup.Opened += (_, _) => InvalidateVisual();
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (!Placed) InvalidateVisual(); });
    };

    private bool watched;
    /// <summary>Whether the glass shows what is really behind it.</summary>
    public bool Placed => PresentationSource.FromVisual(this) is not null && PointToScreen(new()) == place;

    protected override Size MeasureOverride(Size room)
    {
        const double across = 2 * (Shade + Inside);
        var down = Shade + 2 * Inside + Under;
        Child?.Measure(new(Math.Max(0, room.Width - across), Math.Max(0, room.Height - down)));
        var size = Child?.DesiredSize ?? default;
        return new(size.Width + across, size.Height + down);
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new(Shade + Inside, Shade + Inside,
            Math.Max(0, size.Width - 2 * (Shade + Inside)), Math.Max(0, size.Height - Shade - 2 * Inside - Under)));
        return size;
    }

    protected override void OnRender(DrawingContext g)
    {
        if (!IsLoaded || PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;
        var scale = target.TransformToDevice.M11;
        var origin = PointToScreen(new());
        var body = new Rect(Shade, Shade, Math.Max(0, ActualWidth - 2 * Shade), Math.Max(0, ActualHeight - Shade - Under));
        if (origin != place || behind is null) behind = Behind?.Behind(origin.X, origin.Y, ActualWidth * scale, ActualHeight * scale, Blur * scale);
        place = origin;
        double? tail = Pointed ? Between(double.IsNaN(tip) ? ActualWidth / 2 : tip, body, Round) : null;
        pane.Draw(g, behind, origin, scale, body, Round, tail, GlassLook.Menu, new(0, 0, ActualWidth, ActualHeight));
    }

    private Scenery? behind;
    private Point place;

    /// <summary>The tail is never in a rounded corner.</summary>
    private static double Between(double x, Rect body, double round) => Math.Max(body.Left + round + 11, Math.Min(x, body.Right - round - 11));

    /// <summary>A name above <paramref name="x"/>, <paramref name="y"/>. It stays between 0 and <paramref name="wide"/>.</summary>
    public static void Label(DrawingContext g, Pane pane, Scenery? behind, Point origin, double scale, double wide, string name, double x, double y)
    {
        const double tall = 30;
        var text = Paint.Text(name, 14, FontWeights.Medium, Paint.Brush(Ink));
        var w = Math.Max(56, text.Width + 28);
        var middle = Math.Max(w / 2 + 2, Math.Min(x, wide - w / 2 - 2));
        var top = y - Tail - tall;
        var body = new Rect(middle - w / 2, top, w, tall);
        pane.Draw(g, behind, origin, scale, body, tall / 2, Between(x, body, tall / 2), GlassLook.Menu, new(body.X - Shade, body.Y - Shade, w + 2 * Shade, tall + 2 * Shade));
        g.DrawText(text, new(middle - text.Width / 2, top + tall / 2 - text.Height / 2 - 0.5));
    }
}
