using System.Text.Json;
using Avalonia.Headless.XUnit;
using VPNRouter.App.ViewModels;
using VPNRouter.Core;
using VPNRouter.Core.Localization;
using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using VPNRouter.Headless.Features;
using VPNRouter.Headless.Storage;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

[Collection(SafeModeStateCollection.Name)]
public sealed class SharedConfigSelectionTests
{
    [AvaloniaFact]
    public void DesktopSavePreservesSelectionByIdOfSecondSameNameTcpRow()
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "The Headless store refuses the symlink ancestor of macOS temporary paths.");
        const string firstHost = "first.invalid";
        const string secondHost = "second.invalid";
        const string syntheticId = "00000000-0000-4000-8000-000000000001";
        var previousDataDir = AppPaths.DataDir;
        var previousLanguage = Strings.Lang;
        var directory = Directory.CreateTempSubdirectory("vpnrouter-shared-selection-");
        try
        {
            using var logger = new Serilog.LoggerConfiguration().CreateLogger();
            var storage = new ConfigStorage(directory.FullName, logger);
            Assert.Equal(storage.ConfigPath, AppPaths.ConfigYamlPath);
            var settings = storage.GetSettings();
            settings.App.ConfigMode = "generated";
            settings.App.Language = "en";
            settings.App.UiMode = "advanced";
            storage.SaveSettings(settings, storage.CurrentRevision);

            var servers = new ServerFeature(storage, logger);
            var text = $"vless://{syntheticId}@{firstHost}:443?security=none#same\n" +
                $"vless://{syntheticId}@{secondHost}:443?security=none#same";
            servers.Import(JsonSerializer.SerializeToElement(new { revision = storage.CurrentRevision, text }));
            var rows = ListRows(servers);
            Assert.Equal(new[] { "same", "same" }, rows.Select(row => row.GetProperty("name").GetString()));
            var selectedId = rows[1].GetProperty("id").GetString();
            Assert.NotEqual(rows[0].GetProperty("id").GetString(), selectedId);
            servers.Select(JsonSerializer.SerializeToElement(new { revision = storage.CurrentRevision, id = selectedId }));
            Assert.Equal(selectedId, SelectedId(servers));
            Assert.Equal(secondHost, Assert.Single(VlessServersResolver.GetActiveServers(storage.GetSettings())).Server);

            using var viewModel = new MainWindowViewModel(RealSettingsStore.Instance, logger);
            Assert.Equal(secondHost, viewModel.SelectedServer?.Server);
            var mtu = viewModel.TunMtu == 1400 ? 1380 : 1400;
            viewModel.TunMtu = mtu;

            var reopened = new ConfigStorage(directory.FullName, logger);
            var saved = reopened.GetSettings();
            Assert.Equal(mtu, saved.Tun.Mtu);
            Assert.Equal("generated", saved.App.ConfigMode);
            Assert.False(saved.Vless.AutoSelectBestServer);
            var second = Assert.Single(saved.Vless.Servers, row => row.Server == secondHost);
            Assert.Equal(SubscriptionEntry.RowKey(second), saved.Vless.ActiveServerRow);
            Assert.Equal(selectedId, SelectedId(new ServerFeature(reopened, logger)));
            VlessServersResolver.Resolve(saved);
            var exit = Assert.Single(VlessServersResolver.GetActiveServers(saved));
            Assert.Equal(secondHost, ConfigGenerator.BuildVlessOutboundCore(exit, "proxy").Server);
        }
        finally
        {
            Strings.Lang = previousLanguage;
            AppPaths.OverrideDataDir(previousDataDir);
            directory.Delete(recursive: true);
        }
    }

    private static string? SelectedId(ServerFeature servers) =>
        Assert.Single(ListRows(servers), row => row.GetProperty("selected").GetBoolean()).GetProperty("id").GetString();

    private static JsonElement[] ListRows(ServerFeature servers)
    {
        var result = servers.List(JsonSerializer.SerializeToElement(new { }));
        return JsonSerializer.SerializeToElement(result, result.GetType()).GetProperty("items").EnumerateArray().ToArray();
    }
}
