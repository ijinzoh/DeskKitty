using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>Small drawing vocabulary shared by every widget.</summary>
internal static class Paint
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI, Malgun Gothic");
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Malgun Gothic");
    public const int White = 0xffffff;

    private static readonly Dictionary<(int, byte), SolidColorBrush> Brushes = [];
    private static readonly Dictionary<(int, int, bool), LinearGradientBrush> Gradients = [];
    private static readonly Dictionary<(int, double), Pen> Pens = [];

    public static SolidColorBrush Brush(int hex, double alpha = 1)
    {
        var a = (byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255);
        if (Brushes.TryGetValue((hex, a), out var brush)) return brush;
        brush = new(Color(hex, a));
        brush.Freeze();
        return Brushes[(hex, a)] = brush;
    }

    private static Color Color(int hex, byte a) =>
        System.Windows.Media.Color.FromArgb(a, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    public static Pen Line(int hex, double alpha, double width, bool round = false)
    {
        var pen = new Pen(Brush(hex, alpha), width);
        if (round) (pen.StartLineCap, pen.EndLineCap, pen.LineJoin) = (PenLineCap.Round, PenLineCap.Round, PenLineJoin.Round);
        pen.Freeze();
        return pen;
    }

    public static void Pill(this DrawingContext g, Rect r, double radius, Brush? fill, Pen? line = null)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        g.DrawRoundedRectangle(fill, line, r, radius, radius);
    }

    /// <summary>
    /// Desktop widgets cannot blur the wallpaper without losing their corners, so the dark tint is
    /// a little stronger than on macOS to keep white text readable on bright pictures.
    /// </summary>
    public static void Card(this DrawingContext g, Rect r, double radius = Ground.Round, double opacity = 0.62)
    {
        var key = ((int)Math.Round(opacity * 100), 0, true);
        if (!Gradients.TryGetValue(key, out var fill))
        {
            var a = opacity * 255;
            fill = new(
                Color(0x3d4256, (byte)Math.Round(a)), Color(0x171a2a, (byte)Math.Round(Math.Min(255, a * 1.08))),
                new Point(0.25, 0), new Point(0.6, 1));
            fill.Freeze();
            Gradients[key] = fill;
        }
        g.Pill(new(r.X + 0.5, r.Y + 0.5, Math.Max(1, r.Width - 1), Math.Max(1, r.Height - 1)), radius, fill, Edge);
    }

    private static readonly Pen Edge = Line(White, 0.27, 1);

    public static FormattedText Text(
        string value, double size, FontWeight weight, Brush tint, FontFamily? font = null) => new(
            value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(font ?? Font, FontStyles.Normal, weight, FontStretches.Normal), size, tint, null,
            TextFormattingMode.Ideal, 1.25);

    public static double Wide(string value, double size, FontWeight weight) =>
        value == "" ? 0 : Text(value, size, weight, Brush(White)).Width;

    /// <summary>Draw text centered vertically on <paramref name="y"/>. Returns its width.</summary>
    public static double Label(
        this DrawingContext g, string value, double x, double y, double size, FontWeight weight,
        int hex = White, double alpha = 1, TextAlignment align = TextAlignment.Left, double max = 0, FontFamily? font = null)
    {
        var text = Text(value, size, weight, Brush(hex, alpha), font);
        if (max > 0)
        {
            text.MaxTextWidth = max;
            text.MaxLineCount = 1;
            text.Trimming = TextTrimming.CharacterEllipsis;
        }
        var width = text.Width;
        var left = align switch { TextAlignment.Center => x - width / 2, TextAlignment.Right => x - width, _ => x };
        g.DrawText(text, new(left, y - text.Height / 2));
        return width;
    }

    public static Rect Rect(Box b) => new(b.X, b.Y, b.W, b.H);
}

