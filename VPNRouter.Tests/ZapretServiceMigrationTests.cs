using VPNRouter.Core.Services;
using VPNRouter.Tests.Fakes;

namespace VPNRouter.Tests;

public sealed class ZapretServiceMigrationTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vpnrouter-zapret-migration-").FullName;
    private ZapretServiceOwnership _paths => new(Path.Combine(_root, "legacy edition", "bin"),
        Path.Combine(_root, "protected edition", "bin"));
    private readonly Dictionary<string, FakeRegistration> _services = [];
    private IReadOnlyList<ZapretLegacyServices.Strategy> _catalogue = [];
    private IWindowsRegistration? Open(string name, bool writable) => _services.GetValueOrDefault(name);
    private ZapretLegacyServices.Result Migrate(string? selection = null) => ZapretLegacyServices.Migrate(_paths, Open, () => _catalogue, selection);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void WriteProtectedDriver(string name, string contents = "driver fixture")
    {
        Directory.CreateDirectory(_paths.ProtectedBin);
        File.WriteAllText(Path.Combine(_paths.ProtectedBin, name), contents);
    }

    private FakeRegistration Old(string? label, uint start = 2, bool active = true)
    {
        var service = new FakeRegistration(new($"\"{Path.Combine(_paths.LegacyBin, "winws.exe")}\" --previous-option", 16, start)) { IsActive = active };
        if (label != null) service.Values["zapret-discord-youtube"] = label;
        _services["zapret"] = service;
        return service;
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    public void MissingPackageParksServiceAndVerifiedSelectionRestoresOnlyItsNativeArguments(int mode, bool active)
    {
        var old = Old("general (ALT3)", (uint)mode, active);
        Assert.True(Migrate().NeedsPackage);
        Assert.Equal(4u, old.Config.Start);
        Assert.False(old.IsActive);
        Assert.DoesNotContain("previous", old.Config.Image);
        Assert.Contains(_paths.ProtectedBin, old.Config.Image);
        int parkedChanges = old.Changes;
        Assert.True(Migrate().SafeForReboot);
        Assert.Equal(parkedChanges, old.Changes);

        _catalogue = [new("general (ALT3)", () => ["--wf-tcp=443", "--hostlist=protected list.txt"])];
        Assert.Null(Migrate().Message);
        Assert.Equal((uint)mode, old.Config.Start);
        Assert.Equal(active, old.IsActive);
        Assert.Contains("\"--hostlist=protected list.txt\"", old.Config.Image);
        Assert.DoesNotContain("--previous-option", old.Config.Image);
        Assert.False(old.Values.ContainsKey("VPNRouterMigrationV1"));
        var changes = old.Changes;
        Assert.Null(Migrate().Message);
        Assert.Equal(changes, old.Changes);
    }

    [Fact]
    public void PreInstallSnapshotSurvivesAStopAndDisabledStartModeBeforeFilesWereReplaced()
    {
        var old = Old("general", 4, false);
        old.Values["VPNRouterPreUpgradeState"] = 18;
        _catalogue = [new("general", () => ["--wf-tcp=443"])];
        Assert.Null(Migrate().Message);
        Assert.Equal(2u, old.Config.Start);
        Assert.True(old.IsActive);
    }

    [Fact]
    public void UnlabelledSelectionCanBeRecoveredByFingerprintOrExplicitInstalledName()
    {
        var old = Old(null);
        Migrate();
        _catalogue = [new("general", () => ["--previous-option"])];
        Assert.Null(Migrate().Message);
        Assert.Equal(2u, old.Config.Start);
        old = Old("../old selection");
        _catalogue = [new("general", () => ["--wf-tcp=80"])];
        Assert.NotNull(Migrate().Message);
        Assert.NotNull(Migrate("other").Message);
        Assert.Null(Migrate("general").Message);
        Assert.Contains("--wf-tcp=80", old.Config.Image);
    }

    [Fact]
    public void ForeignRegistrationAndSharedDriverArePreservedAndBlockRestore()
    {
        var old = Old("general");
        var other = new FakeRegistration(new("other driver.sys", 1, 3)) { IsActive = true };
        _services["WinDivert"] = other;
        _catalogue = [new("general", () => ["--wf-tcp=443"])];
        Assert.Contains("conflict", Migrate().Message);
        Assert.True(other.IsActive);
        Assert.Equal(0, other.Changes);
        Assert.Equal(2u, old.Config.Start);
        Assert.True(old.IsActive);
        Assert.Equal(0, old.Changes);
        Assert.False(old.Values.ContainsKey("VPNRouterMigrationV1"));
        _services["zapret"] = new FakeRegistration(new("foreign.exe", 16, 2)) { IsActive = true };
        Migrate();
        Assert.True(_services["zapret"].IsActive);
        Assert.Equal(0, _services["zapret"].Changes);
    }

    [Fact]
    public async Task ExplicitRepairDownloadsOnceOutsideMigrationAndRestoresTheSavedSelection()
    {
        var old = Old("general", 3, true);
        int downloads = 0;
        Task Acquire()
        {
            downloads++;
            Assert.Equal(4u, old.Config.Start);
            _catalogue = [new("general", () => ["--wf-tcp=443"])];
            return Task.CompletedTask;
        }
        var result = await ZapretLegacyServices.RepairAsync(() => Task.FromResult(Migrate()), Acquire, Serilog.Log.Logger);
        Assert.Null(result.Message);
        Assert.True(old.IsActive);
        Assert.Equal(3u, old.Config.Start);
        Assert.Contains("--wf-tcp=443", old.Config.Image);
        Assert.DoesNotContain("previous-option", old.Config.Image);
        await ZapretLegacyServices.RepairAsync(() => Task.FromResult(Migrate()), Acquire, Serilog.Log.Logger);
        Assert.Equal(1, downloads);
    }

    [Fact]
    public async Task FailedAcquisitionRetainsChoiceAndTheNextExplicitRepairRestoresIt()
    {
        var service = Old("general (ALT3)", 3, true);
        var result = await ZapretLegacyServices.RepairAsync(() => Task.FromResult(Migrate()),
            () => Task.FromException(new IOException("offline")), Serilog.Log.Logger);
        Assert.True(result.SafeForReboot);
        Assert.True(result.NeedsPackage);
        Assert.Contains("--migrate-zapret", result.Message);
        Assert.Equal(4u, service.Config.Start);
        Assert.False(service.IsActive);
        var choice = Assert.IsType<string[]>(service.Values["VPNRouterMigrationV1"]);
        Assert.Equal(new[] { "3", "1", "general (ALT3)" }, choice[..3]);
        Assert.DoesNotContain("--previous-option", choice);

        result = await ZapretLegacyServices.RepairAsync(() => Task.FromResult(Migrate()), () =>
        {
            _catalogue = [new("general (ALT3)", () => ["--wf-tcp=80"])];
            return Task.CompletedTask;
        }, Serilog.Log.Logger);
        Assert.Null(result.Message);
        Assert.Equal(3u, service.Config.Start);
        Assert.True(service.IsActive);
        Assert.Contains("--wf-tcp=80", service.Config.Image);
        Assert.DoesNotContain("previous-option", service.Config.Image);
        Assert.False(service.Values.ContainsKey("VPNRouterMigrationV1"));
    }

    [Fact]
    public async Task LaterForeignDriverBlocksEveryWriteAndAcquisitionIncludingPreviouslySavedChoice()
    {
        var service = Old("general");
        string[] choice = ["2", "1", "general", "saved fingerprint"];
        service.Values["VPNRouterMigrationV1"] = choice;
        var driver = new FakeRegistration(new(Path.Combine(_paths.LegacyBin, "WinDivert64.sys"), 1, 2)) { IsActive = true };
        _services["WinDivert"] = driver;
        WriteProtectedDriver("WinDivert64.sys");
        var foreign = new FakeRegistration(new("other-edition.sys", 1, 3)) { IsActive = true };
        _services["WinDivert15"] = foreign;
        Task<ZapretLegacyServices.Result> Attempt() => Task.FromResult(ZapretLegacyServices.Migrate(_paths, (name, writable) =>
        {
            Assert.False(writable);
            return Open(name, writable);
        }, () => throw new InvalidOperationException("package lookup during conflict")));
        var result = await ZapretLegacyServices.RepairAsync(Attempt,
            () => throw new InvalidOperationException("acquisition during conflict"), Serilog.Log.Logger);
        Assert.False(result.SafeForReboot);
        Assert.False(result.NeedsPackage);
        Assert.Same(choice, service.Values["VPNRouterMigrationV1"]);
        foreach (var registration in new[] { service, driver, foreign })
        {
            Assert.True(registration.IsActive);
            Assert.Equal(0, registration.Changes);
        }
    }

    [Fact]
    public void ConflictingProcessBlocksMigrationBeforeAnyServiceMutation()
    {
        var old = Old("general");
        var result = ZapretLegacyServices.Migrate(_paths, Open, () => _catalogue, processConflict: _ => true);
        Assert.False(result.SafeForReboot);
        Assert.False(result.NeedsPackage);
        Assert.Equal(0, old.Changes);
        Assert.Equal(2u, old.Config.Start);
        Assert.True(old.IsActive);
        Assert.False(old.Values.ContainsKey("VPNRouterMigrationV1"));
    }

    [Fact]
    public void CompetingProtectedHelperKeepsLegacyServiceParkedUntilRetry()
    {
        var old = Old("general");
        _catalogue = [new("general", () => ["--wf-tcp=443"])];

        var blocked = ZapretLegacyServices.Migrate(_paths, Open, () => _catalogue, helperRunning: () => true);

        Assert.False(blocked.SafeForReboot);
        Assert.Contains("conflict", blocked.Message);
        Assert.Equal(4u, old.Config.Start);
        Assert.False(old.IsActive);
        Assert.True(old.Values.ContainsKey("VPNRouterMigrationV1"));

        Assert.Null(Migrate().Message);
        Assert.Equal(2u, old.Config.Start);
        Assert.True(old.IsActive);
        Assert.False(old.Values.ContainsKey("VPNRouterMigrationV1"));
    }

    [Fact]
    public void AcceptedStartThatDoesNotReachRunningRetainsTheMigrationChoice()
    {
        int checks = 0;
        var image = $"\"{Path.Combine(_paths.LegacyBin, "winws.exe")}\" --wf-tcp=80";
        var service = new FakeRegistration(new(image, 0x10, 2))
        {
            IsActive = true,
            ConfirmRunning = () => ++checks > 1,
        };
        service.Values["zapret-discord-youtube"] = "general";
        _services["zapret"] = service;
        _catalogue = [new("general", () => ["--wf-tcp=443"])];

        var failed = Migrate();

        Assert.False(failed.SafeForReboot);
        Assert.False(service.IsActive);
        Assert.True(service.Values.ContainsKey("VPNRouterMigrationV1"));
        Assert.Null(Migrate().Message);
        Assert.True(service.IsActive);
        Assert.False(service.Values.ContainsKey("VPNRouterMigrationV1"));
    }

    [Fact]
    public void RedirectsOnlyTheVerifiedLegacyDriverWithoutUnloadingIt()
    {
        var driver = new FakeRegistration(new(@"\??\" + Path.Combine(_paths.LegacyBin, "WinDivert64.sys"), 1, 4))
            { IsActive = true, OnStop = () => throw new InvalidOperationException("Shared driver must stay loaded") };
        driver.Values["VPNRouterPreUpgradeState"] = 18;
        _services["WinDivert"] = driver;
        WriteProtectedDriver("WinDivert64.sys");
        Assert.Null(Migrate().Message);
        Assert.Equal(Path.Combine(_paths.ProtectedBin, "WinDivert64.sys"), driver.Config.Image);
        Assert.Equal(3u, driver.Config.Start);
        Assert.True(driver.IsActive);
        Assert.False(driver.Values.ContainsKey("VPNRouterPreUpgradeState"));
        Assert.Null(Migrate().Message);
        Assert.Equal(1, driver.Changes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrEmptyDriverImagePreservesRegistrationUntilRepairAcquiresIt(bool emptyFile)
    {
        const string image = "WinDivert64.sys";
        const string snapshot = "VPNRouterPreUpgradeState";
        var original = new ServiceConfig(Path.Combine(_paths.LegacyBin, image), 1, 4);
        var driver = new FakeRegistration(original) { IsActive = true };
        driver.Values[snapshot] = 18;
        _services["WinDivert"] = driver;
        if (emptyFile) WriteProtectedDriver(image, "");

        var pending = Migrate();
        Assert.True(pending.SafeForReboot);
        Assert.True(pending.NeedsPackage);
        Assert.Contains(image, pending.Message);
        int downloads = 0;
        var repaired = await ZapretLegacyServices.RepairAsync(() => Task.FromResult(Migrate()), () =>
        {
            downloads++;
            Assert.Equal(0, driver.Changes);
            Assert.Equal(original, driver.Config);
            Assert.Equal(18, driver.Values[snapshot]);
            Assert.True(driver.IsActive);
            WriteProtectedDriver(image);
            return Task.CompletedTask;
        }, Serilog.Log.Logger);
        Assert.Equal(1, downloads);
        Assert.Null(repaired.Message);
        Assert.Equal(new ServiceConfig(Path.Combine(_paths.ProtectedBin, image), 1, 3), driver.Config);
        Assert.False(driver.Values.ContainsKey(snapshot));
        Assert.True(driver.IsActive);
    }

    [Fact]
    public void MissingDriverThatStillLoadsAtBootDoesNotReportRebootSafe()
    {
        var original = new ServiceConfig(Path.Combine(_paths.LegacyBin, "WinDivert64.sys"), 1, 2);
        var driver = new FakeRegistration(original) { IsActive = true };
        _services["WinDivert"] = driver;

        var result = Migrate();
        Assert.False(result.SafeForReboot);
        Assert.True(result.NeedsPackage);
        Assert.Equal(original, driver.Config);
        Assert.Equal(0, driver.Changes);
        Assert.True(driver.IsActive);
    }

    [Fact]
    public async Task DriverAbsentFromTheOfficialPackageRemainsPendingWithoutDownloading()
    {
        const string image = "WinDivert32.sys";
        const string snapshot = "VPNRouterPreUpgradeState";
        var original = new ServiceConfig(Path.Combine(_paths.LegacyBin, image), 1, 4);
        var driver = new FakeRegistration(original) { IsActive = true };
        driver.Values[snapshot] = 4;
        _services["WinDivert14"] = driver;
        WriteProtectedDriver("WinDivert64.sys");
        int downloads = 0;
        var result = await ZapretLegacyServices.RepairAsync(() => Task.FromResult(Migrate()), () =>
        {
            downloads++;
            return Task.CompletedTask;
        }, Serilog.Log.Logger);
        Assert.True(result.SafeForReboot);
        Assert.False(result.NeedsPackage);
        Assert.Contains("official Zapret package does not supply WinDivert32.sys", result.Message);
        Assert.Equal(0, downloads);
        Assert.Equal(0, driver.Changes);
        Assert.Equal(original, driver.Config);
        Assert.Equal(4, driver.Values[snapshot]);
        Assert.True(driver.IsActive);

        WriteProtectedDriver(image);
        Assert.Null(Migrate().Message);
        Assert.Equal(new ServiceConfig(Path.Combine(_paths.ProtectedBin, image), 1, 4), driver.Config);
        Assert.False(driver.Values.ContainsKey(snapshot));
        Assert.True(driver.IsActive);
    }

    [Fact]
    public void MatchingServiceNameInAnotherEditionOrWrongServiceTypeDoesNotAuthorizeRemoval()
    {
        var exe = Path.Combine(_paths.ProtectedBin, "winws.exe");
        foreach (var invalid in new[] { new ServiceConfig("\"" + exe + "\"", 1, 2),
                     new("\"" + exe + ".old\"", 16, 2), new("\"other-edition/bin/winws.exe\"", 16, 2), new("", 16, 2) })
        {
            var foreign = new FakeRegistration(invalid) { IsActive = true, OnDelete = () => throw new Exception("foreign delete") };
            _services["zapret"] = foreign;
            Assert.Equal(CleanupOutcome.Skipped, _paths.Remove("zapret", Open, false).Outcome);
            Assert.True(foreign.IsActive);
        }
    }
}
