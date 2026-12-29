#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using VPNRouter.App.Services;
using VPNRouter.App.ViewModels;
using VPNRouter.Core;
using VPNRouter.Core.Models;
using VPNRouter.Core.Platform.macOS;
using VPNRouter.Core.Services;
using VPNRouter.Core.Services.Diagnostics;
using VPNRouter.Core.Yaml;
using Xunit;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace VPNRouter.Tests;

public sealed class DesktopPerformanceCycle3Tests
{
    [Fact]
    public void SettingsLoader_StreamingValidation_MatchesEdgeCasesAndLargeFiles()
    {
        // Comment-only YAML has zero documents and falls back to defaults without throwing.
        var commentOnly = SettingsLoader.Parse("# only a comment\n");
        Assert.NotNull(commentOnly);
        Assert.Equal(AppSettings.CurrentSchemaVersion, commentOnly.SchemaVersion);

        // Non-mapping roots must fail with InvalidDataException.
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("---\n...\n"));
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("- item1\n- item2\n"));
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("just a scalar\n"));

        // Mappings with no recognized root key must fail with InvalidDataException.
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("{}\n"));
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("alien:\n  nested: 1\n"));
        // Complex root key fails deserialization (or validation if alone) cleanly.
        Assert.ThrowsAny<Exception>(() => SettingsLoader.Parse("[a, b]: 1\n"));
        Assert.ThrowsAny<Exception>(() => SettingsLoader.Parse("[a, b]: 1\napp:\n  theme: dark\n"));

        // Duplicate keys at root or nested inside ignored sections must fail.
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("app:\n  theme: dark\napp:\n  theme: light\n"));
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("app:\n  theme: dark\nunknown:\n  k: 1\n  k: 2\n"));

        // Undefined alias inside an ignored section must fail; defined anchor/alias must succeed.
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("app:\n  theme: dark\nunknown: *missing\n"));
        var withAlias = SettingsLoader.Parse("app:\n  theme: &t dark\n  ui_mode: *t\n");
        Assert.Equal("dark", withAlias.App.Theme);
        Assert.Equal("dark", withAlias.App.UiMode);

        // Trailing syntax error or extra document after first document fails cleanly.
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("app:\n  theme: dark\n...\n---\n[broken\n"));

        // Alias as mapping key (duplicate key and root key), complex keys, and premature type errors
        // must match the baseline YamlStream DOM path identically.
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("app:\n  &k theme: dark\n  *k: light\n"));
        Assert.Throws<InvalidDataException>(() => SettingsLoader.ReadValidatedSettingsWithDom("app:\n  &k theme: dark\n  *k: light\n"));

        foreach (var tricky in new[]
        {
            "other: &k app\n*k:\n  theme: dark\n",
            "[a, b]: 1\n",
            "[a, b]: 1\napp:\n  theme: dark\n",
            "alien:\n  port: notanint\n",
            "vless:\n  port: notanint\napp:\n  theme: dark\napp:\n  theme: light\n",
            "vless:\n  port: notanint\n",
        })
        {
            Exception? domEx = null;
            AppSettings? domRes = null;
            try { domRes = SettingsLoader.ReadValidatedSettingsWithDom(tricky); }
            catch (Exception ex) { domEx = ex; }

            Exception? fastEx = null;
            AppSettings? fastRes = null;
            try { fastRes = SettingsLoader.ReadValidatedSettings(tricky); }
            catch (Exception ex) { fastEx = ex; }

            Assert.Equal(domEx?.GetType(), fastEx?.GetType());
            if (domEx == null)
            {
                Assert.NotNull(domRes);
                Assert.NotNull(fastRes);
                Assert.Equal(SettingsLoader.Serialize(domRes!), SettingsLoader.Serialize(fastRes!));
            }
        }

        // Structural/duplicate errors must NOT be masked by a premature YamlException on an earlier bad type.
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("alien:\n  port: notanint\n"));
        Assert.Throws<InvalidDataException>(() => SettingsLoader.Parse("vless:\n  port: notanint\napp:\n  theme: dark\napp:\n  theme: light\n"));
        Assert.Throws<YamlException>(() => SettingsLoader.Parse("vless:\n  port: notanint\n"));

        // Large document exceeding the old 65,536-event replay buffer parses cleanly in one pass.
        var large = new AppSettings();
        var sub = new SubscriptionEntry { Id = "big", Name = "Big", Url = "https://example.invalid/big" };
        for (int i = 0; i < 650; i++)
        {
            sub.Servers.Add(new VlessServerEntry
            {
                Name = $"Node-{i:D4}",
                Server = $"198.51.{(i / 250) % 255}.{(i % 250) + 1}",
                Port = 443 + (i % 10),
                Uuid = $"00000000-0000-4000-8000-{i + 1:D12}"
            });
        }
        large.App.Subscriptions.Add(sub);
        var yaml = SettingsLoader.Serialize(large);
        var parsed = SettingsLoader.Parse(yaml);
        Assert.Equal(650, parsed.App.Subscriptions[0].Servers.Count);
        Assert.Equal("Node-0649", parsed.App.Subscriptions[0].Servers[649].Name);
    }

    [Fact]
    public void SettingsCloner_MatchesYamlRoundTrip_ForEverySerializedProperty()
    {
        var original = BuildFullyPopulatedSettings();
        original.Tun.AutoDetectedExcludeAddress.Add("10.99.0.0/16"); // [YamlIgnore]
        original.Vless.Servers[0].PinForRepair(); // private transient field
        original.ProjectedSubscriptionCaches = [("https://example.invalid/sub", DateTimeOffset.UnixEpoch)];

        // Guard against future model properties added without updating SettingsCloner:
        // verify our fixture actually sets every non-ignored writable property on every YamlStaticContext type
        // to a non-default value so any missing clone assignment fails the YAML equality check below.
        var serializableTypes = typeof(YamlStaticContext).CustomAttributes
            .Where(a => a.AttributeType == typeof(YamlSerializableAttribute))
            .Select(a => (Type)a.ConstructorArguments[0].Value!)
            .ToHashSet();

        var visitedTypes = new HashSet<Type>();
        var unpopulated = new List<string>();
        CollectPopulatedTypes(original, serializableTypes, visitedTypes, unpopulated);

        Assert.Equal(serializableTypes.Count, visitedTypes.Count);
        Assert.Empty(unpopulated);

        var cloned = SettingsLoader.Copy(original);
        Assert.Equal(SettingsLoader.Serialize(original), SettingsLoader.Serialize(cloned));

        // Transient / [YamlIgnore] state matches YAML round-trip semantics.
        Assert.Empty(cloned.Tun.AutoDetectedExcludeAddress);
        Assert.False(cloned.Vless.Servers[0].RequiresSingleOutbound());
        Assert.Same(original.ProjectedSubscriptionCaches, cloned.ProjectedSubscriptionCaches);

        // Deep isolation: mutating the clone never mutates the original.
        cloned.App.RoutingAppsInclude.Add("mutated.exe");
        cloned.CustomGroupApps["Gaming"].Add("mutated2.exe");
        cloned.Vless.Servers[0].Transport.Headers["X-Mutated"] = "1";
        cloned.App.Subscriptions[0].Servers[0].Name = "Changed";
        cloned.App.Subscriptions[0].Servers[0].Awg!.Address.Add("10.0.0.9/32");

        Assert.DoesNotContain("mutated.exe", original.App.RoutingAppsInclude);
        Assert.DoesNotContain("mutated2.exe", original.CustomGroupApps["Gaming"]);
        Assert.False(original.Vless.Servers[0].Transport.Headers.ContainsKey("X-Mutated"));
        Assert.NotEqual("Changed", original.App.Subscriptions[0].Servers[0].Name);
        Assert.DoesNotContain("10.0.0.9/32", original.App.Subscriptions[0].Servers[0].Awg!.Address);
    }

    private static AppSettings BuildFullyPopulatedSettings()
    {
        var fullServer = new VlessServerEntry
        {
            Name = "Primary",
            UseAsSingleOutbound = true,
            Protocol = "hysteria2",
            Dnstt = new DnsttProfile { Domain = "t.example.invalid", NoiseKey = "nk", SshHostKey = "hk", SshPrivateKey = "pk" },
            TurnRelay = new TurnRelayConfig
            {
                Provider = "custom-prov",
                ServerType = "relay",
                TurnServer = "198.51.100.1:3478",
                TurnUsername = "u",
                TurnPassword = "p",
                Password = "pw",
                ServerFingerprint = new string('a', 64),
                Connections = 4,
                Mode = "dtls",
                Udp = false,
            },
            TrustTunnel = new TrustTunnelProfile { Quic = true, Udp = false, CertificatePublicKeySha256 = "spki1" },
            Mieru = new MieruProfile { Transport = "udp", Multiplexing = "high", HandshakeMode = "no_wait" },
            DnsttRefreshBinding = "rb1",
            DnsttOriginalBinding = "ob1",
            Server = "198.51.100.2",
            DirectIpv6 = "2001:db8::2",
            Port = 8443,
            Uuid = "11111111-2222-3333-4444-555555555555",
            Flow = "xtls-rprx-vision",
            PacketEncoding = "xudp",
            VmessSecurity = "chacha20-poly1305",
            AlterId = 1,
            Security = "tls",
            Reality = new VlessRealityConfig { Enabled = false, ServerName = "sni.invalid", Fingerprint = "chrome", PublicKey = "pub", ShortId = "abcd" },
            Tls = new VlessTlsConfig { Enabled = true, ServerName = "tls.invalid", Insecure = true, Fingerprint = "safari", Alpn = "h2" },
            Transport = new VlessTransportConfig
            {
                Type = "ws",
                Path = "/ws",
                Headers = new Dictionary<string, string> { ["Host"] = "h.invalid" },
                MaxEarlyData = 2048,
                EarlyDataHeaderName = "Sec-WebSocket-Protocol",
                Mode = "gun",
                Host = "host.invalid",
                XPaddingBytes = "100-200",
                NoGrpcHeader = true,
            },
            Username = "user",
            Password = "secret",
            Method = "aes-256-gcm",
            CongestionControl = "cubic",
            UdpRelayMode = "quic",
            ObfsType = "salamander",
            ObfsPassword = "obfs",
            HysteriaUpMbps = 50,
            HysteriaDownMbps = 100,
            HysteriaPortRanges = "20000-30000",
            HysteriaSpkiSha256 = "spki2",
            Awg = new AwgConfig
            {
                PrivateKey = "priv",
                Address = ["10.7.0.2/32"],
                PeerPublicKey = "peer",
                PresharedKey = "psk",
                Keepalive = 25,
                Jc = 4, Jmin = 10, Jmax = 50, S1 = 1, S2 = 2, S3 = 3, S4 = 4,
                H1 = "11", H2 = "12", H3 = "13", H4 = "14",
                I1 = "a", I2 = "b", I3 = "c", I4 = "d", I5 = "e",
                HeaderProtectionKey = "hpk",
                ContentPaddingAddition = "cpa",
                RandomTrailers = true,
                DisableCookies = true,
                RandomTrailersExplicitFalse = true,
                DisableCookiesExplicitFalse = true,
            },
            Plugin = "v2ray-plugin",
            PluginOpts = "tls",
            ShadowsocksUotVersion = 2,
            PairGroup = "pair1",
            OutboundId = "out1",
            DetourVia = "hop1",
            NaiveQuic = true,
            DnsDomain = "d.invalid",
            DnsResolvers = ["1.1.1.1"],
            DnsUseSystemResolver = true,
            DnsAuthoritative = ["ns.invalid"],
            DnsLeafCertPem = "cert",
            DnsLeafFingerprint = "fp",
        };

        var plainServer = new VlessServerEntry { Name = "Manual", Server = "198.51.100.9", Port = 443, Uuid = "22222222-2222-3333-4444-555555555555" };
        var subServer = SettingsCloner.Clone(new AppSettings { Vless = new VlessConfig { Servers = [fullServer] } }).Vless.Servers[0];

        return new AppSettings
        {
            SchemaVersion = 7,
            ActiveProfile = "Custom",
            ProfileSources = [new ProfileSource { Type = "remote", Url = "https://example.invalid/p.json", Path = "/tmp/p.json", UpdateInterval = 1800 }],
            CustomApps = ["app1.exe"],
            CategoryScannerCopies = ["copy1.exe"],
            CatalogFallback = [new CatalogGroupFallback { Name = "Cat", Processes = ["p.exe"], BlockOnVpnFail = true }],
            CustomGroupApps = new Dictionary<string, List<string>> { ["Gaming"] = ["game.exe"] },
            CustomCategories = [new CustomCategory { Name = "MyCat", Apps = ["x.exe"], Enabled = false }],
            ExcludedApps = ["excl.exe"],
            App = new AppConfig
            {
                LogLevel = "debug",
                LogFile = "/tmp/log.txt",
                RoutingMode = "full",
                ConnectionIntent = ConnectionIntent.Gaming,
                RoutingAppsMode = "exclude",
                RoutingAppsInclude = ["a.exe"],
                RoutingAppsIncludeInitialized = true,
                RoutingAppsExclude = ["b.exe"],
                Theme = "dark",
                Language = "ru",
                UiMode = "simple",
                ConfigMode = "subscribe",
                SimpleServerLink = "vless://x",
                SimpleServerLinkRow = "row1",
                CustomConfig = "/tmp/c.json",
                CustomConfigs = [new CustomConfigEntry { Name = "cc", Path = "/tmp/c.json", LegacyImport = true }],
                ActiveCustomConfig = "cc",
                SubscriptionUrl = "https://example.invalid/sub",
                SubscriptionServers = [fullServer],
                ActiveSubscriptionServer = "Primary",
                ActiveSubscriptionId = "sub1",
                ActiveSubscriptionRow = "row2",
                ActiveSubscriptionSuggested = true,
                SubscriptionPreference = new SubscriptionServerPreference { CategoryName = "Daily", Automatic = true, FeedId = "sub1", RowKey = "rk" },
                Subscriptions =
                [
                    new SubscriptionEntry
                    {
                        Id = "sub1",
                        Name = "Feed",
                        Url = "https://example.invalid/feed",
                        Enabled = false,
                        LastRefreshedAt = new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero),
                        LastServerCount = 1,
                        CacheRejected = true,
                        Servers = [subServer],
                        UserInfo = "upload=1; download=2",
                    }
                ],
                BypassRussianTraffic = false,
                CustomDirectRules = [new CustomDirectRule { Type = "ip_cidr", Value = "10.0.0.0/8", Comment = "lan", Enabled = false }],
                CustomRules = [new CustomRule { Action = "block", Type = "domain", Value = "bad.invalid", Comment = "c", Enabled = false }],
                CustomRulesPriority = "custom_first",
                ForceIpv4Only = false,
                BlockQuicOnTcpProxy = false,
                StrictMode = true,
                SuperStrictMode = true,
                FreeConfigSecurityWarningAcked = true,
                UserFreeSources = [new UserFreeSource { Name = "src", Url = "https://example.invalid/free", Enabled = false, AddedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc) }],
                StrictDns = true,
                ResolveLanViaSystemDns = false,
                LanDnsSuffixes = ["corp.local"],
                BlockAds = true,
                ZapretEnabled = true,
                ZapretStrategy = "alt1",
                ZapretCustomArgs = "--dpi",
                Zapret2Enabled = true,
                Zapret2Strategy = "alt2",
                Zapret2CustomArgs = "--dpi2",
                TgProxyEnabled = true,
                TgProxyPort = 2443,
                TgProxySecret = "dd00",
                AutostartVpn = true,
                AutostartZapret = true,
                AutostartTgProxy = true,
                AutostartUi = true,
                FlushDnsOnStart = false,
                DnsLeakLockdown = true,
                PlaceholderPruneCount = 3,
                PlaceholderPruneAtUtc_Str = "2026-12-29T00:00:00Z",
            },
            Vless = new VlessConfig
            {
                Server = "v.invalid",
                Port = 2053,
                Uuid = "33333333-2222-3333-4444-555555555555",
                Flow = "xtls-rprx-vision",
                Security = "tls",
                Reality = new VlessRealityConfig { Enabled = false, ServerName = "r.invalid", Fingerprint = "edge", PublicKey = "pk", ShortId = "12" },
                Tls = new VlessTlsConfig { Enabled = true, ServerName = "t.invalid", Insecure = true, Fingerprint = "qq", Alpn = "http/1.1" },
                Transport = new VlessTransportConfig { Type = "grpc", Path = "/g", Headers = new Dictionary<string, string> { ["A"] = "B" }, MaxEarlyData = 10, EarlyDataHeaderName = "E", Mode = "m", Host = "h", XPaddingBytes = "1", NoGrpcHeader = true },
                Servers = [plainServer],
                ActiveServer = "Manual",
                ActiveServerRow = "mrow",
                AutoSelectBestServer = true,
            },
            Tun = new TunSettings { InterfaceName = "TunX", Ipv4Address = "10.1.0.1/30", Ipv6Enabled = true, Mtu = 1380, AutoRoute = false, StrictRoute = true, RouteExcludeAddress = ["192.168.0.0/16"] },
            Dns = new DnsSettings { Strategy = "prefer_ipv4", VpnDns = "https://1.1.1.1/dns-query", LocalDns = "192.168.1.1" },
            SingBox = new SingBoxSettings { ExecutablePath = "/opt/sb", AutoDownload = false, DownloadUrl = "https://example.invalid/sb", ClashApi = "127.0.0.1:9099", ClashApiSecret = "sec" },
            Monitoring = new MonitoringSettings { HealthCheckInterval = 15, RestartOnFailure = false, MaxRestartAttempts = 9, ProcessScanInterval = 30 },
            Update = new UpdateSettings { GitHubRepo = "Owner/Repo", AutoCheck = false, Channel = "experimental" },
        };
    }

    private static void CollectPopulatedTypes(
        object? obj,
        HashSet<Type> serializableTypes,
        HashSet<Type> visited,
        List<string> unpopulated)
    {
        if (obj is null) return;
        var type = obj.GetType();
        if (serializableTypes.Contains(type) && visited.Add(type))
        {
            var freshDefault = Activator.CreateInstance(type)!;
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!prop.CanRead || !prop.CanWrite) continue;
                if (prop.GetCustomAttribute<YamlIgnoreAttribute>() != null) continue;

                var val = prop.GetValue(obj);
                var def = prop.GetValue(freshDefault);
                if (val is ICollection col)
                {
                    if (col.Count == 0)
                        unpopulated.Add($"{type.Name}.{prop.Name} (empty collection)");
                }
                else if (Equals(val, def))
                {
                    unpopulated.Add($"{type.Name}.{prop.Name} (still default)");
                }
            }
        }

        if (obj is string) return;
        if (obj is IDictionary dict)
        {
            foreach (DictionaryEntry e in dict)
                CollectPopulatedTypes(e.Value, serializableTypes, visited, unpopulated);
            return;
        }
        if (obj is IEnumerable seq)
        {
            foreach (var item in seq)
                CollectPopulatedTypes(item, serializableTypes, visited, unpopulated);
            return;
        }

        if (!serializableTypes.Contains(type)) return;
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.CanRead || !prop.CanWrite) continue;
            if (prop.GetCustomAttribute<YamlIgnoreAttribute>() != null) continue;
            CollectPopulatedTypes(prop.GetValue(obj), serializableTypes, visited, unpopulated);
        }
    }

    [Theory]
    [InlineData("INFO[0012] [1042 15ms] outbound/vless[proxy]: outbound connection to 1.1.1.1:443")]
    [InlineData("WARN[0012] [abc] [99 200ms] inbound/tun[tun-in]: process connection using outbound/hy2[fast_1]: i/o timeout")]
    [InlineData("INFO[0012] [123] [456 10ms] outbound/[] outbound/vless[ok]: outbound connection to example.com:443")]
    [InlineData("INFO[0012] [123   ] outbound/vless[] outbound/trojan[node-2]: outbound connection to 8.8.8.8:53")]
    [InlineData("INFO[0012] [123 ] outbound/a!b[bad] outbound/vless[good]: outbound connection to 8.8.8.8:53")]
    [InlineData("INFO[0012] [123 [456 12ms] outbound/vless[tag]: outbound connection to 1.1.1.1:443")]
    [InlineData("INFO[0012] [123 456 outbound/vless[unclosed: outbound connection to 1.1.1.1:443")]
    public void ConnectionHealthClassifier_SpanExtractors_MatchReferenceRegexes(string payload)
    {
        var refConn = Regex.Match(payload, @"\[(\d+)\s+([^\]]+)\]");
        var refOutbound = Regex.Match(payload, @"outbound/[A-Za-z0-9_-]+\[([^\]]+)\]");

        var ev = ConnectionHealthClassifier.Classify(payload);
        Assert.NotNull(ev);
        Assert.Equal(refConn.Success ? refConn.Groups[1].Value : null, ev!.ConnId);
        Assert.Equal(refConn.Success ? refConn.Groups[2].Value : null, ev.DurationRaw);
        Assert.Equal(refOutbound.Success ? refOutbound.Groups[1].Value : null, ev.OutboundTag);
    }

    [Fact]
    public void GeneratedRegexRedactors_PreserveSecurityBehavior()
    {
        var raw = "connect vless://12345678-1234-1234-1234-1234567890ab@198.51.100.1:443?token=abc " +
                  "https://user:pass@sub.invalid/secret?api_key=xyz " +
                  "password=\"my \\\"quoted\\\" pass\" token=bareSecret123 " +
                  "key=" + new string('A', 44);

        var redacted = DiagnosticsRedactor.RedactLogText(raw + "\r\n\r\nsecond line");
        Assert.DoesNotContain("12345678-1234-1234-1234-1234567890ab", redacted);
        Assert.DoesNotContain("user:pass", redacted);
        Assert.DoesNotContain("bareSecret123", redacted);
        Assert.DoesNotContain("quoted", redacted);
        Assert.DoesNotContain(new string('A', 44), redacted);
        Assert.Contains("vless://[redacted]", redacted);
        Assert.Contains("second line", redacted);

        Assert.Equal(
            SingBoxRuntimePolicy.PackagedExecutablePath,
            CrashReporter.ScrubSecrets(SingBoxRuntimePolicy.PackagedExecutablePath));

        // CrashReporter must not defer regex compilation into Lazy<Regex> (OOM crash-reporting hazard).
        var crashLazyRegexFields = typeof(CrashReporter)
            .GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
            .Where(f => f.FieldType == typeof(Lazy<Regex>))
            .ToList();
        Assert.Empty(crashLazyRegexFields);

        var macPolicy = MacPrivilegePolicy.Render("alice_1");
        Assert.True(MacPrivilegePolicy.IsManagedPolicy(macPolicy));
        Assert.Throws<ArgumentException>(() => MacPrivilegePolicy.ValidateUserName("bad user!"));
    }

    [Fact]
    public void WindowsProcessSnapshot_NameMatchingIdentityVerificationAndScanner_HandleEdgeCases()
    {
        // MatchesProcessName matches .NET Process.GetProcessesByName semantics (strips one trailing .exe from exeFile only).
        Assert.True(WindowsProcessSnapshot.MatchesProcessName("winws.exe", "winws"));
        Assert.True(WindowsProcessSnapshot.MatchesProcessName("WINWS.EXE", "winws"));
        Assert.False(WindowsProcessSnapshot.MatchesProcessName("winws.exe", "winws.exe"));
        Assert.True(WindowsProcessSnapshot.MatchesProcessName("winws.exe.exe", "winws.exe"));
        Assert.True(WindowsProcessSnapshot.MatchesProcessName("VPNRouter.GUI.exe", "VPNRouter.GUI"));
        Assert.True(WindowsProcessSnapshot.MatchesProcessName("System", "System"));
        Assert.False(WindowsProcessSnapshot.MatchesProcessName("winws2.exe", "winws"));
        Assert.False(WindowsProcessSnapshot.MatchesProcessName("", "winws"));

        // NormalizeToExeName matches .NET Process.ProcessName + ".exe" (preserving stem case, lowercase .exe).
        Assert.Equal("Game.exe", WindowsProcessSnapshot.NormalizeToExeName("Game.EXE"));
        Assert.Equal("Discord.exe", WindowsProcessSnapshot.NormalizeToExeName("Discord.exe"));
        Assert.Equal("myproc.exe", WindowsProcessSnapshot.NormalizeToExeName("myproc"));

        // Live-process identity verification: alive+match, exited, PID reuse, protected live, recycled-to-protected, unverified.
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive,
            WindowsProcessSnapshot.VerifyProcessIdentity(() => false, () => "winws", "winws"));
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone,
            WindowsProcessSnapshot.VerifyProcessIdentity(() => true, () => "winws", "winws"));
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone,
            WindowsProcessSnapshot.VerifyProcessIdentity(() => false, () => "chrome", "winws"));
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive,
            WindowsProcessSnapshot.VerifyProcessIdentity(() => throw new Win32Exception(5), () => "winws", "winws"));
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone,
            WindowsProcessSnapshot.VerifyProcessIdentity(() => throw new Win32Exception(5), () => "svchost", "winws"));
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified,
            WindowsProcessSnapshot.VerifyProcessIdentity(() => throw new Win32Exception(5), () => throw new Win32Exception(5), "winws"));

        // ProcessQuery candidate evaluation skips recycled PIDs, finds later real match, and flags unverified candidates.
        var snapEntries = new List<WindowsProcessSnapshot.Entry>
        {
            new(0, 0, "[System Process]"),
            new(101, 4, "winws.exe"),
            new(102, 4, "winws.exe"),
        };
        var evalRecycledThenReal = ProcessQuery.EvaluateSnapshotCandidates("winws", null, snapEntries, (pid, _) =>
            pid == 101 ? WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone
                       : WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive);
        Assert.True(evalRecycledThenReal.Matched);
        Assert.Equal(102, evalRecycledThenReal.MatchedPid);
        Assert.False(evalRecycledThenReal.SawUnverified);

        var evalExcludedAndUnverified = ProcessQuery.EvaluateSnapshotCandidates("winws", excludedPid: 101, snapEntries, (_, _) =>
            WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified);
        Assert.False(evalExcludedAndUnverified.Matched);
        Assert.True(evalExcludedAndUnverified.SawUnverified);

        // Include multi-level children, PID 0 skip (both as entry and as root), and a simulated PID-reuse cycle (30 -> 20 -> 30).
        var entries = new List<WindowsProcessSnapshot.Entry>
        {
            new(0, 0, "[System Process]"),
            new(5, 0, "SystemRootChild.exe"),
            new(10, 1, "Discord.exe"),
            new(20, 10, "DiscordHelper.exe"),
            new(30, 20, "GPUProcess.exe"),
            new(20, 30, "DiscordHelper.exe"), // cycle edge
            new(40, 1, "Other.exe"),
        };

        var descendants = WindowsProcessSnapshot.CollectDescendantNames([0, 10], entries).ToList();
        Assert.Contains("DiscordHelper.exe", descendants);
        Assert.Contains("GPUProcess.exe", descendants);
        Assert.DoesNotContain("SystemRootChild.exe", descendants);
        Assert.DoesNotContain("Other.exe", descendants);
        Assert.DoesNotContain("Discord.exe", descendants);

        // ProcessScanner snapshot path: uppercase Game.EXE under Game*.exe must still match direct bypass "Game.exe",
        // and PID 0 "[System Process]" must never match "*.exe".
        var scanner = new ProcessScanner();
        var gameSnapshot = new List<WindowsProcessSnapshot.Entry>
        {
            new(0, 0, "[System Process]"),
            new(100, 4, "Game.EXE"),
            new(200, 100, "GameHelper.exe"),
            new(300, 0, "Unrelated.exe"),
        };
        var bypassProfile = new Profile
        {
            Name = "BypassGame",
            DirectProcessNames = new HashSet<string>(StringComparer.Ordinal) { "Game.exe" },
            Processes =
            [
                new ProcessRule { Name = "Launcher.exe", ScanPatterns = ["Game*.exe"], IncludeChildren = false }
            ]
        };
        var bypassResult = scanner.ScanForProfileFromSnapshot(bypassProfile, gameSnapshot);
        Assert.DoesNotContain("Game.exe", bypassResult.ProcessNames);
        Assert.DoesNotContain("Game.EXE", bypassResult.ProcessNames);
        Assert.Contains("GameHelper.exe", bypassResult.ProcessNames);

        var wildcardProfile = new Profile
        {
            Name = "Wildcard",
            Processes =
            [
                new ProcessRule { Name = "Game.exe", ScanPatterns = ["*.exe"], IncludeChildren = true }
            ]
        };
        var wildcardResult = scanner.ScanForProfileFromSnapshot(wildcardProfile, gameSnapshot);
        Assert.DoesNotContain("[System Process].exe", wildcardResult.ProcessNames);
        Assert.Contains("Game.exe", wildcardResult.ProcessNames);
        Assert.Contains("GameHelper.exe", wildcardResult.ProcessNames);

        if (OperatingSystem.IsWindows())
        {
            Assert.True(WindowsProcessSnapshot.TrySnapshotAll(out var live));
            Assert.Contains(live, e => e.Pid == Environment.ProcessId);

            // Held-handle minimal-privilege Win32 inspection against the real current process.
            var selfName = Process.GetCurrentProcess().ProcessName;
            var selfCheck = WindowsProcessSnapshot.InspectLiveProcess(Environment.ProcessId, selfName, out var selfPath);
            Assert.Equal(WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive, selfCheck);
            Assert.False(string.IsNullOrWhiteSpace(selfPath));
            Assert.True(WindowsProcessSnapshot.MatchesProcessName(
                WindowsProcessSnapshot.ExtractWindowsFileName(selfPath!), selfName));

            var wrongName = WindowsProcessSnapshot.InspectLiveProcess(Environment.ProcessId, "not-this-proc-xyz", out var wrongPath);
            Assert.Equal(WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone, wrongName);
            Assert.Null(wrongPath);

            var missingPid = WindowsProcessSnapshot.InspectLiveProcess(int.MaxValue - 4, selfName, out var missingPath);
            Assert.Equal(WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone, missingPid);
            Assert.Null(missingPath);

            _ = RuntimeStatusDetector.GetZapretStates();
        }
    }

    [Fact]
    public void WindowsProcessSnapshot_HeldHandleEvaluation_EliminatesToctouAndPreservesAccessDeniedFallback()
    {
        // ExtractWindowsFileName handles Windows backslashes, extended paths, forward slashes, and empty inputs.
        Assert.Equal("winws.exe", WindowsProcessSnapshot.ExtractWindowsFileName(@"C:\ProgramData\VPNRouter\zapret\bin\winws.exe"));
        Assert.Equal("winws2.exe", WindowsProcessSnapshot.ExtractWindowsFileName(@"\\?\C:\VeryLongPath\winws2.exe"));
        Assert.Equal("openvpn.exe", WindowsProcessSnapshot.ExtractWindowsFileName("/opt/openvpn/openvpn.exe"));
        Assert.Equal(string.Empty, WindowsProcessSnapshot.ExtractWindowsFileName(@"C:\dir\"));

        static bool AliveExit(int _, out uint code, out int err)
        {
            code = WindowsProcessSnapshot.StillActiveExitCode;
            err = 0;
            return true;
        }
        static bool ExitedZero(int _, out uint code, out int err)
        {
            code = 0;
            err = 0;
            return true;
        }
        static bool DeniedExit(int _, out uint code, out int err)
        {
            code = 0;
            err = WindowsProcessSnapshot.ErrorAccessDenied;
            return false;
        }
        static bool FailedImagePath(int _, out string? path)
        {
            path = null;
            return false;
        }

        // 1. OpenProcess failed with ERROR_INVALID_PARAMETER (87) -> process gone.
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone,
            WindowsProcessSnapshot.EvaluateHeldHandleProcess(
                handleOpened: false,
                openWin32Error: WindowsProcessSnapshot.ErrorInvalidParameter,
                expectedProcessName: "winws",
                state: 0,
                tryGetExitCode: AliveExit,
                tryQueryImagePath: FailedImagePath,
                out var path1));
        Assert.Null(path1);

        // 2. OpenProcess failed with ERROR_ACCESS_DENIED (5) -> conservative AccessDeniedUnverified.
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified,
            WindowsProcessSnapshot.EvaluateHeldHandleProcess(
                handleOpened: false,
                openWin32Error: WindowsProcessSnapshot.ErrorAccessDenied,
                expectedProcessName: "openvpn",
                state: 0,
                tryGetExitCode: AliveExit,
                tryQueryImagePath: FailedImagePath,
                out var path2));
        Assert.Null(path2);

        // 3. Process already exited before image query -> NotMatchingOrGone.
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone,
            WindowsProcessSnapshot.EvaluateHeldHandleProcess(
                handleOpened: true,
                openWin32Error: 0,
                expectedProcessName: "winws",
                state: 0,
                tryGetExitCode: ExitedZero,
                tryQueryImagePath: static (int _, out string? p) => { p = @"C:\winws.exe"; return true; },
                out var path3));
        Assert.Null(path3);

        // 4. Held handle matches alive process -> MatchedAlive with exact image path from the same handle.
        const string expectedWinws = @"C:\ProgramData\VPNRouter\zapret\bin\winws.exe";
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive,
            WindowsProcessSnapshot.EvaluateHeldHandleProcess(
                handleOpened: true,
                openWin32Error: 0,
                expectedProcessName: "winws",
                state: 0,
                tryGetExitCode: AliveExit,
                tryQueryImagePath: static (int _, out string? p) => { p = expectedWinws; return true; },
                out var path4));
        Assert.Equal(expectedWinws, path4);

        // 5. Recycled PID: handle opened a different executable -> NotMatchingOrGone, image path suppressed.
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone,
            WindowsProcessSnapshot.EvaluateHeldHandleProcess(
                handleOpened: true,
                openWin32Error: 0,
                expectedProcessName: "winws",
                state: 0,
                tryGetExitCode: AliveExit,
                tryQueryImagePath: static (int _, out string? p) => { p = @"C:\Windows\System32\notepad.exe"; return true; },
                out var path5));
        Assert.Null(path5);

        // 6. QueryFullProcessImageNameW failed while process is still alive -> AccessDeniedUnverified.
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified,
            WindowsProcessSnapshot.EvaluateHeldHandleProcess(
                handleOpened: true,
                openWin32Error: 0,
                expectedProcessName: "openvpn",
                state: 0,
                tryGetExitCode: AliveExit,
                tryQueryImagePath: FailedImagePath,
                out var path6));
        Assert.Null(path6);

        // 7. QueryFullProcessImageNameW failed because process exited concurrently -> NotMatchingOrGone.
        int exitCallsFail = 0;
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone,
            WindowsProcessSnapshot.EvaluateHeldHandleProcess(
                handleOpened: true,
                openWin32Error: 0,
                expectedProcessName: "openvpn",
                state: 0,
                tryGetExitCode: (int _, out uint code, out int err) =>
                {
                    err = 0;
                    code = ++exitCallsFail == 1 ? WindowsProcessSnapshot.StillActiveExitCode : 0u;
                    return true;
                },
                tryQueryImagePath: FailedImagePath,
                out var path7));
        Assert.Null(path7);

        // 8. Process exited right after matching image path -> NotMatchingOrGone, path suppressed.
        int exitCallsPost = 0;
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone,
            WindowsProcessSnapshot.EvaluateHeldHandleProcess(
                handleOpened: true,
                openWin32Error: 0,
                expectedProcessName: "winws",
                state: 0,
                tryGetExitCode: (int _, out uint code, out int err) =>
                {
                    err = 0;
                    code = ++exitCallsPost == 1 ? WindowsProcessSnapshot.StillActiveExitCode : 1u;
                    return true;
                },
                tryQueryImagePath: static (int _, out string? p) => { p = expectedWinws; return true; },
                out var path8));
        Assert.Null(path8);

        // 9. GetExitCodeProcess denied -> AccessDeniedUnverified.
        Assert.Equal(
            WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified,
            WindowsProcessSnapshot.EvaluateHeldHandleProcess(
                handleOpened: true,
                openWin32Error: 0,
                expectedProcessName: "winws",
                state: 0,
                tryGetExitCode: DeniedExit,
                tryQueryImagePath: FailedImagePath,
                out var path9));
        Assert.Null(path9);
    }

    [Fact]
    public void ZapretLegacyServices_And_ConflictingVpnDetector_HandleHeldPathsAccessDeniedAndDedup()
    {
        // ZapretLegacyServices: owned vs foreign vs recycled PID vs AccessDeniedUnverified fallback.
        var ownership = new ZapretServiceOwnership(
            LegacyBin: Path.Combine("root", "legacy"),
            ProtectedBin: Path.Combine("root", "protected"),
            ProtectedBinV2: Path.Combine("root", "protected2"));

        var ownedWinws = Path.Combine(ownership.ProtectedBin, "winws.exe");
        var ownedLegacy = Path.Combine(ownership.LegacyBin, "winws.exe");
        var ownedWinws2 = Path.Combine(ownership.ProtectedBinV2!, "winws2.exe");
        var foreignWinws = Path.Combine("other", "winws.exe");

        Assert.False(ZapretLegacyServices.IsForeignWinwsImagePath(ownedWinws, ownership));
        Assert.False(ZapretLegacyServices.IsForeignWinwsImagePath(ownedLegacy, ownership));
        Assert.False(ZapretLegacyServices.IsForeignWinwsImagePath(ownedWinws2, ownership));
        Assert.True(ZapretLegacyServices.IsForeignWinwsImagePath(foreignWinws, ownership));
        Assert.True(ZapretLegacyServices.IsForeignWinwsImagePath(null, ownership));

        // Owned + recycled PID -> false without invoking managed fallback.
        var zapretFallbackCalls = 0;
        var ownedAndRecycled = ZapretLegacyServices.HasForeignWinwsFromSnapshotMatches(
            [(10, "winws"), (11, "winws2"), (12, "winws")],
            ownership,
            (int pid, string _, out string? path) =>
            {
                if (pid == 10) { path = ownedWinws; return WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive; }
                if (pid == 11) { path = ownedWinws2; return WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive; }
                path = null;
                return WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone;
            },
            _ => { zapretFallbackCalls++; return true; });
        Assert.False(ownedAndRecycled);
        Assert.Equal(0, zapretFallbackCalls);

        // Foreign winws detected immediately from held-handle path.
        var foreignDetected = ZapretLegacyServices.HasForeignWinwsFromSnapshotMatches(
            [(20, "winws")],
            ownership,
            (int _, string _, out string? path) => { path = foreignWinws; return WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive; },
            _ => { zapretFallbackCalls++; return false; });
        Assert.True(foreignDetected);
        Assert.Equal(0, zapretFallbackCalls);

        // Protected winws (AccessDeniedUnverified) -> conservative fallback runs and fails closed.
        var unverifiedConflict = ZapretLegacyServices.HasForeignWinwsFromSnapshotMatches(
            [(30, "winws")],
            ownership,
            (int _, string _, out string? path) => { path = null; return WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified; },
            _ => { zapretFallbackCalls++; return true; });
        Assert.True(unverifiedConflict);
        Assert.Equal(1, zapretFallbackCalls);

        // ConflictingVpnDetector: held-handle path + AccessDeniedUnverified + Win32Exception fallback without duplicate PIDs.
        var fallbackQueriedNames = new List<string>();
        var conflicts = ConflictingVpnDetector.DetectBySnapshotMatches(
            [
                ("openvpn", 100),   // accessible, verified with held handle
                ("openvpn", 101),   // protected -> AccessDeniedUnverified -> must trigger fallback
                ("wireguard", 102), // Win32Exception during probe -> must ALSO trigger fallback (not skipped!)
                ("xraycore", 103),  // recycled PID -> NotMatchingOrGone -> skipped
            ],
            "ConflictingVpnDetector",
            logger: null,
            inspectProcess: (int pid, string _, out string? path) =>
            {
                if (pid == 100) { path = @"C:\Program Files\OpenVPN\bin\openvpn.exe"; return WindowsProcessSnapshot.ProcessIdentityCheck.MatchedAlive; }
                if (pid == 101) { path = null; return WindowsProcessSnapshot.ProcessIdentityCheck.AccessDeniedUnverified; }
                if (pid == 102) throw new Win32Exception(5);
                path = null;
                return WindowsProcessSnapshot.ProcessIdentityCheck.NotMatchingOrGone;
            },
            fallbackManaged: (names, _, _, matches, seenPids) =>
            {
                fallbackQueriedNames.AddRange(names);
                // Simulate managed Process.GetProcessesByName returning BOTH PID 100 (already seen) and PID 101 for openvpn,
                // plus PID 102 for wireguard. seenPids must prevent duplicating PID 100!
                foreach (var n in names)
                {
                    if (n.Equals("openvpn", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var candidatePid in new[] { 100, 101 })
                            if (seenPids == null || seenPids.Add(candidatePid))
                                matches.Add(new ConflictingVpnDetector.ConflictingProcessInfo(n, candidatePid, ""));
                    }
                    else if (n.Equals("wireguard", StringComparison.OrdinalIgnoreCase))
                    {
                        if (seenPids == null || seenPids.Add(102))
                            matches.Add(new ConflictingVpnDetector.ConflictingProcessInfo(n, 102, ""));
                    }
                }
            });

        Assert.Equal(2, fallbackQueriedNames.Count);
        Assert.Contains("openvpn", fallbackQueriedNames, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("wireguard", fallbackQueriedNames, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(3, conflicts.Count);
        Assert.Single(conflicts, c => c.Pid == 100 && c.FullPath == @"C:\Program Files\OpenVPN\bin\openvpn.exe");
        Assert.Single(conflicts, c => c.Pid == 101 && c.ProcessName == "openvpn");
        Assert.Single(conflicts, c => c.Pid == 102 && c.ProcessName == "wireguard");
        Assert.DoesNotContain(conflicts, c => c.Pid == 103);
    }

    [Fact]
    public void ShellMenuSync_IsIdempotentAndRewritesOnStateChanges()
    {
        var reg = new FakeShellMenuRegistry();
        int notifications = 0;
        const string gui = @"C:\Program Files\VPNRouter\app\VPNRouter.GUI.exe";
        const string icon = "\"C:\\Program Files\\VPNRouter\\app\\VPNRouter.App.exe\",0";

        // 1. Fresh flat registration writes keys and notifies once.
        Assert.True(ShellMenuSync.RegisterCore(reg, gui, icon, "Route", "Route via", "Unroute", null, () => notifications++));
        Assert.Equal(1, notifications);
        Assert.True(reg.WriteCount > 0);

        // 2. Identical second launch performs zero deletes, zero writes, zero SHChangeNotify.
        reg.ResetCounters();
        Assert.False(ShellMenuSync.RegisterCore(reg, gui, icon, "Route", "Route via", "Unroute", null, () => notifications++));
        Assert.Equal(1, notifications);
        Assert.Equal(0, reg.WriteCount);
        Assert.Equal(0, reg.DeleteCount);

        // 3. Switching to submenu (>1 category) rewrites and notifies.
        Assert.True(ShellMenuSync.RegisterCore(reg, gui, icon, "Route", "Route via", "Unroute", ["Work", "Gaming"], () => notifications++));
        Assert.Equal(2, notifications);
        Assert.Equal("Work", reg.GetStringValue(@"Software\Classes\exefile\shell\VPNRouterRoute\shell\cmd00", null));
        Assert.Equal("Gaming", reg.GetStringValue(@"Software\Classes\lnkfile\shell\VPNRouterRoute\shell\cmd01", null));

        // 4. Repeat submenu is idempotent.
        reg.ResetCounters();
        Assert.False(ShellMenuSync.RegisterCore(reg, gui, icon, "Route", "Route via", "Unroute", ["Work", "Gaming"], () => notifications++));
        Assert.Equal(2, notifications);
        Assert.Equal(0, reg.WriteCount);
        Assert.Equal(0, reg.DeleteCount);

        // 5. Language label change triggers rewrite.
        Assert.True(ShellMenuSync.RegisterCore(reg, gui, icon, "Маршрут", "Через VPN", "Убрать", ["Work", "Gaming"], () => notifications++));
        Assert.Equal(3, notifications);

        // 6. Switching back to flat cleans submenu and notifies.
        Assert.True(ShellMenuSync.RegisterCore(reg, gui, icon, "Route", "Route via", "Unroute", ["OnlyOne"], () => notifications++));
        Assert.Equal(4, notifications);
        Assert.Equal(["command"], reg.GetSubKeyNames(@"Software\Classes\exefile\shell\VPNRouterRoute"));
    }

    [Fact]
    public void ServerHealthStore_BatchRead_And_HostsManager_ReadInstallFlags_MatchSingleCalls()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "vpnr-c3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var prev = AppPaths.DataDir;
            AppPaths.OverrideDataDir(tempDir);
            ServerHealthStore.ResetForTests();
            try
            {
                var now = DateTimeOffset.UtcNow;
                var s1 = new VlessServerEntry { Server = "198.51.100.1", Port = 443, Protocol = "vless" };
                var s2 = new VlessServerEntry { Server = "198.51.100.2", Port = 443, Protocol = "hysteria2" };
                var s3 = new VlessServerEntry { Server = "198.51.100.3", Port = 443, Protocol = "vless" };
                // Two distinct AWG profiles sharing the exact same socket (PR #890 parity).
                var awgA = new VlessServerEntry { Server = "198.51.100.4", Port = 51820, Protocol = "awg", Awg = new AwgConfig { PeerPublicKey = "peerA", RandomTrailersExplicitFalse = true } };
                var awgB = new VlessServerEntry { Server = "198.51.100.4", Port = 51820, Protocol = "awg", Awg = new AwgConfig { PeerPublicKey = "peerB", DisableCookiesExplicitFalse = true } };
                ServerHealthStore.Record(s1, ServerHealthVerdict.Healthy, now, "AS64501");
                ServerHealthStore.Record(s2, ServerHealthVerdict.HostUnreachable, now - TimeSpan.FromHours(24), "AS64502"); // stale
                ServerHealthStore.Record(awgA, ServerHealthVerdict.Healthy, now, "AS64503");
                ServerHealthStore.Record(awgB, ServerHealthVerdict.HostUnreachable, now, "AS64503");

                var batch = ServerHealthStore.GetFreshRecords([s1, s2, s3, awgA, awgB, null], now);
                Assert.Equal(6, batch.Length);
                Assert.Equal(ServerHealthVerdict.Healthy, batch[0]?.Verdict);
                Assert.Equal("AS64501", batch[0]?.ProviderKey);
                Assert.Null(batch[1]);
                Assert.Null(batch[2]);
                Assert.Equal(ServerHealthVerdict.Healthy, batch[3]?.Verdict);
                Assert.Equal(ServerHealthVerdict.HostUnreachable, batch[4]?.Verdict);
                Assert.Null(batch[5]);

                var vm = new ServerViewModel(s1, batch[0]?.Verdict);
                Assert.Equal(ServerHealthVerdict.Healthy, vm.HealthVerdict);
                Assert.Equal("198.51.100.1", vm.Server);
                Assert.Equal(443, vm.Port);
            }
            finally
            {
                ServerHealthStore.ResetForTests();
                AppPaths.OverrideDataDir(prev);
            }

            // HostsManager.ReadInstallFlagsInstance parity across all 4 states.
            var hostsPath = Path.Combine(tempDir, "hosts");
            var hm = new HostsManager(hostsPath: hostsPath);
            Assert.Equal((false, false), hm.ReadInstallFlagsInstance());

            File.WriteAllText(hostsPath, "# === VPNRouter Discord hosts START ===\n104.25.158.178 finland10000.discord.media\n# === VPNRouter Discord hosts END ===\n");
            Assert.Equal((true, false), hm.ReadInstallFlagsInstance());

            File.WriteAllText(hostsPath, "# === VPNRouter Flowseal hosts START ===\n1.2.3.4 example.com\n# === VPNRouter Flowseal hosts END ===\n");
            Assert.Equal((false, true), hm.ReadInstallFlagsInstance());

            File.WriteAllText(hostsPath, "# === VPNRouter Discord hosts START ===\n# === VPNRouter Flowseal hosts START ===\n");
            Assert.Equal((true, true), hm.ReadInstallFlagsInstance());
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [AvaloniaFact]
    public void CompressedIcoAssets_LoadCleanlyIntoWindowIcon()
    {
        var darkUri = new Uri("avares://VPNRouter.App/Assets/penguin_mascot.ico");
        Assert.True(AssetLoader.Exists(darkUri));
        using (var s = AssetLoader.Open(darkUri))
        {
            Assert.True(s.Length < 100_000, $"Expected PNG-compressed ICO (<100 KB), got {s.Length} B");
            var icon = new WindowIcon(s);
            Assert.NotNull(icon);
        }

        var whiteUri = new Uri("avares://VPNRouter.App/Assets/penguin_mascot_white.ico");
        if (OperatingSystem.IsWindows())
        {
            Assert.False(AssetLoader.Exists(whiteUri));
        }
        else
        {
            Assert.True(AssetLoader.Exists(whiteUri));
            using var s = AssetLoader.Open(whiteUri);
            Assert.True(s.Length < 100_000, $"Expected PNG-compressed white ICO (<100 KB), got {s.Length} B");
            var icon = new WindowIcon(s);
            Assert.NotNull(icon);
        }
    }

    private sealed class FakeShellMenuRegistry : IShellMenuRegistry
    {
        private readonly Dictionary<string, Dictionary<string, string>> _keys = new(StringComparer.OrdinalIgnoreCase);

        public int WriteCount { get; private set; }
        public int DeleteCount { get; private set; }

        public void ResetCounters()
        {
            WriteCount = 0;
            DeleteCount = 0;
        }

        public bool SubKeyExists(string path) => _keys.ContainsKey(path);

        public string? GetStringValue(string path, string? valueName)
        {
            if (!_keys.TryGetValue(path, out var vals)) return null;
            return vals.TryGetValue(valueName ?? string.Empty, out var v) ? v : null;
        }

        public string[] GetSubKeyNames(string path)
        {
            var prefix = path + "\\";
            var children = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var k in _keys.Keys)
            {
                if (!k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                var rest = k[prefix.Length..];
                var slash = rest.IndexOf('\\');
                children.Add(slash < 0 ? rest : rest[..slash]);
            }
            return children.OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public void DeleteSubKeyTree(string path)
        {
            DeleteCount++;
            var prefix = path + "\\";
            foreach (var k in _keys.Keys.Where(k =>
                k.Equals(path, StringComparison.OrdinalIgnoreCase) ||
                k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                _keys.Remove(k);
            }
        }

        public void SetStringValue(string path, string? valueName, string value)
        {
            WriteCount++;
            EnsureKeyAndParents(path);
            _keys[path][valueName ?? string.Empty] = value;
        }

        private void EnsureKeyAndParents(string path)
        {
            var parts = path.Split('\\');
            var cur = parts[0];
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) cur = cur + "\\" + parts[i];
                if (!_keys.ContainsKey(cur))
                    _keys[cur] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }
    }
}