/// <summary>Icons on a 24 unit grid. They look the same on Windows 10 and 11.</summary>
internal static class Icon
{
    public static readonly Geometry Play = Shape("M7.5,4.6 C7.5,3.5 8.7,2.8 9.6,3.4 L20.2,10.7 C21.1,11.3 21.1,12.7 20.2,13.3 L9.6,20.6 C8.7,21.2 7.5,20.5 7.5,19.4 Z");
    public static readonly Geometry Pause = Shape("M7,3.5 H9 A1.5,1.5 0 0 1 10.5,5 V19 A1.5,1.5 0 0 1 9,20.5 H7 A1.5,1.5 0 0 1 5.5,19 V5 A1.5,1.5 0 0 1 7,3.5 Z M15,3.5 H17 A1.5,1.5 0 0 1 18.5,5 V19 A1.5,1.5 0 0 1 17,20.5 H15 A1.5,1.5 0 0 1 13.5,19 V5 A1.5,1.5 0 0 1 15,3.5 Z");
    public static readonly Geometry Next = Shape("M4,5.6 C4,4.5 5.2,3.9 6.1,4.5 L15,10.8 V5 A1.5,1.5 0 0 1 16.5,3.5 H18 A1.5,1.5 0 0 1 19.5,5 V19 A1.5,1.5 0 0 1 18,20.5 H16.5 A1.5,1.5 0 0 1 15,19 V13.2 L6.1,19.5 C5.2,20.1 4,19.5 4,18.4 Z");
    public static readonly Geometry Stop = Shape("M12,2 A10,10 0 1 1 11.99,2 Z M9,7.6 A1.4,1.4 0 0 0 7.6,9 V15 A1.4,1.4 0 0 0 9,16.4 H15 A1.4,1.4 0 0 0 16.4,15 V9 A1.4,1.4 0 0 0 15,7.6 Z");
    // Stroked shapes
    public static readonly Geometry Restart = Shape("M4.5,12 A7.5,7.5 0 1 0 7.2,6.2 M7.6,2.6 L6.8,6.8 L11,7.6");
    public static readonly Geometry Refresh = Shape("M19.5,12 A7.5,7.5 0 1 1 16.8,6.2 M16.4,2.6 L17.2,6.8 L13,7.6");
    public static readonly Geometry Check = Shape("M12,3 A9,9 0 1 1 11.99,3 M8,12.3 L11,15.2 L16.2,9.4");
    public static readonly Geometry List = Shape("M9.5,6 H20 M9.5,12 H20 M9.5,18 H20 M4.4,6 H4.5 M4.4,12 H4.5 M4.4,18 H4.5");
    public static readonly Geometry Prompt = Shape("M5,4 H19 A2,2 0 0 1 21,6 V18 A2,2 0 0 1 19,20 H5 A2,2 0 0 1 3,18 V6 A2,2 0 0 1 5,4 Z M7,9 L10,11.8 L7,14.6 M12.4,15 H16.5");
    public static readonly Geometry Eraser = Shape("M9.2,19.5 L4,14.3 A1.6,1.6 0 0 1 4,12 L12.6,3.6 A1.6,1.6 0 0 1 14.8,3.6 L20.2,9 A1.6,1.6 0 0 1 20.2,11.2 L12,19.5 Z M8.4,8 L15.8,15.4 M12,19.5 H20");
    public static readonly Geometry Expand = Shape("M4,10 V4 H10 M4,4 L10.5,10.5 M20,14 V20 H14 M20,20 L13.5,13.5");
    public static readonly Geometry Collapse = Shape("M4.5,10.5 H10.5 V4.5 M10.5,10.5 L4,4 M19.5,13.5 H13.5 V19.5 M13.5,13.5 L20,20");
    public static readonly Geometry Enter = Shape("M19.5,5 V11 A3,3 0 0 1 16.5,14 H5 M9,9.6 L4.6,14 L9,18.4");
    public static readonly Geometry Trash = Shape("M4,6.5 H20 M9,6.5 V4.5 A1,1 0 0 1 10,3.5 H14 A1,1 0 0 1 15,4.5 V6.5 M6,6.5 L6.9,19 A1.6,1.6 0 0 0 8.5,20.5 H15.5 A1.6,1.6 0 0 0 17.1,19 L18,6.5 M10,10.5 V16.5 M14,10.5 V16.5");
    public static readonly Geometry Plus = Shape("M12,4.5 V19.5 M4.5,12 H19.5");
    public static readonly Geometry Cross = Shape("M6,6 L18,18 M18,6 L6,18");
    public static readonly Geometry Left = Shape("M14.5,5.5 L8,12 L14.5,18.5");
    public static readonly Geometry Up = Shape("M6.8,14.6 L12,9.4 L17.2,14.6");
    public static readonly Geometry Right = Shape("M9.5,5.5 L16,12 L9.5,18.5");
    public static readonly Geometry More = Shape("M5,10.8 A1.2,1.2 0 1 1 4.99,10.8 Z M12,10.8 A1.2,1.2 0 1 1 11.99,10.8 Z M19,10.8 A1.2,1.2 0 1 1 18.99,10.8 Z");
    public static readonly Geometry Cat = Shape("M4.2,3.4 C4.2,2.3 5.4,1.8 6.2,2.4 L9.3,4.9 C11,4.5 13,4.5 14.7,4.9 L17.8,2.4 C18.6,1.8 19.8,2.3 19.8,3.4 V9 C21,10.5 21.5,12 21.5,13.6 C21.5,18.4 17.3,21.8 12,21.8 C6.7,21.8 2.5,18.4 2.5,13.6 C2.5,12 3,10.5 4.2,9 Z");
    private static readonly Geometry Tick = Shape("M7.6,13.3 L10.8,16.4 L16.6,10");
    public static readonly Geometry Branch = Shape("M6,6.4 V17.6 M6,15 C6,10.5 17.5,13.5 17.5,8.6");

