using VPNRouter.Core.Services;

namespace VPNRouter.Tests;

public sealed class WindowsConsentOwnerTests
{
    [Fact]
    public void SessionLookupFailureAfterLoadingConsentVetoesEverySubsequentOperation()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var available = true;
            var store = new ConnectionReportConsent(() => available ? root.FullName : throw new IOException());
            Assert.True(store.Write(true));
            var before = store.ReadGrant();
            Assert.NotNull(before);
            available = false;
            Assert.False(store.Read());
            Assert.False(store.Write(true));
            Assert.False(store.Write(false));
            available = true;
            Assert.Equal(before, store.ReadGrant());
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(@"PC\Admin", "PC", "User")]
    [InlineData(@"DOMAIN\User", "PC", "User")]
    [InlineData(null, "PC", "User")]
    [InlineData(@"PC\User", null, "User")]
    [InlineData(@"PC\User", "PC", "")]
    public void ForeignOrUnknownSessionCannotReadChangeOrResetEitherGrant(
        string? account, string? domain, string? user)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var profileReads = 0;
            string? Resolve() => WindowsConsentOwner.ResolveDirectory(account, domain, user, () =>
            {
                profileReads++;
                return root.FullName;
            });
            var own = WindowsConsentOwner.ResolveDirectory(@"pc\USER", "PC", "User", () => root.FullName);
            Assert.NotNull(own);
            var manual = new ConnectionReportConsent(own);
            var background = new BackgroundProbeConsent(own);
            Assert.True(manual.Write(true));
            Assert.True(background.Write(true));
            var before = (manual.ReadGrant(), background.ReadGrant());
            Assert.NotNull(before.Item1);
            Assert.NotNull(before.Item2);

            foreach (var store in new DesktopConsentMarker[] { new ConnectionReportConsent(Resolve), new BackgroundProbeConsent(Resolve) })
            {
                Assert.False(store.Read());
                Assert.False(store.Write(true));
                Assert.False(store.Write(false));
            }
            Assert.Equal(0, profileReads);
            Assert.Equal(before, (manual.ReadGrant(), background.ReadGrant()));
        }
        finally { root.Delete(recursive: true); }
    }
}
