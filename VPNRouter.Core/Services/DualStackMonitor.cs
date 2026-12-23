using System.Net.NetworkInformation;
using System.Text.Json;
using Serilog;

namespace VPNRouter.Core.Services;

// State belongs to a running child, never to the persisted choice. Probe leaf
// outbounds directly, so neither system proxy settings nor split routing can
// turn a successful underlay request into a positive VPN health result.
internal sealed class DualStackMonitor
{
    internal sealed record Pair(string Group, string Original, string Ipv6)
    {
        private bool _recovering;
        private int _successes;
        private int _failures;
        internal bool BothDown => _failures >= 2;

        // Return only a leaf selected and verified by this round's existing HTTPS checks.
        // A failed switch says nothing about which leaf can carry new traffic.
        internal async Task<string?> CheckAsync(ISingBoxApi api, bool usingIpv6, CancellationToken ct, Func<bool>? current = null)
        {
            async Task<bool> Works(string tag)
            {
                foreach (var url in new[] { DeepVerifyConstants.NoContentProbeUrl, DeepVerifyConstants.ProbeUrl })
                {
                    ct.ThrowIfCancellationRequested();
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    deadline.CancelAfter(1600);
                    var delay = await api.GetProxyDelayAsync(tag, url, 1400, deadline.Token).ConfigureAwait(false);
                    if (delay > 0 && !deadline.IsCancellationRequested) return true;
                }
                return false;
            }

            var v6 = await Works(Ipv6).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (current?.Invoke() == false) return null;
            if (v6)
            {
                _failures = 0;
                if (usingIpv6) return Ipv6;
                if (_recovering && ++_successes < 2)
                {
                    var stillWorks = await Works(Original).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    if (current?.Invoke() == false) return null;
                    if (stillWorks) return Original;
                }
                if (!await api.SelectProxyAsync(Group, Ipv6, ct).ConfigureAwait(false)) return null;
                _recovering = false;
                return Ipv6;
            }

            _successes = 0;
            var fallback = await Works(Original).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (current?.Invoke() == false) return null;
            if (!fallback)
            {
                _failures++;
                return null;
            }
            _failures = 0;
            if (!usingIpv6) return Original;
            if (!await api.SelectProxyAsync(Group, Original, ct).ConfigureAwait(false)) return null;
            _recovering = true;
            return Original;
        }
    }

