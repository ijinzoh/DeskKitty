using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskKitty.Core;

namespace DeskKitty;

/// <summary>What the preview shows of one file. Reading is not for the thread of the windows.</summary>
internal sealed class PreviewFile : IDisposable
{
    private const int MostText = 100_000;

    public required string Path { get; init; }
    public string Name => System.IO.Path.GetFileName(Path) is { Length: > 0 } name ? name : Path;
    public PreviewKind Kind { get; private set; }
    /// <summary>Beside the name.</summary>
    public string Details { get; private set; } = "";
    /// <summary>The photo, the first page, or the icon of a file that cannot be shown.</summary>
    public BitmapSource? Picture { get; private set; }
    public string Text { get; private set; } = "";
    public PdfFile? Pdf { get; private set; }
    /// <summary>For a file that cannot be shown: its kind, its size and when it was changed.</summary>
    public List<string> Facts { get; } = [];

    public void Dispose() => Pdf?.Dispose();

    /// <summary>Returns null when the file is gone.</summary>
    /// <param name="w">The most pixels that a picture can have on the screen.</param>
    /// <param name="page">How many pixels a page of a PDF file is wide.</param>
    /// <param name="plain">Only the icon and the facts, which is quick.</param>
    public static PreviewFile? Read(string path, int w, int h, int page, bool plain = false)
    {
        var file = new PreviewFile { Path = path };
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                file.Describe(null, Directory.GetLastWriteTime(path), true);
                return file;
            }
            var info = new FileInfo(path);
            // Opening a file that is only in the cloud would download it.
            const int offline = 0x1000, onOpen = 0x40000, onRead = 0x400000;
            var away = ((int)attributes & (offline | onOpen | onRead)) != 0;
            if (!plain && !away && file.Contents(info, w, h, page)) return file;
            file.Describe(info.Length, info.LastWriteTime, away || plain);
            if (away) file.Facts.Add("인터넷에만 있는 파일");
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            file.Dispose();
            return null;
        }
    }

    /// <summary>Returns false when the file cannot be shown.</summary>
    private bool Contents(FileInfo info, int w, int h, int page)
    {
        var kind = PreviewText.KindOf(Path);
        var size = RecentFile.Amount(info.Length);
        try
        {
            switch (kind)
            {
                case PreviewKind.Picture:
                    Picture = Photo(Path, w, h, out var wide, out var tall);
                    Details = $"{wide} × {tall} · {size}";
                    break;
                case PreviewKind.Pdf:
                    Pdf = new(Path);
                    Picture = Pdf.Page(0, page);
                    break;
                case PreviewKind.Text or PreviewKind.Code:
                    using (var stream = Open(Path))
                    {
                        var bytes = new byte[(int)Math.Min(stream.Length, MostText)];
                        var read = 0;
                        while (read < bytes.Length && stream.Read(bytes, read, bytes.Length - read) is > 0 and var more) read += more;
                        Array.Resize(ref bytes, read);
                        var whole = stream.Length <= read;
                        if (PreviewText.Read(bytes, whole) is not { } text) return false;
                        (Text, Details) = (text, whole ? size : $"{size} · 앞부분만 표시");
                    }
                    break;
                default: return false;
            }
        }
        // Damaged, locked by a password, or a kind of picture that this Windows cannot read.
        catch (Exception e) when (e is not OutOfMemoryException || kind == PreviewKind.Picture)
        {
            Pdf?.Dispose();
            (Pdf, Picture, Details) = (null, null, "");
            return false;
        }
        Kind = kind;
        return true;
    }

    /// <summary>Others can still change, rename or delete the file.</summary>
    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>Reads only as many pixels as the screen can show, and turns photos the way the camera was held.</summary>
    private static BitmapSource Photo(string path, int w, int h, out int wide, out int tall)
    {
        using var stream = Open(path);
        var first = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
        (wide, tall) = (first.PixelWidth, first.PixelHeight);
        var turn = 1;
        try { turn = (first.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") is ushort o ? o : 1; }
        catch (Exception e) when (e is NotSupportedException or ArgumentException or InvalidOperationException or IOException or COMException) { }
        var aside = turn is >= 5 and <= 8;
        var fit = PreviewText.Fit(wide, tall, aside ? new(h, w) : new(w, h));
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (fit.W < wide) image.DecodePixelWidth = Math.Max(1, (int)Math.Round(fit.W));
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        if (aside) (wide, tall) = (tall, wide);
        if (turn is < 2 or > 8) return image;
        // 2, 4, 5 and 7 are also mirrored.
        var how = new TransformGroup();
        if (turn is 2 or 4 or 5 or 7) how.Children.Add(new ScaleTransform(-1, 1));
        how.Children.Add(new RotateTransform(turn switch { 3 or 4 => 180, 5 or 8 => 270, 6 or 7 => 90, _ => 0 }));
        var turned = new TransformedBitmap(image, how);
        turned.Freeze();
        return turned;
    }

    /// <param name="quick">Windows can need some time for a picture of the contents.</param>
    private void Describe(long? size, DateTime when, bool quick)
    {
        Picture = (quick ? null : Shell.Picture(Path, 256, true)) ?? Shell.Picture(Path, 256, false);
        var about = new Native.SHFILEINFO();
        const uint typeName = 0x400;
        Native.SHGetFileInfoW(Path, 0, ref about, Marshal.SizeOf<Native.SHFILEINFO>(), typeName);
        if (!string.IsNullOrEmpty(about.szTypeName)) Facts.Add(about.szTypeName);
        if (size is { } bytes) Facts.Add(RecentFile.Amount(bytes));
        else
        {
            try
            {
                const int most = 1000;
                var items = Directory.EnumerateFileSystemEntries(Path).Take(most + 1).Count();
                Facts.Add(items > most ? $"항목 {most}개 이상" : $"항목 {items}개");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        Facts.Add(RecentFile.Age(when, DateTime.Now) + " 수정");
    }
}
