using System;
using System.Threading.Tasks;

namespace DeskKitty.Core;

/// <summary>What is behind the glass: a sharp and a blurred copy of a part of the screen, 4 bytes for each pixel (BGRA).</summary>
/// <param name="X">The place of the first pixel on the screen, in pixels of the screen.</param>
/// <param name="K">Pixels of the copy for each pixel of the screen.</param>
public sealed record Scenery(byte[] Clear, byte[] Soft, int W, int H, double X, double Y, double K)
{
    public static Scenery From(byte[] clear, int w, int h, double x, double y, double k, double blur) =>
        new(clear, Liquid.Blur(Liquid.Blur(Liquid.Blur(clear, w, h, blur * k), w, h, blur * k), w, h, blur * k), w, h, x, y, k);

    /// <summary>How bright the brighter part of it is, from 0 to 1. White text must be readable there too.</summary>
    public double Brightest()
    {
        var counts = new int[256];
        for (var i = 0; i < Soft.Length; i += 4) counts[(114 * Soft[i] + 587 * Soft[i + 1] + 299 * Soft[i + 2]) / 1000]++;
        int left = W * H / 7, value = 255;
        while (value > 0 && (left -= counts[value]) > 0) value--;
        return value / 255.0;
    }

    /// <summary>
    /// The brightest place of an area in pixels of the screen, from 0 to 1. A place is about <paramref name="size"/>
    /// pixels wide, so that a single bright pixel does not count.
    /// </summary>
    public double Peak(double x, double y, double w, double h, double size)
    {
        int left = Math.Clamp((int)((x - X) * K), 0, W - 1), right = Math.Clamp((int)((x + w - X) * K), left + 1, W);
        int top = Math.Clamp((int)((y - Y) * K), 0, H - 1), bottom = Math.Clamp((int)((y + h - Y) * K), top + 1, H);
        int across = Math.Max(1, (int)Math.Round((right - left) / (size * K))), down = Math.Max(1, (int)Math.Round((bottom - top) / (size * K)));
        double peak = 0;
        for (var j = 0; j < down; j++)
            for (var i = 0; i < across; i++)
            {
                int x0 = left + (right - left) * i / across, x1 = Math.Max(x0 + 1, left + (right - left) * (i + 1) / across);
                int y0 = top + (bottom - top) * j / down, y1 = Math.Max(y0 + 1, top + (bottom - top) * (j + 1) / down);
                long sum = 0;
                for (var row = y0; row < y1; row++)
                    for (var o = (row * W + x0) * 4; o < (row * W + x1) * 4; o += 4) sum += 114 * Soft[o] + 587 * Soft[o + 1] + 299 * Soft[o + 2];
                peak = Math.Max(peak, sum / (255000.0 * (x1 - x0) * (y1 - y0)));
            }
        return peak;
    }
}

