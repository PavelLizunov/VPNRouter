using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using VPNRouter.App.ViewModels.Internals;
using VPNRouter.App.Localization;
using VPNRouter.Core.Services.FreeConfigs;

namespace VPNRouter.App.ViewModels.FreeConfigs;

public partial class FreeConfigItemViewModel : ObservableObject
{
    public FreeConfigEntry Entry { get; }

    public FreeConfigItemViewModel(FreeConfigEntry entry)
    {
        Entry = entry;
    }

    [ObservableProperty] private bool _isRecheckRunning;

    public string Id          => Entry.Id;
    public string Endpoint    => $"{Entry.Host}:{Entry.Port}";
    public string Sni         => Entry.Sni ?? "";
    public string Transport   => Entry.Transport;
    public string Security    => Entry.Security;

    public override string ToString()
    {
        var country = string.IsNullOrEmpty(Entry.CountryCode) ? string.Empty : $"{Entry.CountryCode} ";
        return $"{country}{Endpoint} ({LatencyDisplay})";
    }

    public string CountryCode => string.IsNullOrEmpty(Entry.CountryCode) ? "—" : Entry.CountryCode;

    public IImage? CountryFlag => ServerCountryFlags.Flag(CountryCode);

    public string BandwidthDisplay => Entry.MeasuredBandwidthMbps.HasValue
        ? $"{Entry.MeasuredBandwidthMbps} {Strings.FcBandwidthUnit}"
        : "—";

    public string LatencyDisplay => Entry.Status switch
    {
        FreeConfigStatus.Verified when Entry.LatencyMs <= 0 => "— ✓✓",
        FreeConfigStatus.Verified    => $"{Entry.LatencyMs} {Strings.FcMsUnit} ✓✓",
        FreeConfigStatus.Ok when Entry.LatencyMs <= 0       => "— ✓",
        FreeConfigStatus.Ok          => $"{Entry.LatencyMs} {Strings.FcMsUnit} ✓",
        FreeConfigStatus.Slow        => $"{Entry.LatencyMs} {Strings.FcMsUnit} {Strings.FcSlowStatus}",
        FreeConfigStatus.Implausible => $"<5 {Strings.FcMsUnit} ?",
        FreeConfigStatus.TlsFailed   => Strings.FcTlsFailure,
        FreeConfigStatus.Timeout     => Strings.FcTimeoutStatus,
        FreeConfigStatus.Unreachable => Strings.FcUnavailableStatus,
        FreeConfigStatus.ParseError  => Strings.FcInvalidStatus,
        _                             => "—",
    };

    internal void RefreshLabels()
    {
        OnPropertyChanged(nameof(LatencyDisplay));
        OnPropertyChanged(nameof(BandwidthDisplay));
    }

    public static int SortKeyFor(FreeConfigEntry entry) => entry.Status switch
    {
        FreeConfigStatus.Verified when entry.LatencyMs <= 0 => 90_000,
        FreeConfigStatus.Verified                     => entry.LatencyMs,
        FreeConfigStatus.Ok when entry.LatencyMs > 0 => entry.LatencyMs + 100_000,
        FreeConfigStatus.Slow                         => entry.LatencyMs + 200_000,
        FreeConfigStatus.Implausible                  => 400_000,
        FreeConfigStatus.TlsFailed                    => 500_000,
        FreeConfigStatus.Timeout                      => 1_000_000,
        FreeConfigStatus.Unreachable                  => 1_000_001,
        _                                              => 999_999,
    };

    public bool HasFailedLastCheck => FreeConfigFreshness.HasFailedLastCheck(Entry);

    public bool IsStale => FreeConfigFreshness.IsStale(Entry, DateTime.UtcNow);

    public string FreshnessLabel
    {
        get
        {
            var now = DateTime.UtcNow;
            return FreeConfigFreshness.ClassifyTier(Entry, now) switch
            {
                FreeConfigFreshnessTier.Failed => Strings.FcFreshnessFailed,
                FreeConfigFreshnessTier.Stale  => Strings.FcFreshnessStale,
                FreeConfigFreshnessTier.Ageing => Strings.FcFreshnessAgeingDays(
                    FreeConfigFreshness.AgeDays(Entry, now)),
                _ => Strings.FcFreshnessFresh,
            };
        }
    }

    public double OpacityValue =>
        FreeConfigFreshness.OpacityFor(
            FreeConfigFreshness.ClassifyTier(Entry, DateTime.UtcNow));

    public bool IsFast => Entry.Status == FreeConfigStatus.Verified ||
                          (Entry.Status == FreeConfigStatus.Ok && Entry.LatencyMs < 100);
    public bool IsMedium => Entry.Status == FreeConfigStatus.Ok && Entry.LatencyMs >= 100 && Entry.LatencyMs < 300;
    public bool IsSlow => Entry.Status == FreeConfigStatus.Ok && Entry.LatencyMs >= 300;
    public bool IsDanger => Entry.Status is FreeConfigStatus.Slow or FreeConfigStatus.Implausible or FreeConfigStatus.TlsFailed;
    public bool IsNeutral => !IsFast && !IsMedium && !IsSlow && !IsDanger;

    public string DisplayName => string.IsNullOrWhiteSpace(Entry.Name) ? Endpoint : Entry.Name;
}