    // Menus
    public static readonly Geometry Wireless = Shape("M3,9.5 A13,13 0 0 1 21,9.5 M6.5,13 A8,8 0 0 1 17.5,13 M10,16.5 A3,3 0 0 1 14,16.5");
    public static readonly Geometry Widgets = Shape("M5,4.5 H9.5 A1.5,1.5 0 0 1 11,6 V18 A1.5,1.5 0 0 1 9.5,19.5 H5 A1.5,1.5 0 0 1 3.5,18 V6 A1.5,1.5 0 0 1 5,4.5 Z M15.5,4.5 H19 A1.5,1.5 0 0 1 20.5,6 V8.5 A1.5,1.5 0 0 1 19,10 H15.5 A1.5,1.5 0 0 1 14,8.5 V6 A1.5,1.5 0 0 1 15.5,4.5 Z M15.5,13 H19 A1.5,1.5 0 0 1 20.5,14.5 V18 A1.5,1.5 0 0 1 19,19.5 H15.5 A1.5,1.5 0 0 1 14,18 V14.5 A1.5,1.5 0 0 1 15.5,13 Z");
    public static readonly Geometry Sliders = Shape("M3,6 H13 M17.4,6 H21 M15.2,3.8 A2.2,2.2 0 1 1 15.19,3.8 Z M3,12 H6.6 M11,12 H21 M8.8,9.8 A2.2,2.2 0 1 1 8.79,9.8 Z M3,18 H13 M17.4,18 H21 M15.2,15.8 A2.2,2.2 0 1 1 15.19,15.8 Z");
    public static readonly Geometry Dots = Shape("M12,3 A9,9 0 1 1 11.99,3 Z M7.9,12 H8 M12,12 H12.1 M16.1,12 H16.2");
    public static readonly Geometry Bell = Shape("M6,16.5 C7,15 7,13 7,10.5 A5,5 0 0 1 17,10.5 C17,13 17,15 18,16.5 Z M10,19.5 A2.3,2.3 0 0 0 14,19.5 M12,3.4 V5.4");
    public static readonly Geometry Gear = Shape("M10.3,5.1 L10.7,2.5 L13.3,2.5 L13.7,5.1 L15.7,5.9 L17.8,4.4 L19.6,6.2 L18.1,8.3 L18.9,10.3 L21.5,10.7 L21.5,13.3 L18.9,13.7 L18.1,15.7 L19.6,17.8 L17.8,19.6 L15.7,18.1 L13.7,18.9 L13.3,21.5 L10.7,21.5 L10.3,18.9 L8.3,18.1 L6.2,19.6 L4.4,17.8 L5.9,15.7 L5.1,13.7 L2.5,13.3 L2.5,10.7 L5.1,10.3 L5.9,8.3 L4.4,6.2 L6.2,4.4 L8.3,5.9 Z M12,8.9 A3.1,3.1 0 1 1 11.99,8.9 Z");
    public static readonly Geometry Pulse = Shape("M2.8,12.5 H7 L10,5 L14,19 L16.8,12.5 H21.2");
    public static readonly Geometry Power = Shape("M12,3 V11.5 M7.2,6 A8,8 0 1 0 16.8,6");
    public static readonly Geometry Lock = Shape("M7,10.5 H17 A1.8,1.8 0 0 1 18.8,12.3 V18.2 A1.8,1.8 0 0 1 17,20 H7 A1.8,1.8 0 0 1 5.2,18.2 V12.3 A1.8,1.8 0 0 1 7,10.5 Z M8,10.5 V7.8 A4,4 0 0 1 16,7.8 V10.5");
    public static readonly Geometry Moon = Shape("M19.8,14.2 A8.2,8.2 0 1 1 9.8,4.2 A6.6,6.6 0 0 0 19.8,14.2 Z");
    public static readonly Geometry Leave = Shape("M10,4 H6.5 A2,2 0 0 0 4.5,6 V18 A2,2 0 0 0 6.5,20 H10 M10,12 H20.5 M16.5,8 L20.5,12 L16.5,16");
    public static readonly Geometry Folder = Shape("M3.5,7 A2,2 0 0 1 5.5,5 H9.2 L11.4,7.4 H18.5 A2,2 0 0 1 20.5,9.4 V17 A2,2 0 0 1 18.5,19 H5.5 A2,2 0 0 1 3.5,17 Z");
    public static readonly Geometry Pencil = Shape("M4.5,19.5 L5.4,15.4 L16.2,4.6 A1.7,1.7 0 0 1 18.6,4.6 L19.4,5.4 A1.7,1.7 0 0 1 19.4,7.8 L8.6,18.6 Z M14.4,6.4 L17.6,9.6");
    public static readonly Geometry Get = Shape("M12,4 V15 M7.5,10.8 L12,15.2 L16.5,10.8 M4.5,19.5 H19.5");
    public static readonly Geometry Layers = Shape("M12,3.8 L20.5,8.5 L12,13.2 L3.5,8.5 Z M4,13 L12,17.4 L20,13");