/// <param name="Edge">How far from the edge the glass is curved, in units.</param>
/// <param name="Bend">How far the curve moves what is behind it, in units.</param>
/// <param name="White">How much white is mixed in.</param>
/// <param name="Color">How much stronger the colors behind it are.</param>
/// <param name="Shadow">The strength of the shadow at the edge.</param>
/// <param name="Rim">The strength of the light on the edge.</param>
/// <param name="Sharp">How sharp what is behind the edge stays.</param>
/// <param name="Split">How much more blue light is bent than red light. More than 0 also makes the edge as round as a drop.</param>
/// <param name="Tone">What <paramref name="White"/> mixes in: 255 is white, less is dark glass.</param>
/// <param name="Through">How much of the real background is seen through the flat middle, sharp and without a copy.</param>
/// <param name="Even">How much of the light on the edge does not depend on the direction the edge faces.</param>
/// <param name="Depth">The strength of the narrow shade inside the rim, which makes the glass look thick.</param>
public sealed record GlassLook(double Edge, double Bend, double White, double Color, double Shadow, double Rim,
    double Sharp = 0.55, double Split = 0, double Tone = 255, double Through = 0, double Even = 0.3, double Depth = 0)
{
    /// <summary>Nearly clear, for the bar.</summary>
    public static readonly GlassLook Bar = new(16, 26, 0.2, 1.3, 0.2, 0.9);
    /// <summary>Whiter, so that text is easy to read on every background.</summary>
    public static readonly GlassLook Menu = new(10, 16, 0.77, 1.7, 0.2, 1);
    /// <summary>For the search window, which has gray text and often lies on a dark application.</summary>
    public static readonly GlassLook Page = new(10, 16, 0.9, 1.7, 0.22, 1);

    /// <summary>For the cards below the top bar. They show clearly how the edge bends what is behind it.</summary>
    public static readonly GlassLook Drop = new(20, 34, 0.52, 1.5, 0.14, 1, 0.9, 0.03);
    /// <summary>
    /// The glass of the Control Center of a Mac, for what the top bar opens. The bend and the colors were measured on
    /// a Mac with the same wallpaper: lines behind a card run along its edge. Only on a background brighter than
    /// there is it darker, as white text needs it.
    /// </summary>
    public static GlassLook Panel(double light) =>
        new(11, 44, Math.Clamp((light - 0.6) / Math.Max(0.01, light - Dusk / 255), 0.41, 0.6), 1.5, 0.05, 0.76, 0, 0, Dusk, 0, 0.5, 0.36);
    private const double Dusk = 83;

    /// <summary>
    /// White text reaches a contrast of 4.5 : 1 on glass that is not brighter than this. It counts for those who
    /// have switched on a contrast theme of Windows.
    /// </summary>
    public const double Firm = 0.46;
    /// <summary>How much black clear glass needs for that where the brightest place behind it is <paramref name="peak"/>.</summary>
    public static double FirmCover(double peak) => Math.Max(0, 1 - Firm / Math.Max(0.01, peak));
    /// <summary>The same glass for windows with enough of its gray for that.</summary>
    public GlassLook Firmer(double peak) => peak <= Firm ? this : this with { White = Math.Max(White, (peak - Firm) / (peak - Tone / 255)) };

    /// <summary>
    /// For the widgets, like the clear glass of macOS: nothing is blurred, the edge bends a little and has a fine
    /// line of light, and through the flat middle the wallpaper itself is seen.
    /// </summary>
    public static readonly GlassLook Card = new(14, 8, 0.08, 1, 0, 0.74, 1, 0, 0, 1, 0.65, 0.75);

    /// <summary>How dark clear glass has to be for white text, and no darker, where the background has this brightness.</summary>
    /// <param name="strength">1 for the usual glass. The user can choose more or less for the clock.</param>
    public static double Cover(double light, double strength) =>
        Math.Min(0.75, Math.Clamp(1 - 0.66 / Math.Max(0.01, light), 0.08, 0.36) * strength);

    /// <summary>The brightness of the glass on a background of brightness <paramref name="light"/>, from 0 to 1.</summary>
    public double Seen(double light) => light * (1 - White) + White * Tone / 255;
}

/// <summary>
/// Glass like the one of macOS. It blurs what is behind it, bends it at the edges and has light on its rim.
/// Windows has nothing like it for windows of any shape, so every pixel is computed here.
/// </summary>
public static class Liquid
{
    /// <summary>
    /// How far the round edge of a drop moves what is behind it, from 1 at the edge to 0 where it is flat. Light
    /// changes its direction where it enters the glass (Snell), more on the steep outer part than further inside.
    /// </summary>
    private static readonly double[] Round = Lens(1.38);

    private static double[] Lens(double index)
    {
        const int steps = 256;
        var all = new double[steps + 1];
        for (var i = 0; i <= steps; i++)
        {
            var flat = 1 - Math.Max(i / (double)steps, 1e-4);
            var rest = 1 - flat * flat * flat * flat;
            var into = Math.Atan(flat * flat * flat / Math.Pow(rest, 0.75));
            all[i] = (1 + Math.Pow(rest, 0.25)) * Math.Tan(into - Math.Asin(Math.Sin(into) / index));
        }
        for (var i = steps; i >= 0; i--) all[i] /= all[0];
        return all;
    }

    /// <param name="curve">1 at the edge, 0 where the glass is flat.</param>
    public static double Bent(GlassLook look, double curve) => look.Split > 0 ? Round[(int)((1 - curve) * 256)] : curve * curve * curve;

