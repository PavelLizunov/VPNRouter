using System;
using System.Linq;
using VPNRouter.Core.Services;
using Xunit;

namespace VPNRouter.Tests;

public sealed class CrashReporterScrubberTests
{
    [Theory]
    [InlineData("vmess://eyJhZGQiOiAiMS4xLjEuMSJ9")]
    [InlineData("trojan://password@example.com:443")]
    [InlineData("ss://YWVzLTI1Ni1nY206cGFzc0BleGFtcGxlLmNvbToxMjM0")]
    [InlineData("ss+v2ray://YWVzLTI1Ni1nY206cGFzc0BleGFtcGxlLmNvbToxMjM0")]
    [InlineData("shadowsocks://YWVzLTI1Ni1nY206cGFzc0BleGFtcGxlLmNvbToxMjM0")]
    [InlineData("shadowsocks+obfs://YWVzLTI1Ni1nY206cGFzc0BleGFtcGxlLmNvbToxMjM0")]
    [InlineData("hysteria2://user:pass@server.example:443")]
    [InlineData("hy2://user:pass@server.example:443")]
    [InlineData("tuic://uuid:pass@server.example:443")]
    [InlineData("wireguard://privatekey@server.example:51820")]
    [InlineData("socks://user:pass@127.0.0.1:1080")]
    [InlineData("socks4://user:pass@127.0.0.1:1080")]
    [InlineData("socks4a://user:pass@127.0.0.1:1080")]
    [InlineData("socks5://user:pass@127.0.0.1:1080")]
    [InlineData("socks5h://user:pass@127.0.0.1:1080")]
    [InlineData("snell://pass@server.example:1080")]
    [InlineData("shadowtls://pass@server.example:1080")]
    [InlineData("ssh://user:pass@server.example:22")]
    [InlineData("dns-tunnel://user:pass@example.com:443")]
    [InlineData("awg://privatekey@example.com:51820")]
    [InlineData("amneziawg://privatekey@example.com:51820")]
    [InlineData("naive://user:pass@example.com:443")]
    [InlineData("naive+quic://user:pass@example.com:443")]
    [InlineData("naive+https://user:pass@example.com:443")]
    [InlineData("tg://proxy?server=1.2.3.4&port=1080&secret=abc")]
    [InlineData("trusttunnel://fixture:secret@server.example.test:443?quic=1")]
    [InlineData("mieru://fixture:secret@server.example.test:443?transport=udp")]
    public void ScrubSecrets_RedactsAllProxyProtocols(string uri)
    {
        var s = CrashReporter.ScrubSecrets($"connection error: {uri}");
        Assert.Contains("[redacted]", s);
        Assert.DoesNotContain(uri, s);
    }

    [Fact]
    public void ScrubSecrets_RedactsUrlWithPath()
    {
        const string input = "fetch failed: https://sub.example.com/users/abc/sub.json";
        var s = CrashReporter.ScrubSecrets(input);
        Assert.DoesNotContain("/users/abc/sub.json", s);
        Assert.Contains("https://sub.example.com/[redacted]", s);
    }

    [Fact]
    public void ScrubSecrets_RedactsBareUuid()
    {
        const string input = "user UUID 12345678-1234-1234-1234-123456789abc not found";
        var s = CrashReporter.ScrubSecrets(input);
        Assert.DoesNotContain("12345678-1234-1234-1234-123456789abc", s);
        Assert.Contains("<uuid>", s);
    }

    [Fact]
    public void ScrubSecrets_RedactsRealityPublicKey()
    {
        const string pbk = "DnT9hIvt5QEx07unHUeXbWxN4Qo1gnecN4p0s62nckU";
        var s = CrashReporter.ScrubSecrets($"reality pbk={pbk} sid=78ca7952");
        Assert.DoesNotContain(pbk, s);
        Assert.Contains("<key>", s);
    }

