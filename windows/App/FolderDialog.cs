using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DeskKitty;

/// <summary>The dialog of Windows for choosing folders.</summary>
internal sealed class FolderDialog : CommonDialog
{
    public string Title { get; init; } = "";
    public string InitialDirectory { get; init; } = "";
    public bool Multiselect { get; init; }
    public string[] FolderNames { get; private set; } = [];
    public string FolderName => FolderNames[0];

    public override void Reset() => FolderNames = [];

    protected override bool RunDialog(IntPtr owner)
    {
        const uint noChangeDirectory = 8, onlyFolders = 0x20, onlyFiles = 0x40, several = 0x200;
        const uint path = 0x80058000;
        var dialog = (IFileOpenDialog)new FileOpenDialog();
        try
        {
            dialog.SetOptions(noChangeDirectory | onlyFolders | onlyFiles | (Multiselect ? several : 0));
            dialog.SetTitle(Title);
            var kind = typeof(Native.IShellItem).GUID;
            if (Native.SHCreateItemFromParsingName(InitialDirectory, 0, ref kind, out Native.IShellItem start) == 0)
            {
                dialog.SetFolder(start);
                Marshal.ReleaseComObject(start);
            }
            if (dialog.Show(owner) != 0 || dialog.GetResults(out var chosen) != 0) return false;
            chosen.GetCount(out var count);
            var names = new string[count];
            for (uint i = 0; i < count; i++)
            {
                chosen.GetItemAt(i, out var item);
                item.GetDisplayName(path, out names[i]);
                Marshal.ReleaseComObject(item);
            }
            Marshal.ReleaseComObject(chosen);
            FolderNames = Array.FindAll(names, n => !string.IsNullOrEmpty(n));
            return FolderNames.Length > 0;
        }
        finally { Marshal.ReleaseComObject(dialog); }
    }

    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    private class FileOpenDialog;

    // Only the order of these counts. The ones without parameters are never called.
    [ComImport, Guid("D57C7288-D4AD-4768-BE02-9D969532D960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(nint owner);
        void SetFileTypes();
        void SetFileTypeIndex();
        void GetFileTypeIndex();
        void Advise();
        void Unadvise();
        void SetOptions(uint options);
        void GetOptions(out uint options);
        void SetDefaultFolder();
        void SetFolder(Native.IShellItem folder);
        void GetFolder();
        void GetCurrentSelection();
        void SetFileName();
        void GetFileName();
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel();
        void SetFileNameLabel();
        void GetResult();
        void AddPlace();
        void SetDefaultExtension();
        void Close();
        void SetClientGuid();
        void ClearClientData();
        void SetFilter();
        [PreserveSig] int GetResults(out IShellItemArray items);
    }

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler();
        void GetPropertyStore();
        void GetPropertyDescriptionList();
        void GetAttributes();
        void GetCount(out uint count);
        void GetItemAt(uint index, out Native.IShellItem item);
    }
}