    /// <summary>
    /// A rounded box of glass, as premultiplied BGRA. All lengths except <paramref name="w"/>, <paramref name="h"/>,
    /// <paramref name="x"/> and <paramref name="y"/> are in units of <paramref name="scale"/> pixels.
    /// </summary>
    /// <param name="x">The place of the picture on the screen, in pixels.</param>
    /// <param name="tip">Where the tail below the box is, or null without a tail.</param>
    public static byte[] Draw(Scenery? behind, int w, int h, double x, double y, double scale, Box body, double round, double? tip, double tail, GlassLook look)
    {
        var image = new byte[w * h * 4];
        round = Math.Min(round, Math.Min(body.W, body.H) / 2);
        double middleX = body.X + body.W / 2, middleY = body.Y + body.H / 2;

        // The distance from the edge, less than 0 inside.
        double Away(double px, double py)
        {
            double qx = Math.Abs(px - middleX) - body.W / 2 + round, qy = Math.Abs(py - middleY) - body.H / 2 + round;
            var box = Math.Min(Math.Max(qx, qy), 0) + Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0)) - round;
            if (tip is not { } at || py < body.Y + body.H - 24 || Math.Abs(px - at) > 40) return box;
            // A rounded triangle that melts into the box.
            const double soft = 1.8, melt = 7;
            var point = Triangle(Math.Abs(px - at), body.Y + body.H + tail - soft - py, 8.5, tail + 5) - soft;
            var near = Math.Max(melt - Math.Abs(box - point), 0) / melt;
            return Math.Min(box, point) - near * near * melt / 4;
        }

        Parallel.For(0, h, row =>
        {
            var py = (row + 0.5) / scale;
            double[] seen = new double[3], sharp = new double[3], other = new double[3];
            for (var column = 0; column < w; column++)
            {
                var px = (column + 0.5) / scale;
                var d = Away(px, py);
                var cover = Math.Clamp(0.5 - d * scale, 0, 1);
                double alpha = 0;
                if (cover < 1)
                {
                    var far = Math.Max(0, Away(px, py - 2)) / 7;
                    // It fades out before the picture ends.
                    var room = Math.Min(13 - d, Math.Min(py, h / scale - py));
                    alpha = look.Shadow * Math.Exp(-far * far) * Math.Clamp(room / 6, 0, 1);
                }
                var o = (row * w + column) * 4;
                if (cover <= 0)
                {
                    image[o + 3] = Byte(alpha * 255);
                    continue;
                }
                var curve = Math.Clamp(1 + d / look.Edge, 0, 1); // 1 at the edge, 0 where the glass is flat.
                double nx = 0, ny = 0;
                if (curve > 0)
                {
                    const double e = 0.35;
                    (nx, ny) = (Away(px + e, py) - Away(px - e, py), Away(px, py + e) - Away(px, py - e));
                    var length = Math.Sqrt(nx * nx + ny * ny);
                    if (length > 1e-6) (nx, ny) = (nx / length, ny / length);
                }
                if (behind is null) seen[0] = seen[1] = seen[2] = 236;
                else
                {
                    var bend = look.Bend * Bent(look, curve) * scale;
                    // The three colors are bent a little differently at the edge of a drop.
                    void See(double part, double[] into)
                    {
                        double sx = (x + column + 0.5 - nx * bend * part - behind.X) * behind.K - 0.5, sy = (y + row + 0.5 - ny * bend * part - behind.Y) * behind.K - 0.5;
                        Sample(behind.Soft, behind.W, behind.H, sx, sy, into);
                        if (curve <= 0) return;
                        Sample(behind.Clear, behind.W, behind.H, sx, sy, sharp);
                        for (var c = 0; c < 3; c++) into[c] += (sharp[c] - into[c]) * curve * look.Sharp;
                    }
                    See(1, seen);
                    if (look.Split > 0 && curve > 0)
                    {
                        See(1 + look.Split, other);
                        seen[0] = other[0];
                        See(1 - look.Split, other);
                        seen[2] = other[2];
                    }
                }
                var gray = seen[0] * 0.114 + seen[1] * 0.587 + seen[2] * 0.299;
                // The curved edge of milky glass is clearer than the middle, with light from the upper left that also leaves at the lower right.
                var white = look.White * (1 - 0.22 * curve * curve * (1 - look.Through));
                var facing = nx * -0.5 + ny * -0.866;
                var line = Math.Clamp(1.5 + d * Math.Min(scale, 2) / 1.1, 0, 1);
                var shine = look.Rim * (line * (look.Even + (1 - look.Even) * Math.Pow(Math.Abs(facing), 2.2) * (facing > 0 ? 1 : 0.75)) + 0.16 * curve * curve * Math.Max(0, facing));
                shine = Math.Clamp(shine, 0, 1);
                var shade = 1 - 0.1 * curve * curve * Math.Max(0, -facing);
                if (look.Depth > 0) shade *= 1 - look.Depth / (1 + Math.Exp(-0.7 * d));
                // The curved edge is not open, or what it bends would be seen twice.
                var clear = look.Through * (1 - Math.Min(1, curve * look.Sharp * 6));
                var open = clear * (1 - white) * (1 - shine);
                for (var c = 0; c < 3; c++)
                {
                    var value = Math.Clamp(gray + (seen[c] - gray) * look.Color, 0, 255);
                    value = (value * (1 - white) * (1 - clear) + look.Tone * white) * shade;
                    value += (255 - value) * shine;
                    image[o + c] = Byte(Math.Min(value, 255 * (1 - open)) * cover);
                }
                image[o + 3] = Byte((cover * (1 - open) + alpha * (1 - cover)) * 255);
            }
        });
        return image;
    }

    private static byte Byte(double value) => (byte)Math.Clamp(value + 0.5, 0, 255);

    /// <summary>The distance to a triangle with its point at 0, 0 and its base at <paramref name="tall"/>.</summary>
    private static double Triangle(double x, double y, double half, double tall)
    {
        var along = Math.Clamp((x * half + y * tall) / (half * half + tall * tall), 0, 1);
        double ax = x - half * along, ay = y - tall * along, bx = x - half * Math.Clamp(x / half, 0, 1), by = y - tall;
        var near = Math.Min(ax * ax + ay * ay, bx * bx + by * by);
        var inside = Math.Min(y * half - x * tall, tall - y);
        return -Math.Sqrt(near) * Math.Sign(inside);
    }

    private static void Sample(byte[] image, int w, int h, double x, double y, double[] color)
    {
        x = Math.Clamp(x, 0, w - 1);
        y = Math.Clamp(y, 0, h - 1);
        int left = (int)x, top = (int)y, right = Math.Min(left + 1, w - 1), bottom = Math.Min(top + 1, h - 1);
        double fx = x - left, fy = y - top;
        int a = (top * w + left) * 4, b = (top * w + right) * 4, c = (bottom * w + left) * 4, d = (bottom * w + right) * 4;
        for (var i = 0; i < 3; i++)
            color[i] = (image[a + i] * (1 - fx) + image[b + i] * fx) * (1 - fy) + (image[c + i] * (1 - fx) + image[d + i] * fx) * fy;
    }

    /// <summary>The average of a square around every pixel. Three times is close to a real blur.</summary>
    public static byte[] Blur(byte[] image, int w, int h, double radius)
    {
        var r = Math.Max(1, (int)Math.Round(radius));
        return Turn(Turn(image, w, h, r), h, w, r);
    }

    /// <summary>Blurs the rows and swaps rows and columns.</summary>
    private static byte[] Turn(byte[] image, int w, int h, int r)
    {
        var turned = new byte[image.Length];
        Parallel.For(0, h, y =>
        {
            int At(int x) => (y * w + Math.Clamp(x, 0, w - 1)) * 4;
            for (var c = 0; c < 3; c++)
            {
                var sum = 0;
                for (var x = -r; x <= r; x++) sum += image[At(x) + c];
                for (var x = 0; x < w; x++)
                {
                    turned[(x * h + y) * 4 + c] = (byte)(sum / (2 * r + 1));
                    sum += image[At(x + r + 1) + c] - image[At(x - r) + c];
                }
            }
            for (var x = 0; x < w; x++) turned[(x * h + y) * 4 + 3] = 255;
        });
        return turned;
    }
}
