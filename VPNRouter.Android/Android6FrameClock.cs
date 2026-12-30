using System.Runtime.InteropServices;
using Android.Views;
using Avalonia.Android;

namespace VPNRouter.Android;

// Avalonia 12 creates its native timer even when using software rendering.
// On Marshmallow use Java's vsync source on the same prepared Looper.
internal sealed unsafe class Android6FrameClock : Java.Lang.Object, Choreographer.IFrameCallback
{
    private readonly Choreographer _clock = Choreographer.Instance
        ?? throw new InvalidOperationException("Missing frame clock on the prepared Looper.");
    private readonly object _gate = new();
    private delegate* unmanaged<int, nint, void> _frame;
    private nint _data;
    private int _startupFrames;

    internal static void Install()
    {
        var library = NativeLibrary.Load("libvpnrouter_frames.so", typeof(Android6FrameClock).Assembly, null);
        var init = (delegate* unmanaged<delegate* unmanaged<nint>,
            delegate* unmanaged<nint, delegate* unmanaged<int, nint, void>, nint, void>, void>)
            NativeLibrary.GetExport(library, "vpnrouter_init_frame_clock");
        init(&GetInstance, &PostFrame);
        NativeLibrary.SetDllImportResolver(typeof(AvaloniaAndroidApplication<AndroidApp>).Assembly,
            (name, _, _) => name == "android" ? library : 0);
    }

    [UnmanagedCallersOnly]
    private static nint GetInstance()
    {
        try
        {
            // The framework owns one timer and its Looper for the process lifetime.
            return GCHandle.ToIntPtr(GCHandle.Alloc(new Android6FrameClock()));
        }
        catch (Exception error)
        {
            // A zero clock would silently leave a blank window. Exceptions cannot cross the native call.
            Environment.FailFast($"Cannot initialize the Android 6 frame clock ({error.GetType().Name}).");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static void PostFrame(nint handle, delegate* unmanaged<int, nint, void> frame, nint data)
    {
        try
        {
            if (frame == null || handle == 0 || data == 0)
                throw new ArgumentException("Invalid frame callback.");
            var timer = (Android6FrameClock)GCHandle.FromIntPtr(handle).Target!;
            lock (timer._gate)
            {
                timer._frame = frame;
                timer._data = data;
            }
            timer._clock.PostFrameCallback(timer);
        }
        catch (Exception error)
        {
            Environment.FailFast($"Cannot schedule the Android 6 frame ({error.GetType().Name}).");
        }
    }

    // Match Avalonia's pre-API 29 callback signature, including on 64-bit Android.
    public void DoFrame(long frameTimeNanos)
    {
        // Avalonia schedules the next frame from inside the callback.
        delegate* unmanaged<int, nint, void> frame;
        nint data;
        lock (_gate)
        {
            frame = _frame;
            data = _data;
            _frame = null;
        }
        if (frame == null)
            return;
        frame(unchecked((int)frameTimeNanos), data);
        if (_startupFrames < 2 && ++_startupFrames == 2)
            global::Android.Util.Log.Info("VpnRouter", "Android 6 frame clock delivered two callbacks");
    }
}
