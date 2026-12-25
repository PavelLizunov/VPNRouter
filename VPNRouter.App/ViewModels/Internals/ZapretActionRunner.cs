using System.Collections.ObjectModel;
using Avalonia.Threading;

namespace VPNRouter.App.ViewModels.Internals;

internal static class ZapretActionRunner
{
    internal static async Task RunAsync(string title,
        Func<CancellationToken, IAsyncEnumerable<string>> action,
        Func<bool> canStart,
        Action<bool> setRunning,
        Action<string> setTitle,
        ObservableCollection<string> output,
        Action<Exception> logError)
    {
        if (!canStart()) return;
        setRunning(true);
        setTitle(title);
        output.Clear();
        try
        {
            await Task.Run(async () =>
            {
                await foreach (var line in action(CancellationToken.None))
                {
                    var captured = line;
                    await Dispatcher.UIThread.InvokeAsync(() => output.Add(captured));
                }
            });
        }
        catch (Exception ex)
        {
            logError(ex);
            await Dispatcher.UIThread.InvokeAsync(() => output.Add($"ERROR: {ex.Message}"));
        }
        finally { setRunning(false); }
    }
}
