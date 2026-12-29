using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace DeskKitty;

/// <summary>Pictures of the pages of a PDF file, made by Windows itself. Not for the thread of the windows.</summary>
internal sealed class PdfFile : IDisposable
{
    private readonly IRandomAccessStream file;
    private readonly PdfDocument document;

    private static bool used;

    public int Pages { get; }

    /// <summary>Fails when the file is damaged or needs a password.</summary>
    public PdfFile(string path)
    {
        used = true;
        // Others can still rename or delete the file.
        const uint read = 0, shareAll = 0x40;
        Marshal.ThrowExceptionForHR(Native.SHCreateStreamOnFileEx(path, read | shareAll, 0, false, 0, out var stream));
        var iid = new Guid("905A0FE1-BC53-11DF-8C49-001E4FC686DA");
        try { Marshal.ThrowExceptionForHR(Native.CreateRandomAccessStreamOverStream(stream, 0, ref iid, out var made)); file = (IRandomAccessStream)made; }
        finally { Marshal.ReleaseComObject(stream); }
        try
        {
            document = Wait(PdfDocument.LoadFromStreamAsync(file));
            Pages = (int)document.PageCount;
            if (Pages == 0) throw new InvalidDataException();
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public BitmapSource Page(int number, int wide)
    {
        using var page = document.GetPage((uint)number);
        using var made = new InMemoryRandomAccessStream();
        Wait(page.RenderToStreamAsync(made, new PdfPageRenderOptions { DestinationWidth = (uint)wide }));
        var bytes = new byte[made.Size];
        using (var reader = new DataReader(made.GetInputStreamAt(0)))
        {
            Wait(reader.LoadAsync((uint)bytes.Length));
            reader.ReadBytes(bytes);
        }
        var picture = BitmapFrame.Create(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        picture.Freeze();
        return picture;
    }

    /// <summary>
    /// The last thing a program does. After a PDF file the part of Windows for it fails while the process ends, because
    /// it puts its graphics device away when all threads are gone. Without this Windows would report a crash.
    /// </summary>
    public static void End(int code)
    {
        if (used) Native.TerminateProcess(Native.GetCurrentProcess(), (uint)code);
    }

    public void Dispose()
    {
        file.Dispose();
        Marshal.ReleaseComObject(document);
    }

    // The usual way to wait belongs to a library that is not a part of every Windows.

    private static T Wait<T>(IAsyncOperation<T> work)
    {
        End(work);
        return work.GetResults();
    }

    private static void Wait(IAsyncAction work)
    {
        End(work);
        work.GetResults();
    }

    private static void End(IAsyncInfo work)
    {
        while (work.Status == AsyncStatus.Started) Thread.Sleep(3);
        if (work.Status == AsyncStatus.Error) throw work.ErrorCode;
    }
}
