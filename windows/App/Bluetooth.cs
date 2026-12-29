using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Foundation;

namespace DeskKitty;

/// <summary>Bluetooth of this PC. Everything here can take a moment, so it is not for the thread of the windows.</summary>
internal static class Bluetooth
{
#if DESKKITTY_TESTS
    private static bool example = true;
#endif

    /// <summary>Whether it is on, or null when this PC has none.</summary>
    public static bool? On
    {
        get
        {
#if DESKKITTY_TESTS
            if (SystemStatus.Laptop) return example;
#endif
            return Try<bool?>(() => Find() is { } radio ? radio.State == RadioState.On : null, null);
        }
    }

    /// <returns>False when Windows does not allow it, for example because of its privacy settings.</returns>
    public static bool Set(bool on)
    {
#if DESKKITTY_TESTS
        if (SystemStatus.Laptop) { example = on; return true; }
#endif
        return Try(() => Wait(Radio.RequestAccessAsync()) == RadioAccessStatus.Allowed
            && Find() is { } radio && Wait(radio.SetStateAsync(on ? RadioState.On : RadioState.Off)) == RadioAccessStatus.Allowed, false);
    }

    /// <summary>The names of the devices that are connected now.</summary>
    public static IReadOnlyList<string> Connected
    {
        get
        {
#if DESKKITTY_TESTS
            if (SystemStatus.Laptop) return example ? ["내 이어폰"] : [];
#endif
            // Many devices are known both ways, with the same name.
            return Try<IReadOnlyList<string>>(() => [.. new[]
            {
                BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
                BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),
            }.SelectMany(which => Wait(DeviceInformation.FindAllAsync(which))).Select(d => d.Name.Trim()).Where(n => n.Length > 0).Distinct()], []);
        }
    }

    private static Radio? Find() => Wait(Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);

    private static T Try<T>(Func<T> use, T none)
    {
        try { return use(); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException or TypeLoadException or InvalidOperationException or TimeoutException or ArgumentException or System.IO.IOException) { return none; }
    }

    private static T Wait<T>(IAsyncOperation<T> work)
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
