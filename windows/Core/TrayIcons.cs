using System;
using System.Collections.Generic;

namespace DeskKitty.Core;

/// <summary>
/// The hidden icons of the taskbar without the box on which Windows draws them, so that they can lie on glass.
/// Everything is in pixels.
/// </summary>
/// <param name="Bits">The icons, as large as the box: blue, green, red and opacity, with the opacity in the colors.</param>
/// <param name="X">Where the box starts in the picture of the window.</param>
/// <param name="Cell">The width and height of the place of each icon.</param>
public sealed record TrayIcons(byte[] Bits, int X, int Y, int W, int H, int Columns, int Rows, double Cell)
{
    private const int Plate = 30, Same = 3;

    /// <summary>The place of an icon inside the box.</summary>
    public (double X, double Y) Place(int column, int row) => ((W - Columns * Cell) / 2 + column * Cell, (H - Rows * Cell) / 2 + row * Cell);

    /// <summary>Whether there is an icon. The last row can have empty places.</summary>
    public bool Has(int column, int row)
    {
        var (left, top) = Place(column, row);
        foreach (var i in Within(W, Limit(left, W), Limit(left + Cell, W), Limit(top, H), Limit(top + Cell, H))) if (Bits[i * 4 + 3] > 0) return true;
        return false;
    }

