using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace DeskKitty.Core;

/// <summary>
/// The list in which Windows keeps the applications of the taskbar, in the order of the taskbar.
/// Every entry is a 0, a length of 4 bytes and an item of the shell. 255 is the end.
/// </summary>
public static class TaskbarPins
{
    /// <summary>The items of the shell, or null when the list is not like that.</summary>
    public static List<byte[]>? Entries(ReadOnlySpan<byte> list)
    {
        var found = new List<byte[]>();
        while (list.Length > 0 && list[0] != 255)
        {
            if (list[0] != 0 || list.Length < 5) return null;
            var length = BinaryPrimitives.ReadInt32LittleEndian(list[1..]);
            if (length < 2 || length > list.Length - 5 || !Whole(list.Slice(5, length))) return null;
            found.Add(list.Slice(5, length).ToArray());
            list = list[(5 + length)..];
        }
        return list.Length > 0 ? found : null;
    }

    /// <summary>The shell reads an item up to its end, which has to be inside.</summary>
    private static bool Whole(ReadOnlySpan<byte> item)
    {
        while (item.Length >= 2)
        {
            var part = BinaryPrimitives.ReadUInt16LittleEndian(item);
            if (part == 0) return true;
            if (part < 2 || part > item.Length) return false;
            item = item[part..];
        }
        return false;
    }
}
