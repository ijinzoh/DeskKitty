using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DeskKitty.Core;

public readonly record struct DockSlot(double Width, bool Grows);

/// <summary>Where the icons of the Dock are while the ones near the pointer grow.</summary>
public static class DockLayout
{
    public const double Icon = 48, Gap = 16, Swell = 32, Reach = 145;
    /// <summary>The most that growing icons push each end outwards.</summary>
    public const double Spread = 41;

    public static double Total(IReadOnlyList<DockSlot> slots) => slots.Sum(s => s.Width) + Gap * Math.Max(0, slots.Count - 1);

    /// <summary>
    /// The point under the pointer stays where it is, so the Dock widens to both sides of it.
    /// <paramref name="amount"/> goes from 0 at rest to 1 at full size.
    /// </summary>
    public static (double X, double W)[] Place(IReadOnlyList<DockSlot> slots, double left, double? pointer, double amount)
    {
        var placed = new (double X, double W)[slots.Count];
        double x = left, rest = left, at = pointer ?? 0;
        for (var i = 0; i < slots.Count; i++)
        {
            double plain = slots[i].Width, w = plain;
            if (pointer is { } p)
            {
                var distance = Math.Abs(p - (rest + plain / 2));
                if (slots[i].Grows && distance < Reach) w += Swell * amount * (1 + Math.Cos(Math.PI * distance / Reach)) / 2;
                if (p >= rest) at = x + Math.Min(1, (p - rest) / plain) * w + Math.Max(0, p - rest - plain);
            }
            placed[i] = (x, w);
            x += w + Gap;
            rest += plain + Gap;
        }
        if (pointer is { } q && q >= left)
            for (var i = 0; i < placed.Length; i++) placed[i].X += q - at;
        return placed;
    }
}

/// <summary>
/// An application as the Dock knows it. Store apps have a package identity, others the path of their program.
/// </summary>
public sealed record DockTarget(string? Package, string? Path, string? Starts = null)
{
    /// <summary>Some shortcuts, such as Discord's, run an updater that starts a program in a folder next to it.</summary>
    public static string? Started(string arguments)
    {
        const string flag = "--processStart";
        var i = arguments.IndexOf(flag, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        var rest = arguments[(i + flag.Length)..].TrimStart(' ', '=');
        var name = rest.StartsWith('"') ? rest[1..].Split('"')[0] : rest.Split(' ')[0];
        return name.Length > 0 ? name : null;
    }

    private static string Name(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    /// <summary>True when a window of <paramref name="app"/> belongs to this item.</summary>
    public bool Runs(DockTarget app)
    {
        const StringComparison any = StringComparison.OrdinalIgnoreCase;
        if (Package is not null || app.Package is not null) return string.Equals(Package, app.Package, any);
        if (Path is null || app.Path is null) return false;
        if (string.Equals(Path, app.Path, any)) return true;
        return Starts is not null && string.Equals(Name(app.Path), Starts, any)
            && app.Path.StartsWith(Path[..^Name(Path).Length], any);
    }
}
