using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace DeskKitty.Core;

/// <summary>A file or folder in the list of downloads.</summary>
public sealed record RecentFile(string Path, DateTime When, long Size, bool Folder)
{
    private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");

    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>When it came and how large it is.</summary>
    public string Details(DateTime now) => $"{Age(When, now)} · {(Folder ? "폴더" : Amount(Size))}";

    public static string Age(DateTime when, DateTime now)
    {
        var past = now - when;
        if (past < TimeSpan.FromMinutes(1)) return "방금"; // Also when the clock was set back.
        if (past < TimeSpan.FromHours(1)) return $"{(int)past.TotalMinutes}분 전";
        if (when.Date == now.Date) return "오늘 " + when.ToString("tt h:mm", Korean);
        if (when.Date == now.Date.AddDays(-1)) return "어제";
        return (when.Year == now.Year ? "" : $"{when.Year}년 ") + $"{when.Month}월 {when.Day}일";
    }

    public static string Amount(long bytes)
    {
        const double k = 1024;
        if (bytes == 0) return "0KB";
        if (bytes < k * k) return $"{Math.Ceiling(bytes / k):0}KB";
        var (size, unit) = bytes < k * k * k ? (bytes / k / k, "MB") : (bytes / k / k / k, "GB");
        return size.ToString(size < 99.95 ? "0.#" : "0", CultureInfo.InvariantCulture) + unit;
    }
}

public static class RecentFiles
{
    /// <summary>Browsers use these names until a file is complete.</summary>
    private static readonly string[] Unfinished = [".crdownload", ".part", ".partial", ".download", ".opdownload", ".tmp"];

    /// <summary>The newest files and folders in a folder, the newest first.</summary>
    public static List<RecentFile> In(string folder, int most)
    {
        var found = new List<RecentFile>();
        try
        {
            var all = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
            foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos("*", all))
            {
                if (item.Name.StartsWith('.') || Unfinished.Contains(item.Extension, StringComparer.OrdinalIgnoreCase)) continue;
                // A file copied from elsewhere keeps its old time of writing. A folder changes whenever something in it does.
                if (item is FileInfo file) found.Add(new(file.FullName, file.CreationTime > file.LastWriteTime ? file.CreationTime : file.LastWriteTime, file.Length, false));
                else found.Add(new(item.FullName, item.CreationTime, 0, true));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // It was moved or its drive is away.
        return [.. found.OrderByDescending(f => f.When).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Take(most)];
    }
}
