using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;
using static DeskKitty.WinRt;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace DeskKitty;

/// <param name="Skips">There can be a next one.</param>
internal sealed record Song(string Title, string Artist, bool Playing, bool Skips, ImageSource? Art);

/// <summary>
/// The music or video that the media keys of a keyboard control, whichever application plays it. It is only asked for
/// while the control center is open. Everything here can take a moment, so it is not for the thread of the windows.
/// </summary>
internal static class Music
{
    private static readonly object Gate = new();
    private static GlobalSystemMediaTransportControlsSessionManager? manager;
    private static Song? last;
#if DESKKITTY_TESTS
    public static Song? Example { get; set; }
#endif

    /// <summary>Null when nothing is playing or paused.</summary>
    public static Song? Now
    {
        get
        {
#if DESKKITTY_TESTS
            if (SystemStatus.Laptop) return Example;
#endif
            lock (Gate)
            {
                var answered = false;
                last = Try(() =>
                {
                    var song = Read();
                    answered = true;
                    return song;
                }, null);
                if (!answered) manager = null; // Ask for a new one the next time.
                return last;
            }
        }
    }

    public static void Toggle()
    {
#if DESKKITTY_TESTS
        if (SystemStatus.Laptop) { Example = Example! with { Playing = !Example.Playing }; return; }
#endif
        Try(() => manager?.GetCurrentSession() is { } s && Wait(s.TryTogglePlayPauseAsync()), false);
    }

    public static void Skip()
    {
#if DESKKITTY_TESTS
        if (SystemStatus.Laptop) { Example = Example! with { Title = "다음 노래" }; return; }
#endif
        Try(() => manager?.GetCurrentSession() is { } s && Wait(s.TrySkipNextAsync()), false);
    }

    private static Song? Read()
    {
        manager ??= Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
        if (manager.GetCurrentSession() is not { } session || session.GetPlaybackInfo() is not { } info) return null;
        if (info.PlaybackStatus is not (Status.Playing or Status.Paused or Status.Changing)) return null;
        var about = Wait(session.TryGetMediaPropertiesAsync());
        if (about?.Title?.Trim() is not { Length: > 0 } title) return null;
        var artist = (string.IsNullOrWhiteSpace(about.Artist) ? about.AlbumArtist : about.Artist)?.Trim() ?? "";
        var known = last?.Title == title && last.Artist == artist ? last : null;
        // Between two songs it is neither.
        var playing = info.PlaybackStatus == Status.Changing ? known?.Playing ?? true : info.PlaybackStatus == Status.Playing;
        return new(title, artist, playing, info.Controls.IsNextEnabled, known?.Art ?? Try(() => Picture(about.Thumbnail), null));
    }

    private static BitmapSource? Picture(IRandomAccessStreamReference? from)
    {
        if (from is null) return null;
        using var stream = Wait(from.OpenReadAsync());
        if (stream.Size is 0 or > 20_000_000) return null;
        var bytes = new byte[stream.Size];
        using (var reader = new DataReader(stream.GetInputStreamAt(0)))
        {
            Wait(reader.LoadAsync((uint)bytes.Length));
            reader.ReadBytes(bytes);
        }
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 108; // Three times its size on screen.
        image.StreamSource = new MemoryStream(bytes);
        image.EndInit();
        image.Freeze();
        return image;
    }
}
