using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using System;
using Button = Avalonia.Controls.Button;
using UiIcons = VPNRouter.Core.Services.UiIcons;

namespace VPNRouter.Android;

public partial class AndroidApp
{
    private Border? _aboutOverlay;
    private Border? _openDocument;
    private bool _documentHomeEnabled;
    private bool _documentAdvancedEnabled;
    private int _documentSession;

    private void OpenDocument(Border overlay, Button close)
    {
        if (_openDocument != null) return;
        _documentSession++;
        _openDocument = overlay;
        HideAndroidSoftKeyboard();
        if (_homeLayout != null)
        {
            _documentHomeEnabled = _homeLayout.IsEnabled;
            _homeLayout.IsEnabled = false;
        }
        if (_advShellOverlay != null)
        {
            _documentAdvancedEnabled = _advShellOverlay.IsEnabled;
            _advShellOverlay.IsEnabled = false;
        }
        overlay.IsVisible = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (_openDocument == overlay && close.IsEffectivelyVisible) close.Focus();
        }, DispatcherPriority.Loaded);
    }

    private bool CloseDocument()
    {
        if (_openDocument is not { } overlay) return false;
        _documentSession++;
        _openDocument = null;
        overlay.IsVisible = false;
        if (_homeLayout != null) _homeLayout.IsEnabled = _documentHomeEnabled;
        if (_advShellOverlay != null) _advShellOverlay.IsEnabled = _documentAdvancedEnabled;
        if (overlay == _logOverlay && _logViewerContent != null) _logViewerContent.Text = string.Empty;
        if (overlay == _aboutOverlay) overlay.Child = null;
        if (_advShellOverlay?.IsVisible != true) _kebabMenuButton?.Focus();
        return true;
    }

    private static Button DocumentAction(string icon, string label)
    {
        var button = HomeGhostButton(string.Empty);
        button.Content = IconContent(icon, 22);
        button.Padding = default;
        button.Width = 48;
        AutomationProperties.SetName(button, label);
        return button;
    }

    private static Border DocumentHeader(TextBlock title, Button close, Button? extra = null)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 4 };
        title.VerticalAlignment = VerticalAlignment.Center;
        title.TextWrapping = TextWrapping.Wrap;
        row.Children.Add(title);
        if (extra != null)
        {
            Grid.SetColumn(extra, 1);
            row.Children.Add(extra);
        }
        Grid.SetColumn(close, 2);
        row.Children.Add(close);
        return new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(16, 4, 8, 4),
            Child = row
        }.BindToken(Border.BackgroundProperty, "SurfaceRaisedBrush")
         .BindToken(Border.BorderBrushProperty, "BorderSubtleBrush");
    }

    private Border BuildAboutOverlay()
    {
        var overlay = new Border { IsVisible = false };
        overlay.BindToken(Border.BackgroundProperty, "SurfaceAppBrush");
        return overlay;
    }

    private void OnMenuAboutClicked(object? sender, RoutedEventArgs e)
    {
        if (_kebabPopup is not null) _kebabPopup.IsOpen = false;
        if (_aboutOverlay is null || _openDocument != null) return;
        var close = DocumentAction(UiIcons.X, Localization.AboutCloseBtn);
        close.Click += (_, _) => CloseDocument();
        _aboutOverlay.Child = BuildAboutContent(close);
        OpenDocument(_aboutOverlay, close);
    }

    private Control BuildAboutContent(Button close)
    {
        var logo = new Image
        {
            Source = LoadMascot(),
            Width = 66,
            Height = 66,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapInterpolationMode(logo, BitmapInterpolationMode.HighQuality);
        var logoTile = new Border
        {
            Width = 76,
            Height = 76,
            HorizontalAlignment = HorizontalAlignment.Center,
            CornerRadius = new CornerRadius(GetRadius("RadiusLg")),
            ClipToBounds = true,
            Child = logo,
        };
        logoTile.BindToken(Border.BackgroundProperty, "AccentBgSubtleBrush");

        var title = new TextBlock
        {
            Text = Localization.AboutTitle,
            FontSize = UiScale.Fs(13),
            FontWeight = FontWeight.SemiBold,
        };
        title.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var brand = new TextBlock
        {
            Text = Localization.AboutBrandName,
            FontSize = UiScale.Fs(18),
            FontWeight = FontWeight.Bold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        brand.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        var tagline = new TextBlock
        {
            Text = Localization.AboutTagline,
            FontSize = UiScale.Fs(11),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        tagline.BindToken(TextBlock.ForegroundProperty, "TextSecondaryBrush");

        var details = new Border
        {
            Padding = new Thickness(14, 10),
            CornerRadius = new CornerRadius(GetRadius("RadiusSm")),
            BorderThickness = new Thickness(1),
            Child = MakeAboutDetails(
                (Localization.AboutVersionLabel, $"v{VPNRouter.Core.AppVersion.Version}"),
                (Localization.AboutSingBoxLabel, ReadEmbeddedCoreVersion()),
                (Localization.AboutCreatorLabel, "NiniTux")),
        };
        details.BindToken(Border.BackgroundProperty, "SurfaceSunkenBrush");
        details.BindToken(Border.BorderBrushProperty, "BorderSubtleBrush");

        var repo = StyledSecondaryButton(Localization.AboutRepoLabel);
        repo.MinHeight = 48;
        repo.HorizontalAlignment = HorizontalAlignment.Stretch;
        repo.HorizontalContentAlignment = HorizontalAlignment.Center;
        repo.VerticalContentAlignment = VerticalAlignment.Center;
        repo.Click += OnMenuRepoClicked;
        var column = new StackPanel
        {
            Spacing = 14,
            Children = { logoTile, brand, tagline, details, repo },
        };
        var viewer = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = new Border { MaxWidth = 420, Margin = new Thickness(24, 22), Child = column },
        };
        AttachTouchScrolling(viewer);
        Grid.SetRow(viewer, 1);
        return new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*"),
            Children = { DocumentHeader(title, close), viewer },
        };
    }

    private static Control MakeAboutDetails(params (string Label, string Value)[] rows)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,3*"), ColumnSpacing = 12, RowSpacing = 8 };
        for (var i = 0; i < rows.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var labelText = new TextBlock { Text = rows[i].Label, FontSize = UiScale.Fs(10), TextWrapping = TextWrapping.Wrap };
            labelText.BindToken(TextBlock.ForegroundProperty, "TextMutedBrush");
            var valueText = new TextBlock { Text = rows[i].Value, FontSize = UiScale.Fs(11), TextWrapping = TextWrapping.Wrap };
            valueText.BindToken(TextBlock.ForegroundProperty, "TextPrimaryBrush");
            Grid.SetRow(labelText, i);
            Grid.SetRow(valueText, i);
            Grid.SetColumn(valueText, 1);
            grid.Children.Add(labelText);
            grid.Children.Add(valueText);
        }
        return grid;
    }

    private static string ReadEmbeddedCoreVersion()
    {
        try
        {
            var cls = Java.Lang.Class.ForName("com.ninitux.vpnrouter.LibboxRuntime");
            var method = cls.GetMethod("coreVersion");
            var version = method.Invoke(null)?.ToString();
            if (!string.IsNullOrWhiteSpace(version)) return version.Trim();
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Warn("VpnRouter.About", $"Embedded core version unavailable: {ex.GetType().Name}");
        }
        return Localization.AboutVersionUnknown;
    }
}
