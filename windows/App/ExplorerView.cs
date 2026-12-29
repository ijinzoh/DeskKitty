using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DeskKitty;

/// <summary>The file that is selected in File Explorer or on the desktop.</summary>
internal static class ExplorerView
{
    /// <summary>File Explorer and the desktop. Other programs have lists of files too, but they do not tell what is selected.</summary>
    public static bool Is(nint window) => ClassOf(window) is "CabinetWClass" or "Progman" or "WorkerW";

    public static bool Desktop(nint window) => ClassOf(window) is "Progman" or "WorkerW";

    /// <summary>The list of files that has the keyboard, or 0 while a name is written or something else has it.</summary>
    public static nint List(nint window)
    {
        if (window == 0 || !Is(window)) return 0;
        var info = new Native.GUITHREADINFO { cbSize = Marshal.SizeOf<Native.GUITHREADINFO>() };
        if (!Native.GetGUIThreadInfo(Native.GetWindowThreadProcessId(window, out _), ref info)) return 0;
        const uint inMenu = 0x4 | 0x8 | 0x10;
        if ((info.flags & inMenu) != 0 || info.hwndFocus == 0 || ClassOf(info.hwndFocus) is not ("DirectUIHWND" or "SysListView32")) return 0;
        for (var h = Native.GetParent(info.hwndFocus); h != 0 && h != window; h = Native.GetParent(h))
            if (ClassOf(h) == "SHELLDLL_DefView") return info.hwndFocus;
        return 0;
    }

    /// <summary>Asks Explorer on a thread of its own, because it can take a moment and its objects need a thread of the same kind as its windows.</summary>
    public static Task<string?> Ask(nint list)
    {
        var answer = new TaskCompletionSource<string?>();
        var thread = new Thread(() =>
        {
            try { answer.SetResult(Selected(list)); }
            catch (Exception e) { answer.SetException(e); }
        }) { IsBackground = true, Name = "Explorer" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return answer.Task;
    }

    /// <summary>The path of the first selected file.</summary>
    /// <param name="list">What <see cref="List"/> returned. It tells which tab is meant.</param>
    public static string? Selected(nint list)
    {
        object? windows = null;
        try
        {
            windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), true)!);
            var all = (IShellWindows)windows!;
            object nothing = null!, desktop = 0;
            // The desktop is not one of the windows that are counted.
            if (all.FindWindowSW(ref desktop, ref nothing, 8, out _, 1, out var one) == 0 && one is not null && Selected(one, list, out var path)) return path;
            if (all.Count(out var count) != 0) return null;
            for (var i = 0; i < count; i++)
                if (all.Item(i, out var item) == 0 && item is not null && Selected(item, list, out path)) return path;
            return null;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or InvalidComObjectException) { return null; } // The window was closed meanwhile.
        finally { Free(windows); }
    }

    /// <summary>Returns true when the list belongs to this window or tab.</summary>
    private static bool Selected(object window, nint list, out string? path)
    {
        path = null;
        object? found = null, view = null, items = null, item = null;
        try
        {
            if (window is not IServiceProvider services) return false;
            Guid browser = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), kind = typeof(IShellBrowser).GUID;
            if (services.QueryService(ref browser, ref kind, out found) != 0 || found is not IShellBrowser shell) return false;
            if (shell.QueryActiveShellView(out view) != 0 || view is not IShellView shown || shown.GetWindow(out var own) != 0 || !Native.IsChild(own, list)) return false;
            kind = typeof(IShellItemArray).GUID;
            if (view is not IFolderView folder || folder.Items(1, ref kind, out items) != 0 || items is not IShellItemArray chosen) return true;
            if (chosen.GetCount(out var count) != 0 || count == 0 || chosen.GetItemAt(0, out var first) != 0) return true;
            item = first;
            const uint filePath = 0x80058000;
            if (first.GetDisplayName(filePath, out var name) == 0) path = name;
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { return false; }
        finally { foreach (var o in new[] { item, items, view, found, window }) Free(o); }
    }

    private static void Free(object? o)
    {
        if (o is not null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
    }

    private static string ClassOf(nint window)
    {
        var name = new StringBuilder(64);
        Native.GetClassNameW(window, name, 64);
        return name.ToString();
    }

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        [PreserveSig] int Count(out int count);
        [PreserveSig] int Item([MarshalAs(UnmanagedType.Struct)] object index, [MarshalAs(UnmanagedType.IDispatch)] out object? window);
        [PreserveSig] int NewEnum(out nint all);
        [PreserveSig] int Register(nint window, int hwnd, int kind, out int cookie);
        [PreserveSig] int RegisterPending(int thread, nint place, nint root, int kind, out int cookie);
        [PreserveSig] int Revoke(int cookie);
        [PreserveSig] int OnNavigate(int cookie, nint place);
        [PreserveSig] int OnActivated(int cookie, short active);
        [PreserveSig] int FindWindowSW([MarshalAs(UnmanagedType.Struct)] ref object place, [MarshalAs(UnmanagedType.Struct)] ref object root,
            int kind, out int hwnd, int options, [MarshalAs(UnmanagedType.IDispatch)] out object? window);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object? found);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        [PreserveSig] int GetWindow(out nint window);
        [PreserveSig] int ContextSensitiveHelp(bool on);
        [PreserveSig] int InsertMenusSB(nint menu, nint widths);
        [PreserveSig] int SetMenuSB(nint menu, nint reserved, nint window);
        [PreserveSig] int RemoveMenusSB(nint menu);
        [PreserveSig] int SetStatusTextSB(nint text);
        [PreserveSig] int EnableModelessSB(bool on);
        [PreserveSig] int TranslateAcceleratorSB(nint message, ushort id);
        [PreserveSig] int BrowseObject(nint item, uint flags);
        [PreserveSig] int GetViewStateStream(uint mode, out nint stream);
        [PreserveSig] int GetControlWindow(uint id, out nint window);
        [PreserveSig] int SendControlMsg(uint id, uint message, nint w, nint l, out nint result);
        [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object? view);
    }

    /// <summary>Only its first line, which it has from IOleWindow.</summary>
    [ComImport, Guid("000214E3-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        [PreserveSig] int GetWindow(out nint window);
    }

    [ComImport, Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        [PreserveSig] int GetCurrentViewMode(out uint mode);
        [PreserveSig] int SetCurrentViewMode(uint mode);
        [PreserveSig] int GetFolder(ref Guid kind, out nint folder);
        [PreserveSig] int Item(int index, out nint item);
        [PreserveSig] int ItemCount(uint flags, out int count);
        [PreserveSig] int Items(uint flags, ref Guid kind, [MarshalAs(UnmanagedType.IUnknown)] out object? items);
    }

    [ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(nint bind, ref Guid handler, ref Guid kind, out nint result);
        [PreserveSig] int GetPropertyStore(int flags, ref Guid kind, out nint store);
        [PreserveSig] int GetPropertyDescriptionList(nint key, ref Guid kind, out nint list);
        [PreserveSig] int GetAttributes(int flags, uint mask, out uint attributes);
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetItemAt(uint index, [MarshalAs(UnmanagedType.Interface)] out Native.IShellItem item);
    }
}