    public static readonly Geometry CloudShape = Shape("M6.6,19.5 A4.9,4.9 0 0 1 6,9.8 A6.3,6.3 0 0 1 18,9.1 A5.3,5.3 0 0 1 17.6,19.5 Z");

    private static Geometry Shape(string path)
    {
        var g = Geometry.Parse(path);
        g.Freeze();
        return g;
    }

    public static void Draw(this DrawingContext g, Geometry icon, double x, double y, double size, bool filled, int hex = Paint.White, double alpha = 1, double stroke = 1.8)
    {
        g.PushTransform(new MatrixTransform(size / 24, 0, 0, size / 24, x - size / 2, y - size / 2));
        g.DrawGeometry(filled ? Paint.Brush(hex, alpha) : null, filled ? null : Paint.Line(hex, alpha, stroke, true), icon);
        g.Pop();
    }

    // Network, sound, battery and controls are filled, as in the menu bar of a Mac: thin lines blur at this size.
    private static readonly Geometry Waves = Shape("M1.37,8.59 A15.3,15.3 0 0 1 22.63,8.59 L20.54,10.75 A12.3,12.3 0 0 0 3.46,10.75 Z M5.33,12.69 A9.6,9.6 0 0 1 18.67,12.69 L16.58,14.85 A6.6,6.6 0 0 0 7.42,14.85 Z M12,19.6 L9.15,16.65 A4.1,4.1 0 0 1 14.85,16.65 Z");
    private static readonly Geometry Rune = Shape("M7,7.6 L17,16.4 L12,20.8 V3.2 L17,7.6 L7,16.4");
    public static readonly Geometry Timer = Shape("M12,5.4 A7.8,7.8 0 1 1 11.99,5.4 Z M12,9.2 V13.2 L14.6,15 M9.8,2.6 H14.2");
    public static readonly Geometry Calculator = Shape("M7.2,3 H16.8 A2,2 0 0 1 18.8,5 V19 A2,2 0 0 1 16.8,21 H7.2 A2,2 0 0 1 5.2,19 V5 A2,2 0 0 1 7.2,3 Z M8.8,7.2 H15.2 M8.8,12 H8.9 M12,12 H12.1 M15.1,12 H15.2 M8.8,16.6 H8.9 M12,16.6 H12.1 M15.1,16.6 H15.2");
    public static readonly Geometry Note = Shape("M9.2,17.2 V6.4 L18.4,4.4 V15.2 M9.2,17.2 A2.4,2.4 0 1 1 9.19,17.1 M18.4,15.2 A2.4,2.4 0 1 1 18.39,15.1");
    private static readonly Geometry Mouth = Shape("M12,2.8 A3.2,3.2 0 0 1 15.2,6 V11.4 A3.2,3.2 0 0 1 8.8,11.4 V6 A3.2,3.2 0 0 1 12,2.8 Z");
    private static readonly Geometry Stand = Shape("M5.6,10.8 V11.4 A6.4,6.4 0 0 0 18.4,11.4 V10.8 M12,17.8 V20.8 M8.8,20.8 H15.2");
    private static readonly Geometry BesideSlash = Beside();
    private static readonly Geometry Corners = Shape("M4,8.4 V6.4 A2.4,2.4 0 0 1 6.4,4 H8.4 M15.6,4 H17.6 A2.4,2.4 0 0 1 20,6.4 V8.4 M20,15.6 V17.6 A2.4,2.4 0 0 1 17.6,20 H15.6 M8.4,20 H6.4 A2.4,2.4 0 0 1 4,17.6 V15.6");
    private static readonly Geometry Body = Shape("M10.2,7.9 H13.8 L14.6,9.1 H15.8 A1.4,1.4 0 0 1 17.2,10.5 V14.7 A1.4,1.4 0 0 1 15.8,16.1 H8.2 A1.4,1.4 0 0 1 6.8,14.7 V10.5 A1.4,1.4 0 0 1 8.2,9.1 H9.4 Z M12,10.4 A2.1,2.1 0 1 0 12.01,10.4 Z");
    private static readonly Geometry Ring = Shape("M12,3.6 A8.4,8.4 0 1 1 11.99,3.6 Z"), Half = Shape("M12,3.6 A8.4,8.4 0 0 1 12,20.4 V16 A4,4 0 0 0 12,8 Z M12,8 A4,4 0 0 0 12,16 Z");
    private static readonly Geometry Triangle = Shape("M5.4,4.6 L19.4,12 L5.4,19.4 Z");
    private static readonly Geometry Forward = Shape("M2.6,7.2 L11,12 L2.6,16.8 Z M12.8,7.2 L21.2,12 L12.8,16.8 Z"), Backward = Shape("M21.4,7.2 L13,12 L21.4,16.8 Z M11.2,7.2 L2.8,12 L11.2,16.8 Z");
    private static readonly Geometry Slash = Shape("M4.5,4.5 L19.5,19.5");
    private static readonly Geometry Screen = Shape("M5.4,4.6 H18.6 A2.2,2.2 0 0 1 20.8,6.8 V13.4 A2.2,2.2 0 0 1 18.6,15.6 H5.4 A2.2,2.2 0 0 1 3.2,13.4 V6.8 A2.2,2.2 0 0 1 5.4,4.6 Z M12,15.6 V19.2 M8.2,19.4 H15.8");
    private static readonly Geometry Speaker = Shape("M3.4,9 H6.9 L11.6,5 V19 L6.9,15 H3.4 Z");
    private static readonly Geometry Loud = Shape("M15,9.2 A4.4,4.4 0 0 1 15,14.8 M17.9,6.4 A8.6,8.6 0 0 1 17.9,17.6");
    private static readonly Geometry Silent = Shape("M16,9.6 L20.8,14.4 M20.8,9.6 L16,14.4");
    private static readonly Geometry SwitchOn = Shape("M7,3.6 H17 A3.9,3.9 0 0 1 17,11.4 H7 A3.9,3.9 0 0 1 7,3.6 Z M17,5.4 A2.1,2.1 0 1 0 17.01,5.4 Z");
    private static readonly Geometry SwitchOff = Shape("M7,13.6 H17 A2.9,2.9 0 0 1 17,19.4 H7 A2.9,2.9 0 0 1 7,13.6 Z");
    private static readonly Geometry Knob = Shape("M7,14 A2.5,2.5 0 1 0 7.01,14 Z");
    private static readonly Geometry Pole = Shape("M25,4.5 A2.2,2.2 0 0 1 25,8 Z");
    private static readonly Geometry Bolt = Shape("M13.3,0.9 L8.2,6.9 H11.5 L10.7,11.6 L15.8,5.5 H12.5 Z");
    private static readonly Geometry AroundBolt = Around();

