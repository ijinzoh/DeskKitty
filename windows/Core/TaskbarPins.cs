using System;
using System.Collections.Generic;

namespace DeskKitty.Core;

/// <summary>
/// The list in which Windows keeps the applications of the taskbar, in the order of the taskbar.
/// Every entry is a 0, a length of 4 bytes and an item of the shell. 255 is the end.
/// </summary>
public static class TaskbarPins
{
    /// <summary>The items of the shell, or null when the list is not like that.</summary>
    public static List<byte[]>? Entries(byte[] list)
    {
        var found = new List<byte[]>();
        var at = 0;
        while (at < list.Length && list[at] != 255)
        {
            if (list[at] != 0 || list.Length - at < 5) return null;
            var length = BitConverter.ToInt32(list, at + 1);
            if (length < 2 || length > list.Length - at - 5) return null;
            var item = new byte[length];
            Array.Copy(list, at + 5, item, 0, length);
            if (!Whole(item)) return null;
            found.Add(item);
            at += 5 + length;
        }
        return at < list.Length ? found : null;
    }

    /// <summary>The shell reads an item up to its end, which has to be inside.</summary>
    private static bool Whole(byte[] item)
    {
        for (var at = 0; at + 2 <= item.Length;)
        {
            var part = BitConverter.ToUInt16(item, at);
            if (part == 0) return true;
            if (part < 2 || part > item.Length - at) return false;
            at += part;
        }
        return false;
    }
}
