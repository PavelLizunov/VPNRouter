namespace VPNRouter.Core.Services;

public enum ZapretEdition
{
    V1 = 1,
    V2 = 2,
}

internal static class ZapretEditionSpec
{
    internal const string V1ReleaseTag = "1.10.4";
    internal const string V2ReleaseTag = "2.0.0";

    internal static string ReleaseTag(ZapretEdition edition) =>
        edition == ZapretEdition.V2 ? V2ReleaseTag : V1ReleaseTag;

    internal static string AssetName(ZapretEdition edition) =>
        $"zapret-discord-youtube-{ReleaseTag(edition)}.zip";

    internal static string PackageDirectoryName(ZapretEdition edition) =>
        edition == ZapretEdition.V2 ? "zapret2" : "zapret";

    internal static string ExecutableName(ZapretEdition edition) =>
        edition == ZapretEdition.V2 ? "winws2.exe" : "winws.exe";

    internal static string ProcessName(ZapretEdition edition) =>
        edition == ZapretEdition.V2 ? "winws2" : "winws";

    internal static string ProbeCacheFileName(ZapretEdition edition) =>
        edition == ZapretEdition.V2 ? "zapret2_probe.json" : "zapret_probe.json";

    internal static string ProbeLogPrefix(ZapretEdition edition) =>
        edition == ZapretEdition.V2 ? "zapret2-probe-" : "zapret-probe-";
}