    [Theory]
    [InlineData("ws://example.com/api?secret=supersecret123", "secret=[REDACTED]")]
    [InlineData("wss://example.com/api?api_key=mykey999", "api_key=[REDACTED]")]
    [InlineData("ws://example.com/api?apikey=mykey999", "apikey=[REDACTED]")]
    [InlineData("wss://example.com/api?access_token=tok12345", "access_token=[REDACTED]")]
    [InlineData("wss://example.com/api?accesstoken=tok12345", "accesstoken=[REDACTED]")]
    [InlineData("wss://example.com/api?refresh_token=tok67890", "refresh_token=[REDACTED]")]
    [InlineData("wss://example.com/api?refreshtoken=tok67890", "refreshtoken=[REDACTED]")]
    [InlineData("wss://example.com/api?id_token=tok33445", "id_token=[REDACTED]")]
    [InlineData("wss://example.com/api?idtoken=tok33445", "idtoken=[REDACTED]")]
    [InlineData("ws://example.com/api?auth_token=tok11223", "auth_token=[REDACTED]")]
    [InlineData("wss://example.com/api?client_secret=sec99887", "client_secret=[REDACTED]")]
    [InlineData("wss://example.com/api?clientsecret=sec99887", "clientsecret=[REDACTED]")]
    [InlineData("wss://example.com/api?app_secret=sec55443", "app_secret=[REDACTED]")]
    [InlineData("wss://example.com/api?appsecret=sec55443", "appsecret=[REDACTED]")]
    [InlineData("ws://example.com/api?api_secret=sec77665", "api_secret=[REDACTED]")]
    [InlineData("wss://example.com/api?private_key=key33221", "private_key=[REDACTED]")]
    [InlineData("ws://example.com/api?auth=credential_data", "auth=[REDACTED]")]
    [InlineData("wss://example.com/api?password=mypassword", "password=[REDACTED]")]
    [InlineData("ws://example.com/api?passwd=mypassword", "passwd=[REDACTED]")]
    [InlineData("ws://example.com/api?clientpassword=mypassword", "clientpassword=[REDACTED]")]
    [InlineData("ws://example.com/api?session_id=sess_abc123", "session_id=[REDACTED]")]
    [InlineData("wss://example.com/api?sig=sig_xyz789", "sig=[REDACTED]")]
    [InlineData("ws://example.com/api?signature=signature_def456", "signature=[REDACTED]")]
    [InlineData("wss://example.com/api?sid=sid_998877", "sid=[REDACTED]")]
    [InlineData("ws://example.com/api?short_id=short123", "short_id=[REDACTED]")]
    [InlineData("wss://example.com/api?key=my_key_value", "key=[REDACTED]")]
    [InlineData("wss://example.com/api?usersecret=sec112233", "usersecret=[REDACTED]")]
    [InlineData("ws://example.com/api?userpassword=pass445566", "userpassword=[REDACTED]")]
    [InlineData("wss://example.com/api?authsecret=sec778899", "authsecret=[REDACTED]")]
    [InlineData("ws://example.com/api?authtoken=tok001122", "authtoken=[REDACTED]")]
    public void ScrubSecrets_RedactsSensitiveQueryParams(string input, string expectedSubstring)
    {
        var s = CrashReporter.ScrubSecrets(input);
        Assert.Contains(expectedSubstring, s);
        Assert.DoesNotContain("supersecret123", s);
        Assert.DoesNotContain("mykey999", s);
        Assert.DoesNotContain("tok12345", s);
        Assert.DoesNotContain("tok67890", s);
        Assert.DoesNotContain("tok11223", s);
        Assert.DoesNotContain("sec99887", s);
        Assert.DoesNotContain("sec77665", s);
        Assert.DoesNotContain("key33221", s);
        Assert.DoesNotContain("credential_data", s);
        Assert.DoesNotContain("mypassword", s);
        Assert.DoesNotContain("sess_abc123", s);
        Assert.DoesNotContain("sig_xyz789", s);
        Assert.DoesNotContain("signature_def456", s);
        Assert.DoesNotContain("sid_998877", s);
        Assert.DoesNotContain("short123", s);
        Assert.DoesNotContain("my_key_value", s);
    }

    private static string WriteReportWithLog(string logContent)
    {
        var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            $"vpnrouter-crashreporter-obs2-{Guid.NewGuid():N}");
        var previous = VPNRouter.Core.AppPaths.DataDir;
        try
        {
            VPNRouter.Core.AppPaths.OverrideDataDir(tmp);
            var logsDir = System.IO.Path.Combine(tmp, "logs");
            System.IO.Directory.CreateDirectory(logsDir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(logsDir, "vpnrouter-test.log"), logContent);

            var reportPath = CrashReporter.WriteReport(new InvalidOperationException("test crash"));
            Assert.NotNull(reportPath);
            return System.IO.File.ReadAllText(reportPath!);
        }
        finally
        {
            VPNRouter.Core.AppPaths.OverrideDataDir(previous);
            try { if (System.IO.Directory.Exists(tmp)) System.IO.Directory.Delete(tmp, recursive: true); }
            catch { }
        }
    }

    [Fact]
    public void WriteReport_TailStillScrubbed()
    {
        const string secret = "vless://2d54442d-158f-49e2-b225-67ba1a5b77f4@194.87.222.111:443";
        var logContent = string.Join(Environment.NewLine,
            Enumerable.Range(1, 5).Select(i => $"benign line {i}")
                .Append($"dial error: {secret}"));

        var report = WriteReportWithLog(logContent);

        Assert.DoesNotContain("2d54442d-158f-49e2-b225-67ba1a5b77f4", report);
        Assert.DoesNotContain("194.87.222.111", report);
        Assert.Contains("vless://[redacted]", report);
        Assert.Contains("benign line 5", report);
    }
}
