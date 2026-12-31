using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace VPNRouter.App.Views;

/// <summary>Fit the outer frame to one display without fighting moves inside that display.</summary>
internal sealed class WindowWorkArea
{
    private readonly Window _window;
    private readonly Size _minimum;
    private (PixelRect Area, double Scale)? _display;
    private Screens? _screens;
    private bool _queued;

    public WindowWorkArea(Window window)
    {
        _window = window;
        _minimum = new Size(window.MinWidth, window.MinHeight);
        window.Opened += OnOpened;
        window.Closed += OnClosed;
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        if (_screens == null)
        {
            _screens = _window.Screens;
            _screens.Changed += OnDisplayChanged;
            _window.ScalingChanged += OnDisplayChanged;
            _window.PositionChanged += OnMoved;
            _window.PropertyChanged += OnWindowPropertyChanged;
        }
        Fit();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_screens != null) _screens.Changed -= OnDisplayChanged;
        _screens = null;
        _window.ScalingChanged -= OnDisplayChanged;
        _window.PositionChanged -= OnMoved;
        _window.PropertyChanged -= OnWindowPropertyChanged;
        _window.Opened -= OnOpened;
        _window.Closed -= OnClosed;
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty && _window.WindowState == WindowState.Normal)
            OnDisplayChanged(sender, EventArgs.Empty);
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        _display = null;
        OnMoved(sender, e);
    }

    private void OnMoved(object? sender, EventArgs e)
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _queued = false;
            Fit(onlyOnChange: true);
        }, DispatcherPriority.Loaded);
    }

    internal void Fit(bool onlyOnChange = false)
    {
        if (_screens == null || _window.WindowState != WindowState.Normal) return;
        var screen = _screens.ScreenFromWindow(_window) ?? _screens.Primary;
        if (screen == null || screen.Scaling <= 0) return;
        var area = screen.WorkingArea;
        if (area.Width <= 0 || area.Height <= 0) return;
        if (onlyOnChange && _display == (area, screen.Scaling)) return;
        _display = (area, screen.Scaling);

        var client = _window.ClientSize;
        var frame = _window.FrameSize;
        var decoration = new Size(
            frame?.Width > client.Width ? frame.Value.Width - client.Width : 16,
            frame?.Height > client.Height ? frame.Value.Height - client.Height : 48);
        var requested = new Size(double.IsFinite(_window.Width) ? _window.Width : client.Width,
                                 double.IsFinite(_window.Height) ? _window.Height : client.Height);
        var (size, origin) = Constrain(area, screen.Scaling, decoration, requested, _minimum, _window.Position);
        _window.MinWidth = Math.Min(size.Width, _minimum.Width);
        _window.MinHeight = Math.Min(size.Height, _minimum.Height);
        if (_window.Width != size.Width) _window.Width = size.Width;
        if (_window.Height != size.Height) _window.Height = size.Height;
        if (_window.Position != origin) _window.Position = origin;
    }

    internal static (Size Size, PixelPoint Origin) Constrain(PixelRect area, double scale, Size decoration,
        Size requested, Size minimum, PixelPoint position)
    {
        var width = Math.Max(1, Math.Min(Math.Max(minimum.Width, requested.Width),
            Math.Floor(area.Width / scale - decoration.Width)));
        var height = Math.Max(1, Math.Min(Math.Max(minimum.Height, requested.Height),
            Math.Floor(area.Height / scale - decoration.Height)));
        var right = area.Right - (int)Math.Ceiling((width + decoration.Width) * scale);
        var bottom = area.Bottom - (int)Math.Ceiling((height + decoration.Height) * scale);
        return (new Size(width, height), new PixelPoint(
            Math.Clamp(position.X, area.X, Math.Max(area.X, right)),
            Math.Clamp(position.Y, area.Y, Math.Max(area.Y, bottom))));
    }
}
