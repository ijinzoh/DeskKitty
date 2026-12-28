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
}

/// <param name="Edge">How far from the edge the glass is curved, in units.</param>
/// <param name="Bend">How far the curve moves what is behind it, in units.</param>
/// <param name="White">How much white is mixed in.</param>
/// <param name="Color">How much stronger the colors behind it are.</param>
/// <param name="Shadow">The strength of the shadow at the edge.</param>
/// <param name="Rim">The strength of the light on the edge.</param>
public sealed record GlassLook(double Edge, double Bend, double White, double Color, double Shadow, double Rim)
{
    /// <summary>Nearly clear, for the bar.</summary>
    public static readonly GlassLook Bar = new(16, 26, 0.2, 1.3, 0.2, 0.9);
    /// <summary>Whiter, so that text is easy to read on every background.</summary>
    public static readonly GlassLook Menu = new(10, 16, 0.77, 1.7, 0.2, 1);
    /// <summary>For the search window, which has gray text and often lies on a dark application.</summary>
    public static readonly GlassLook Page = new(10, 16, 0.9, 1.7, 0.32, 1);

    /// <summary>The brightness of the glass on a background of brightness <paramref name="light"/>, from 0 to 1.</summary>
    public double Seen(double light) => light * (1 - White) + White;
}

/// <summary>
/// Glass like the one of macOS. It blurs what is behind it, bends it at the edges and has light on its rim.
/// Windows has nothing like it for windows of any shape, so every pixel is computed here.
/// </summary>
public static class Liquid
{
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
            double[] seen = new double[3], sharp = new double[3];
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
                    var bend = look.Bend * curve * curve * curve * scale;
                    double sx = (x + column + 0.5 - nx * bend - behind.X) * behind.K - 0.5, sy = (y + row + 0.5 - ny * bend - behind.Y) * behind.K - 0.5;
                    Sample(behind.Soft, behind.W, behind.H, sx, sy, seen);
                    if (curve > 0)
                    {
                        Sample(behind.Clear, behind.W, behind.H, sx, sy, sharp);
                        for (var c = 0; c < 3; c++) seen[c] += (sharp[c] - seen[c]) * curve * 0.55;
                    }
                }
                var gray = seen[0] * 0.114 + seen[1] * 0.587 + seen[2] * 0.299;
                // The curved edge is clearer than the middle, with light from the upper left that also leaves at the lower right.
                var white = look.White * (1 - 0.22 * curve * curve);
                var facing = nx * -0.5 + ny * -0.866;
                var line = Math.Clamp(1.5 + d * Math.Min(scale, 2) / 1.1, 0, 1);
                var shine = look.Rim * (line * (0.3 + 0.7 * Math.Pow(Math.Abs(facing), 2.2) * (facing > 0 ? 1 : 0.75)) + 0.16 * curve * curve * Math.Max(0, facing));
                shine = Math.Clamp(shine, 0, 1);
                var shade = 1 - 0.1 * curve * curve * Math.Max(0, -facing);
                for (var c = 0; c < 3; c++)
                {
                    var value = Math.Clamp(gray + (seen[c] - gray) * look.Color, 0, 255);
                    value = (value * (1 - white) + 255 * white) * shade;
                    value += (255 - value) * shine;
                    image[o + c] = Byte(value * cover);
                }
                image[o + 3] = Byte((cover + alpha * (1 - cover)) * 255);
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