    /// <summary>Everything but the slash and a small gap around it.</summary>
    private static Geometry Beside()
    {
        var all = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new(-4, -4, 32, 32)), Geometry.Parse("M4.5,4.5 L19.5,19.5").GetWidenedPathGeometry(Paint.Line(0, 1, 5, true)));
        all.Freeze();
        return all;
    }

    private static Geometry Around()
    {
        var all = new CombinedGeometry(GeometryCombineMode.Union, Bolt, Bolt.GetWidenedPathGeometry(Paint.Line(0, 1, 2.6, true)));
        all.Freeze();
        return all;
    }

    private static void Solid(DrawingContext g, Geometry icon, double x, double y, double size, int hex, double alpha = 1, double round = 0.7)
    {
        g.PushTransform(new MatrixTransform(size / 24, 0, 0, size / 24, x - size / 2, y - size / 2));
        // One layer, so that the rounded edge does not show through a half transparent shape.
        if (alpha < 1) g.PushOpacity(alpha);
        g.DrawGeometry(Paint.Brush(hex), Paint.Line(hex, 1, round, true), icon);
        if (alpha < 1) g.Pop();
        g.Pop();
    }

    public static void Network(this DrawingContext g, Link link, double x, double y, double size, int hex)
    {
        if (link == Link.Wired) { g.Draw(Screen, x, y, size, false, hex, stroke: 2); return; }
        Solid(g, Waves, x, y, size, hex, link == Link.None ? 0.4 : 1);
        if (link == Link.None) g.Draw(Slash, x, y, size, false, hex, stroke: 2.3);
    }

    public static void Bluetooth(this DrawingContext g, double x, double y, double size, int hex) => g.Draw(Rune, x, y, size, false, hex, stroke: 2.1);

    /// <summary>Half light and half dark, the sign of a Mac for its appearance.</summary>
    public static void Halves(this DrawingContext g, double x, double y, double size, int hex)
    {
        g.Draw(Ring, x, y, size, false, hex, stroke: 1.8);
        g.Draw(Half, x, y, size, true, hex);
    }

    public static void Camera(this DrawingContext g, double x, double y, double size, int hex)
    {
        g.Draw(Corners, x, y, size, false, hex, 0.62, 1.8);
        g.Draw(Body, x, y, size, true, hex);
    }

    public static void Microphone(this DrawingContext g, bool off, double x, double y, double size, int hex)
    {
        g.PushTransform(new MatrixTransform(size / 24, 0, 0, size / 24, x - size / 2, y - size / 2));
        if (off) g.PushClip(BesideSlash);
        g.DrawGeometry(Paint.Brush(hex), null, Mouth);
        g.DrawGeometry(null, Paint.Line(hex, 1, 1.8, true), Stand);
        if (off) g.Pop();
        g.Pop();
        if (off) g.Draw(Slash, x, y, size, false, hex, stroke: 2);
    }

    public static void Start(this DrawingContext g, bool playing, double x, double y, double size, int hex, double alpha)
    {
        if (playing) g.Draw(Pause, x, y, size, true, hex, alpha);
        else Solid(g, Triangle, x, y, size, hex, alpha, 2);
    }

    public static void Skip(this DrawingContext g, bool back, double x, double y, double size, int hex, double alpha) =>
        Solid(g, back ? Backward : Forward, x, y, size, hex, alpha, 1.6);

    /// <summary>As on the sliders of a Mac: dots around the small one and rays around the large one.</summary>
    public static void Sun(this DrawingContext g, double x, double y, double size, bool bright, int hex)
    {
        var k = size / 24;
        g.DrawEllipse(Paint.Brush(hex), null, new(x, y), 5.6 * k, 5.6 * k);
        for (var i = 0; i < 8; i++)
        {
            var (s, c) = Math.SinCos(i * Math.PI / 4);
            var from = 9.8 * k;
            var to = bright ? 11.6 * k : from + 0.01;
            g.DrawLine(Paint.Line(hex, 1, 2.2 * k, true), new(x + c * from, y + s * from), new(x + c * to, y + s * to));
        }
    }

    public static void Volume(this DrawingContext g, bool muted, double x, double y, double size, int hex, bool waves = true)
    {
        Solid(g, Speaker, x, y, size, hex, round: 1.6);
        if (muted || waves) g.Draw(muted ? Silent : Loud, x, y, size, false, hex, stroke: 2.1);
    }

    public static void Switches(this DrawingContext g, double x, double y, double size, int hex)
    {
        g.Draw(SwitchOn, x, y, size, true, hex);
        g.Draw(SwitchOff, x, y, size, false, hex, stroke: 1.9);
        g.Draw(Knob, x, y, size, true, hex);
    }

    /// <summary>26 units wide, with a bolt while the power is connected. No color, like the other icons.</summary>
    public static void Battery(this DrawingContext g, double x, double y, double wide, double level, bool power, int hex)
    {
        var k = wide / 26;
        g.PushTransform(new MatrixTransform(k, 0, 0, k, x - wide / 2, y - 6.25 * k));
        g.DrawRoundedRectangle(null, Paint.Line(hex, 0.55, 1.2), new(0.6, 0.6, 22.8, 11.3), 3.6, 3.6);
        g.DrawGeometry(Paint.Brush(hex, 0.6), null, Pole);
        var fill = new RectangleGeometry(new(2.3, 2.3, Math.Max(2, 19.4 * Math.Min(1, level)), 7.9), 2.1, 2.1);
        g.DrawGeometry(Paint.Brush(hex), null, power ? new CombinedGeometry(GeometryCombineMode.Exclude, fill, AroundBolt) : fill);
        if (power) g.DrawGeometry(Paint.Brush(hex), null, Bolt);
        g.Pop();
    }

    /// <summary>The check box of a categorized to-do: a cat face that fills with the category color.</summary>
    public static void Mark(this DrawingContext g, bool done, int hex, double x, double y, double size)
    {
        g.Draw(Cat, x, y, size, true, done ? hex : 0x131424, done ? 1 : 0.28);
        // An open box needs a clear outline to stand out on any wallpaper.
        if (done) g.Draw(Tick, x, y, size, false, 0x1d2133, 1, 2.6);
        else g.Draw(Cat, x, y, size, false, Paint.White, 0.95, 2.2);
    }

    /// <summary>How far down the middle of the face is in a frame that just holds the head with its ears.</summary>
    public const double FaceLevel = 0.58;

    /// <summary>A plain cat head in place of a circle, centered on the face and measured with the ears.</summary>
    public static void Head(this DrawingContext g, double x, double y, double height, double alpha) =>
        g.Draw(Cat, x, y - height * 0.07, height * 1.2, true, Paint.White, alpha);

    private static readonly Geometry FolderBack = Shape("M6,25 A7,7 0 0 1 13,18 H33 C36,18 38,19 40,21 L44,25 H87 A7,7 0 0 1 94,32 V78 A7,7 0 0 1 87,85 H13 A7,7 0 0 1 6,78 Z");
    private static readonly Brush FolderDark = Down(0x46a9dd, 0x3793c8), FolderLight = Down(0x84d3fa, 0x4aafe6);

    private static Brush Down(int top, int bottom)
    {
        static Color Of(int hex) => Color.FromRgb((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
        var brush = new LinearGradientBrush(Of(top), Of(bottom), 90);
        brush.Freeze();
        return brush;
    }

    /// <summary>The blue folder of the Mac widget, in a square.</summary>
    public static void BlueFolder(this DrawingContext g, Rect r)
    {
        g.PushTransform(new MatrixTransform(r.Width / 100, 0, 0, r.Height / 100, r.X, r.Y));
        g.DrawGeometry(FolderDark, null, FolderBack);
        g.Pill(new(6, 32, 88, 53), 7, FolderLight);
        g.Pill(new(9, 32.4, 82, 1.4), 0.7, Paint.Brush(Paint.White, 0.35));
        g.Pop();
    }

    /// <summary>Weather symbol centered on a point.</summary>
    public static void Weather(this DrawingContext g, Sky sky, bool day, double x, double y, double size)
    {
        const int warm = 0xffe3a3, pale = 0xdfe6ff, blue = 0x9be1ff;
        var cloud = Paint.White;
        g.PushTransform(new MatrixTransform(size / 24, 0, 0, size / 24, x - size / 2, y - size / 2));
        void Sun(double cx, double cy, double r)
        {
            g.DrawEllipse(Paint.Brush(warm), null, new(cx, cy), r, r);
            for (var i = 0; i < 8; i++)
            {
                var (s, c) = Math.SinCos(i * Math.PI / 4);
                g.DrawLine(Paint.Line(warm, 1, 1.9, true), new(cx + c * r * 1.55, cy + s * r * 1.55), new(cx + c * r * 2, cy + s * r * 2));
            }
        }
        void Moon(double cx, double cy, double r)
        {
            var moon = Geometry.Combine(
                new EllipseGeometry(new Point(cx, cy), r, r),
                new EllipseGeometry(new Point(cx + r * 0.62, cy - r * 0.45), r * 0.88, r * 0.88), GeometryCombineMode.Exclude, null);
            g.DrawGeometry(Paint.Brush(pale), null, moon);
        }
        void Cloud(double dx, double dy, double k)
        {
            g.PushTransform(new MatrixTransform(k, 0, 0, k, dx, dy));
            g.DrawGeometry(Paint.Brush(cloud), null, CloudShape);
            g.Pop();
        }
        void Drops(int hex, double length, params double[] xs)
        {
            foreach (var d in xs) g.DrawLine(Paint.Line(hex, 1, 2, true), new(d, 18.4), new(d - length * 0.45, 18.4 + length));
        }
        switch (sky)
        {
            case Sky.Clear when day: Sun(12, 12, 5.2); break;
            case Sky.Clear: Moon(11.4, 12.6, 8.4); break;
            case Sky.Partly:
                if (day) Sun(15.8, 7.6, 3.6); else Moon(16.6, 7.8, 5.6);
                cloud = day ? warm : pale; // One color for the whole symbol, as on the Mac.
                Cloud(-1.2, 3.4, 0.9);
                break;
            case Sky.Fog:
                Cloud(1.8, -3.4, 0.85);
                g.DrawLine(Paint.Line(pale, 0.9, 2, true), new(4, 17), new(20, 17));
                g.DrawLine(Paint.Line(pale, 0.9, 2, true), new(7, 21), new(17, 21));
                break;
            case Sky.Drizzle: Cloud(1.8, -3.4, 0.85); Drops(blue, 2, 9, 15.4); break;
            case Sky.Rain: Cloud(1.8, -3.4, 0.85); Drops(blue, 4.4, 8, 12.8, 17.6); break;
            case Sky.Snow:
                Cloud(1.8, -3.4, 0.85);
                foreach (var (sx, sy) in new[] { (7.5, 18.4), (12.0, 21.4), (16.5, 18.4) })
                    g.DrawEllipse(Paint.Brush(pale), null, new(sx, sy), 1.5, 1.5);
                break;
            case Sky.Thunder:
                Cloud(1.8, -3.4, 0.85);
                g.DrawGeometry(Paint.Brush(warm), null, Shape("M12.8,14 L8.6,19.4 H11.6 L10.4,23.4 L15.4,17.8 H12.2 L14.4,14 Z"));
                break;
            default: Cloud(0, -1, 1); break;
        }
        g.Pop();
    }
}
