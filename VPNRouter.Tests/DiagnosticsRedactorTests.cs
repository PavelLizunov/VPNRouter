using VPNRouter.Core.Services.Diagnostics;
using Xunit;

namespace VPNRouter.Tests;

public sealed class DiagnosticsRedactorTests
{
    private const string Uuid = "2d54442d-158f-49e2-b225-67ba1a5b77f4";
    private const string Password = "superSecretPass123";
    private const string ShortId = "0123abcd";
    private const string SubToken = "SECRETTOKEN123456";
    private const string PrivKey = "aPrivateKeyValueXYZ";
    private const string PublicKey = "Vl1n5kEXAMPLEpublicKeyBase64DataAbcdefghij0123456789";

    private const string Yaml = $@"
app:
  config_mode: subscribe
  subscriptions:
    - name: main
      url: https://ninitux.com/api/v1/app/config/{SubToken}
      enabled: true
vless:
  servers:
    - name: srv1
      server: 1.2.3.4
      port: 443
      uuid: {Uuid}
      password: {Password}
      server_name: www.microsoft.com
      reality:
        public_key: {PublicKey}
        short_id: {ShortId}
        private_key: {PrivKey}
";

    private const string Json = $@"{{
  ""log"": {{ ""level"": ""info"" }},
  ""outbounds"": [
    {{ ""type"": ""vless"", ""tag"": ""proxy"", ""server"": ""1.2.3.4"", ""server_port"": 443,
       ""uuid"": ""{Uuid}"", ""flow"": ""xtls-rprx-vision"",
       ""tls"": {{ ""server_name"": ""www.microsoft.com"", ""reality"": {{
           ""public_key"": ""{PublicKey}"", ""short_id"": ""{ShortId}"" }} }} }},
    {{ ""type"": ""direct"", ""tag"": ""direct"" }}
  ],
  ""route"": {{ ""rules"": [ {{ ""process_name"": ""Discord.exe"", ""outbound"": ""proxy"" }} ], ""final"": ""direct"" }}
}}";

    [Fact]
    public void Yaml_RedactsAllKnownSecrets()
    {
        var outp = DiagnosticsRedactor.RedactConfigYaml(Yaml);
        Assert.DoesNotContain(Uuid, outp);
        Assert.DoesNotContain(Password, outp);
        Assert.DoesNotContain(ShortId, outp);
        Assert.DoesNotContain(SubToken, outp);
        Assert.DoesNotContain(PrivKey, outp);
    }

    [Fact]
    public void Json_RedactsAllKnownSecrets()
    {
        var outp = DiagnosticsRedactor.RedactSingboxJson(Json);
        Assert.DoesNotContain(Uuid, outp);
        Assert.DoesNotContain(ShortId, outp);
    }

    [Fact]
    public void Json_UnknownKeyWithSecretValue_IsRedacted()
    {
        var outp = DiagnosticsRedactor.RedactSingboxJson(
            @"{ ""weird_new_secret_field"": ""leakMe123SecretValue"" }");
        Assert.DoesNotContain("leakMe123SecretValue", outp);
        Assert.Contains(DiagnosticsRedactor.Redacted, outp);
    }

    [Fact]
    public void Json_NumericSecretValues_AreRedacted_NotPassedThroughAsNumbers()
    {
        var outp = DiagnosticsRedactor.RedactSingboxJson(
            @"{ ""short_id"": ""01234567"", ""password"": ""86753099"", ""server_port"": 443 }");
        Assert.DoesNotContain("01234567", outp);
        Assert.DoesNotContain("86753099", outp);
        Assert.Contains("443", outp);
        Assert.Contains(DiagnosticsRedactor.Redacted, outp);
    }

    [Fact]
    public void Json_ParseFailure_OmitsRatherThanLeaks()
    {
        var outp = DiagnosticsRedactor.RedactSingboxJson("{ broken json " + SubToken);
        Assert.DoesNotContain(SubToken, outp);
        Assert.Equal(DiagnosticsRedactor.OmittedOnParseFailure, outp);
    }

    [Fact]
    public void Logs_ScrubProxyUrisAndUuids()
    {
        var outp = DiagnosticsRedactor.RedactLogText(
            $"connecting vless://{Uuid}@1.2.3.4:443?flow=xtls error\nnext line {Uuid}");
        Assert.DoesNotContain(Uuid, outp);
        Assert.Contains("vless://[redacted]", outp);
    }

    [Fact]
    public void Logs_RedactKeyValueSecrets_TheShapeScrubberMisses()
    {
        var outp = DiagnosticsRedactor.RedactLogText(
            "[DBG] auth password=hunter2 ok\n[DBG] reality short_id: abcd1234 set\n" +
            "[DBG] reality sid=78ca7952 set\n[INF] token=ZsecretTok99");
        Assert.DoesNotContain("hunter2", outp);
        Assert.DoesNotContain("abcd1234", outp);
        Assert.DoesNotContain("78ca7952", outp);
        Assert.DoesNotContain("ZsecretTok99", outp);
        Assert.Contains("password=", outp);
        Assert.Contains(DiagnosticsRedactor.Redacted, outp);
    }

    [Fact]
    public void Url_WithUserInfo_DropsCredentials()
    {
        var outp = DiagnosticsRedactor.RedactSingboxJson(
            @"{ ""url"": ""https://user:p4ssw0rd@ninitux.com/api/v1/config/abc"" }");
        Assert.DoesNotContain("p4ssw0rd", outp);
        Assert.DoesNotContain("user:", outp);
        Assert.Contains("ninitux.com", outp);
    }

    [Fact]
    public void Logs_RedactAuthorizationHeaderTokens()
    {
        var outp = DiagnosticsRedactor.RedactLogText(
            "[DBG] Authorization: Bearer mySecretValue123 sent\n" +
            "[DBG] proxy-authorization: Basic dXNlcjpwYXNzd29yZA== ok");
        Assert.DoesNotContain("mySecretValue123", outp);
        Assert.DoesNotContain("dXNlcjpwYXNzd29yZA==", outp);
    }

    [Fact]
    public void RedactConfigYaml_RedactsAwgSecrets_KeepsHostPort()
    {
        var yaml =
            "vless:\n  servers:\n    - name: AWG\n      protocol: amneziawg\n" +
            "      server: 1.2.3.4\n      port: 51820\n      awg:\n" +
            "        private_key: SECRETAWGPRIV\n        preshared_key: SECRETAWGPSK\n";
        var outp = DiagnosticsRedactor.RedactConfigYaml(yaml);
        Assert.DoesNotContain("SECRETAWGPRIV", outp);
        Assert.DoesNotContain("SECRETAWGPSK", outp);
        Assert.Contains("1.2.3.4", outp);
        Assert.Contains("51820", outp);
    }

    [Fact]
    public void Yaml_MalformedYaml_OmitsMultilinePasswordAndRemainingContent()
    {
        const string firstFragment = "fixture-first-line";
        const string secondFragment = "fixture-second-line";
        var malformedYaml =
            "app:\n" +
            "  routing_mode: split\n" +
            "  password: |\n" +
            "    " + firstFragment + "\n" +
            "    " + secondFragment + "\n" +
            "  bad_line: [unterminated\n";

        var outp = DiagnosticsRedactor.RedactConfigYaml(malformedYaml);

        Assert.Equal(DiagnosticsRedactor.OmittedOnParseFailure, outp);
        Assert.DoesNotContain(firstFragment, outp);
        Assert.DoesNotContain(secondFragment, outp);
    }

    [Fact]
    public void Logs_RedactQuotedSecretsWithSpaces()
    {
        var outp = DiagnosticsRedactor.RedactLogText(
            "[DBG] password=\"alpha beta\"\n" +
            "[DBG] token='x y'\n" +
            "[DBG] userpassword=\"alpha beta\"\n" +
            "[DBG] userpassword='alpha beta'\n" +
            "[DBG] password=\"with ' opposite\"\n" +
            "[DBG] token='with \" opposite'\n" +
            "[DBG] password=\"unterminated value\n" +
            "[DBG] password=\"escaped \\\" quote\"");

        Assert.DoesNotContain("alpha", outp);
        Assert.DoesNotContain("beta", outp);
        Assert.DoesNotContain("x y", outp);
        Assert.Contains("password=\"***\"", outp);
        Assert.Contains("token='***'", outp);
        Assert.Contains("userpassword=\"***\"", outp);
        Assert.Contains("userpassword='***'", outp);
        Assert.Contains("password=\"***", outp);
    }
}
