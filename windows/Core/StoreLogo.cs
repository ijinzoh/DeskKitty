using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace DeskKitty.Core;

/// <summary>
/// A Store app has its logo in many sizes, and the names of the files tell what each one is for:
/// Logo.targetsize-256_altform-unplated.png is for the taskbar, without a colored square behind it.
/// </summary>
public static partial class StoreLogo
{
    [GeneratedRegex(@"targetsize-(\d+)", RegexOptions.IgnoreCase)] private static partial Regex Target();
    [GeneratedRegex(@"scale-(\d+)", RegexOptions.IgnoreCase)] private static partial Regex Scale();

    /// <param name="logo">The name in the description of the app, such as Assets\Logo.png.</param>
    /// <param name="files">Files in the folder of the logo, relative to it.</param>
    public static string? Best(string logo, IEnumerable<string> files)
    {
        var name = logo[(logo.LastIndexOfAny(['\\', '/']) + 1)..];
        var dot = name.LastIndexOf('.');
        var (stem, end) = dot > 0 ? (name[..dot], name[dot..]) : (name, ".png");
        return files.Where(f => Fits(f, stem, end)).OrderByDescending(Worth).ThenBy(f => f.Length).ThenBy(f => f, StringComparer.Ordinal).FirstOrDefault();
    }

    private static bool Fits(string file, string stem, string end)
    {
        const StringComparison any = StringComparison.OrdinalIgnoreCase;
        var name = file[(file.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.EndsWith(end, any) && !file.Contains("contrast-", any)
            && (name.Equals(stem + end, any) || name.StartsWith(stem + ".", any));
    }

    private static int Worth(string file)
    {
        static int Number(Match m) => m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        var size = Number(Target().Match(file)) is > 0 and var pixels ? pixels : 44 * (Number(Scale().Match(file)) is > 0 and var scale ? scale : 100) / 100;
        // The one for the taskbar shows the app best, unless it is so small that it would be blurred.
        var kind = size < 48 ? 0 : file.Contains("altform-unplated", StringComparison.OrdinalIgnoreCase) ? 2000 : file.Contains("altform-lightunplated", StringComparison.OrdinalIgnoreCase) ? 1000 : 0;
        return kind + size;
    }
}
