using VPNRouter.Core.Models;

namespace VPNRouter.Android;

internal static class AndroidDnsPreference
{
    internal static void Apply(AppSettings settings, string preference)
    {
        var preferDualStack = preference is "prefer_ipv4" or "prefer_ipv6";
        settings.App.ForceIpv4Only = !preferDualStack;
        settings.Dns.Strategy = preferDualStack ? preference : "ipv4_only";
        if (settings.App.ConfigMode == "generated")
            settings.Tun.Ipv6Enabled = preferDualStack;
    }
}
