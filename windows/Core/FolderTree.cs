using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DeskKitty.Core;

public static class FolderTree
{
    /// <summary>The files in a folder and in the ones inside it. Hidden files and folders that cannot be opened are left out.</summary>
    public static IEnumerable<string> Files(string folder, string pattern, int depth)
    {
        FileSystemInfo[] files, folders;
        try
        {
            var here = new DirectoryInfo(folder);
            files = here.GetFiles(pattern);
            folders = depth > 0 ? here.GetDirectories() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
        return files.Where(Shown).Select(f => f.FullName).Concat(folders.Where(Shown).SelectMany(f => Files(f.FullName, pattern, depth - 1)));
    }

    private static bool Shown(FileSystemInfo item) => (item.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0;
}
