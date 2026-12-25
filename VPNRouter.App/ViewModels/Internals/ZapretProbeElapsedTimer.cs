using Avalonia.Threading;

namespace VPNRouter.App.ViewModels.Internals;

internal sealed class ZapretProbeElapsedTimer(
    Func<bool> isDisposed, Action<int> setSeconds, Action<Exception> logError)
{
    private Timer? _timer;

    internal void Start()
    {
        var started = DateTime.UtcNow;
        setSeconds(0);
        Stop();
        Timer? current = null;
        current = new Timer(_ =>
        {
            if (isDisposed()) return;
            try
            {
                var elapsed = (int)(DateTime.UtcNow - started).TotalSeconds;
                Dispatcher.UIThread.Post(() =>
                {
                    // A queued tick can outlive the probe that posted it.
                    if (current == _timer && !isDisposed()) setSeconds(elapsed);
                });
            }
            catch (Exception ex)
            {
                logError(ex);
            }
        }, null, dueTime: TimeSpan.FromSeconds(1), period: TimeSpan.FromSeconds(1));
        _timer = current;
    }

    internal void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }
}
