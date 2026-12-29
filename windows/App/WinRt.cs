using System;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Foundation;

namespace DeskKitty;

/// <summary>
/// For parts of Windows that answer later. Not for the thread of the windows. The usual way to wait belongs to a
/// library that is not a part of every Windows.
/// </summary>
internal static class WinRt
{
    public static T Try<T>(Func<T> use, T none)
    {
        try { return use(); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or TypeLoadException or InvalidOperationException or TimeoutException
            or ArgumentException or NotSupportedException or FormatException or System.IO.IOException) { return none; }
    }

    public static T Wait<T>(IAsyncOperation<T> work)
    {
        for (var i = 0; work.Status == AsyncStatus.Started; i++)
        {
            if (i > 500) throw new TimeoutException();
            Thread.Sleep(10);
        }
        if (work.Status == AsyncStatus.Error) throw work.ErrorCode;
        return work.GetResults();
    }
}