    /// <returns>Null when it does not look like such a window, or when it has no icons yet.</returns>
    /// <param name="all">The whole window. Around the box it is black.</param>
    public static TrayIcons? Read(byte[] all, int wide, int high, double scale)
    {
        if (Box(all, wide, high) is not var (paper, x, y, w, h) || Math.Min(w, h) < 24 * scale) return null;
        var cell = 40 * scale;
        int columns = Math.Max(1, (int)Math.Round((w - 4) / cell)), rows = Math.Max(1, (int)Math.Round((h - 4) / cell));

        var part = new byte[w * h * 4];
        for (var row = 0; row < h; row++) Array.Copy(all, ((y + row) * wide + x) * 4, part, row * w * 4, w * 4);
        // How far every pixel is from the paper, without the frame and the round corners of the box.
        var away = new int[w * h];
        for (var i = 0; i < away.Length; i++)
            for (var c = 0; c < 3; c++) away[i] = Math.Max(away[i], Math.Abs(part[i * 4 + c] - paper[c]));
        var empty = new bool[w * h];
        Spread(empty, w, h, i => away[i] > Plate); // The frame first, then the paper, also where the pointer lights it up.
        Spread(empty, w, h, i => away[i] <= Plate);
        for (var i = 0; i < empty.Length; i++) empty[i] |= away[i] <= Same; // Holes in an icon.

        // Only the outermost pixels of an icon are mixed with the paper. White inside of a colored icon stays.
        var alpha = new double[w * h];
        for (var row = 0; row < h; row++)
            for (var column = 0; column < w; column++)
            {
                var i = row * w + column;
                if (!empty[i]) alpha[i] = Edge(empty, w, h, column, row) ? Mixed(part, i, paper) : 1;
            }

        var result = new TrayIcons(new byte[w * h * 4], x, y, w, h, columns, rows, cell);
        var any = false;
        var light = Light(paper[0], paper[1], paper[2]) > 127;
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                var (left, top) = result.Place(column, row);
                int from = Limit(left, w), to = Limit(left + cell, w), above = Limit(top, h), below = Limit(top + cell, h);
                double seen = 0, colored = 0, strong = 0;
                foreach (var i in Within(w, from, to, above, below))
                {
                    if (alpha[i] == 0) continue;
                    int b = part[i * 4], g = part[i * 4 + 1], r = part[i * 4 + 2];
                    seen += alpha[i];
                    if (Math.Max(b, Math.Max(g, r)) - Math.Min(b, Math.Min(g, r)) > 28) colored += alpha[i];
                    strong = Math.Max(strong, Drawn(part, i, paper, light));
                }
                if (seen == 0) continue;
                any = true;
                // An icon of lines without color becomes white, like the rest of the top bar.
                var plain = colored < 0.04 * seen && strong > 0.5;
                foreach (var i in Within(w, from, to, above, below))
                {
                    var a = alpha[i] == 0 ? 0 : plain ? Drawn(part, i, paper, light) / strong : alpha[i];
                    if (a <= 0) continue;
                    for (var c = 0; c < 3; c++)
                        result.Bits[i * 4 + c] = (byte)Math.Round(plain ? 255 * a : Math.Clamp(part[i * 4 + c] - (1 - a) * paper[c], 0, 255 * a));
                    result.Bits[i * 4 + 3] = (byte)Math.Round(255 * a);
                }
            }
        return any ? result : null;
    }

    private static int Limit(double at, int end) => Math.Clamp((int)Math.Round(at), 0, end);
    private static double Light(int b, int g, int r) => 0.114 * b + 0.587 * g + 0.299 * r;

    private static IEnumerable<int> Within(int w, int left, int right, int top, int bottom)
    {
        for (var y = top; y < bottom; y++) for (var x = left; x < right; x++) yield return y * w + x;
    }

    /// <summary>The color of the box, which is the most frequent one that is not black, and where it is.</summary>
    private static (byte[] Paper, int X, int Y, int W, int H)? Box(byte[] all, int wide, int high)
    {
        var counts = new Dictionary<int, int>();
        int best = 0, most = 0;
        for (var i = 0; i < wide * high; i++)
        {
            var color = all[i * 4] | all[i * 4 + 1] << 8 | all[i * 4 + 2] << 16;
            if (color == 0) continue;
            counts.TryGetValue(color, out var n);
            counts[color] = ++n;
            if (n > most) (best, most) = (color, n);
        }
        if (most < wide * high / 8) return null;
        int left = wide, top = high, right = -1, bottom = -1;
        for (var y = 0; y < high; y++)
            for (var x = 0; x < wide; x++)
            {
                var i = (y * wide + x) * 4;
                if ((all[i] | all[i + 1] << 8 | all[i + 2] << 16) != best) continue;
                (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
            }
        return ([(byte)best, (byte)(best >> 8), (byte)(best >> 16)], left, top, right - left + 1, bottom - top + 1);
    }

    /// <summary>Marks what is connected with the edge of the picture, or with something that is already marked.</summary>
    private static void Spread(bool[] marked, int w, int h, Func<int, bool> through)
    {
        var next = new Stack<int>();
        void Look(int x, int y)
        {
            if (x < 0 || y < 0 || x >= w || y >= h || marked[y * w + x] || !through(y * w + x)) return;
            marked[y * w + x] = true;
            next.Push(y * w + x);
        }
        for (var i = 0; i < marked.Length; i++) if (marked[i]) next.Push(i);
        for (var x = 0; x < w; x++) { Look(x, 0); Look(x, h - 1); }
        for (var y = 0; y < h; y++) { Look(0, y); Look(w - 1, y); }
        while (next.Count > 0)
        {
            var i = next.Pop();
            int x = i % w, y = i / w;
            Look(x - 1, y);
            Look(x + 1, y);
            Look(x, y - 1);
            Look(x, y + 1);
        }
    }

    private static bool Edge(bool[] empty, int w, int h, int x, int y)
    {
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                if (x + dx < 0 || y + dy < 0 || x + dx >= w || y + dy >= h || empty[(y + dy) * w + x + dx]) return true;
        return false;
    }

    /// <summary>The least opacity with which some color on the paper looks like this pixel.</summary>
    private static double Mixed(byte[] part, int i, byte[] paper)
    {
        double most = 0;
        for (var c = 0; c < 3; c++)
        {
            int p = part[i * 4 + c], b = paper[c];
            if (p != b) most = Math.Max(most, p < b ? (b - p) / (double)b : (p - b) / (255.0 - b));
        }
        return most;
    }

    /// <summary>How much black on light paper, or white on dark paper, is in a pixel.</summary>
    private static double Drawn(byte[] part, int i, byte[] paper, bool light)
    {
        double p = Light(part[i * 4], part[i * 4 + 1], part[i * 4 + 2]), b = Light(paper[0], paper[1], paper[2]);
        return Math.Clamp(light ? (b - p) / b : (p - b) / (255 - b), 0, 1);
    }
}