    internal sealed record Plan(Uri Endpoint, string? Secret, Pair[] Pairs)
    {
        internal static Plan? Read(string json)
        {
            if (!json.Contains("vpnrouter-path-", StringComparison.Ordinal)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var rows = doc.RootElement.GetProperty("outbounds").EnumerateArray().ToArray();
                var leaves = rows.Where(o => o.GetProperty("type").ValueEquals("vless"))
                    .Select(o => o.GetProperty("tag").GetString()).ToHashSet(StringComparer.Ordinal);
                var pairs = new List<Pair>();
                for (int i = 0; i < rows.Length; i++)
                {
                    var row = rows[i];
                    if (!row.GetProperty("type").ValueEquals("selector")) continue;
                    var group = row.GetProperty("tag").GetString();
                    var children = row.GetProperty("outbounds");
                    var prefix = $"vpnrouter-path-{i}";
                    if (!string.IsNullOrEmpty(group) && children.GetArrayLength() == 2 &&
                        children[0].ValueEquals(prefix + "-base") && children[1].ValueEquals(prefix + "-ipv6") &&
                        leaves.Contains(prefix + "-base") && leaves.Contains(prefix + "-ipv6"))
                        pairs.Add(new(group, prefix + "-base", prefix + "-ipv6"));
                }
                if (pairs.Count == 0) return null;
                var controller = ClashSingBoxApi.ReadLocalController(json);
                return new(controller.Endpoint, controller.Secret, pairs.ToArray());
            }
            catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException or
                JsonException or InvalidDataException or UriFormatException) { return null; }
        }
    }

    private readonly CancellationTokenSource _stop = new();
    private volatile bool _bothDown;
    internal bool BothDown => _bothDown;

    // Only the primary selector has an unambiguous exit. A UDP selector or
    // a nested urltest member must never be credited to the primary route.
    internal sealed class PrimaryPath
    {
        private sealed record Observation(int Network, bool Ipv6);
        private volatile Observation? _latest;
        private int _network;
        internal int Network => Volatile.Read(ref _network);
        internal bool? VerifiedPrimaryIpv6 => _latest is { } value &&
            value.Network == Network ? value.Ipv6 : null;

        internal void NetworkChanged() => Interlocked.Increment(ref _network);
        internal void Clear() => _latest = null;

        internal void Observe(string root, Pair pair, string? leaf, int network)
        {
            if (root != "proxy") return;
            _latest = pair.Group == root && network == Network &&
                (leaf == pair.Original || leaf == pair.Ipv6)
                ? new Observation(network, leaf == pair.Ipv6) : null;
        }
    }

    private readonly PrimaryPath _primary = new();
    internal bool? VerifiedPrimaryIpv6 => _primary.VerifiedPrimaryIpv6;

    internal DualStackMonitor(Plan plan, ILogger logger)
    {
        var ct = _stop.Token;
        _ = Task.Run(async () =>
        {
            using var wake = new SemaphoreSlim(0, 1);
            void Changed(object? sender, EventArgs args)
            {
                _primary.NetworkChanged();
                _bothDown = false;
                try { wake.Release(); }
                catch (Exception ex) when (ex is SemaphoreFullException or ObjectDisposedException) { }
            }
            bool subscribed = false;
            try
            {
                using var api = ClashSingBoxApi.ForController(plan.Endpoint, plan.Secret, logger);
                var pairs = plan.Pairs.Select(p => new Pair(p.Group, p.Original, p.Ipv6)).ToArray();
                try
                {
                    NetworkChange.NetworkAddressChanged += Changed;
                    subscribed = true;
                }
                catch (Exception e) when (e is NetworkInformationException or PlatformNotSupportedException) { }
                for (int round = 0; ; round++)
                {
                    ct.ThrowIfCancellationRequested();
                    // In a legacy urltest pool, monitor only its current member.
                    // The parent still owns selection between distinct exits.
                    foreach (string root in new[] { "proxy", "proxy-udp" })
                    {
                        if (root == "proxy-udp" && !pairs.Any(p => p.Group == root || p.Group.StartsWith("vless-udp-", StringComparison.Ordinal))) continue;
                        if (root == "proxy") _primary.Clear();
                        var observedNetwork = _primary.Network;
                        var selected = await api.GetGroupNowAsync(root, ct).ConfigureAwait(false);
                        var pair = pairs.FirstOrDefault(p => p.Group == root || p.Group == selected);
                        if (pair == null || selected == null) continue;
                        if (pair.Group != root)
                            selected = await api.GetGroupNowAsync(pair.Group, ct).ConfigureAwait(false);
                        if (selected != pair.Original && selected != pair.Ipv6) continue;
                        var generation = _primary.Network;
                        bool Current() => generation == _primary.Network;
                        var verified = await pair.CheckAsync(api, selected == pair.Ipv6, ct, Current).ConfigureAwait(false);
                        if (!Current() || ct.IsCancellationRequested) continue;
                        _primary.Observe(root, pair, verified, observedNetwork);
                        if (root == "proxy") _bothDown = pair.Group == root && pair.BothDown;
                    }
                    await wake.WaitAsync(round < 3 ? 400 : 10000, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex) { logger.Warning("VPN path monitoring stopped ({Type})", ex.GetType().Name); }
            finally
            {
                _primary.Clear();
                if (subscribed) NetworkChange.NetworkAddressChanged -= Changed;
                _stop.Dispose();
            }
        });
    }

    internal void Stop()
    {
        try { _stop.Cancel(); }
        catch (ObjectDisposedException) { }
    }
}
