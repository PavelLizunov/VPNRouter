using System.Collections;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using Serilog;

namespace VPNRouter.Core.Services;

// Windows Firewall rule operations through the in-process COM API (HNetCfg.FwPolicy2) instead of one netsh.exe per rule.
// A netsh process costs 50-200 ms (more with antivirus), and a split-tunnel connect handles about a hundred rules: that was 24 s to
// connect and 41 s to stop on the tester's machine. COM does the same in milliseconds.
// One outbound rule that is not tied to a program (the DNS leak lockdown): action, protocol, remote ports and remote addresses as netsh writes them.
internal sealed record FirewallRuleSpec(string Name, bool Allow, string Protocol, string RemotePorts, string RemoteAddresses, string Description);

internal interface IFirewallRuleStore : IDisposable
{
    bool AddOutboundBlockRule(string name, string programPath, bool enabled, string description);

    bool AddRule(FirewallRuleSpec spec);

    int SetEnabled(IReadOnlyCollection<string> names, bool enabled);

    int Remove(IReadOnlyCollection<string> names);

    List<string> FindByPrefixes(IReadOnlyList<string> prefixes);
}

[SupportedOSPlatform("windows")]
internal sealed class ComFirewallRuleStore : IFirewallRuleStore
{
    private const int ActionBlock = 0;
    private const int ActionAllow = 1;
    private const int DirectionOut = 2;
    private const int ProfilesAll = 0x7FFFFFFF;

    // Exact netfw.idl vtable for INetFwRules (IID 9C4C6277-5027-441E-AFAE-CA1F542DA009) so we can call
    // get__NewEnum directly via vtable and receive the raw COM IEnumVARIANT snapshot instead of .NET's
    // IDispatch EnumeratorViewOfEnumVariant wrapper, which otherwise keeps the firewall policy snapshot
    // alive until a later GC finalizer pass.
    [ComImport]
    [Guid("9C4C6277-5027-441E-AFAE-CA1F542DA009")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetFwRulesDual
    {
        [DispId(1)]
        int Count { get; }

        [DispId(2)]
        void Add([In, MarshalAs(UnmanagedType.IDispatch)] object rule);

        [DispId(3)]
        void Remove([In, MarshalAs(UnmanagedType.BStr)] string name);

        [DispId(4)]
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object Item([In, MarshalAs(UnmanagedType.BStr)] string name);

        [DispId(-4)]
        object NewEnum
        {
            [return: MarshalAs(UnmanagedType.IUnknown)]
            get;
        }
    }

    private object? _policy;
    private readonly Type _ruleType;

    private ComFirewallRuleStore(object policy, Type ruleType)
    {
        _policy = policy;
        _ruleType = ruleType;
    }

    internal static IFirewallRuleStore? TryCreate(ILogger logger)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var policyType = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            var ruleType = Type.GetTypeFromProgID("HNetCfg.FWRule");
            if (policyType is null || ruleType is null) return null;
            var policy = Activator.CreateInstance(policyType);
            return policy is null ? null : new ComFirewallRuleStore(policy, ruleType);
        }
        catch (Exception ex)
        {
            logger.Warning(ex, "[Firewall] COM firewall API unavailable - using netsh");
            return null;
        }
    }

    public void Dispose()
    {
        var policy = Interlocked.Exchange(ref _policy, null);
        ReleaseComObject(policy);
    }

    private object RequirePolicy() =>
        Volatile.Read(ref _policy) ?? throw new ObjectDisposedException(nameof(ComFirewallRuleStore));

    private static void ReleaseComObject(object? obj)
    {
        if (obj is null) return;
        try
        {
            if (Marshal.IsComObject(obj))
                Marshal.FinalReleaseComObject(obj);
        }
        catch
        {
        }
    }

    // Enumerates rules via raw IEnumVARIANT (DISPID -4) when available, deterministically releasing
    // every HNetCfg.FWRule RCW after each step and the IEnumVARIANT policy snapshot + Rules collection
    // on exit (including early break or exception).
    internal bool LastEnumerationUsedDirectEnumVariant { get; private set; }

    private void ForEachRule(Func<dynamic, bool> visit)
    {
        var policy = RequirePolicy();
        object? rulesObj = null;
        object? rawEnum = null;
        try
        {
            rulesObj = ((dynamic)policy).Rules;
            if (rulesObj is null) return;

            try
            {
                if (rulesObj is INetFwRulesDual rulesDual)
                    rawEnum = rulesDual.NewEnum;
            }
            catch
            {
                ReleaseComObject(rawEnum);
                rawEnum = null;
            }

            if (rawEnum is IEnumVARIANT comEnum)
            {
                LastEnumerationUsedDirectEnumVariant = true;
                var batch = new object[1];
                IntPtr fetchedPtr = Marshal.AllocCoTaskMem(sizeof(int));
                try
                {
                    while (true)
                    {
                        Marshal.WriteInt32(fetchedPtr, 0);
                        int hr = comEnum.Next(1, batch, fetchedPtr);
                        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                        int fetched = Marshal.ReadInt32(fetchedPtr);
                        if (fetched <= 0) break;

                        object? ruleObj = batch[0];
                        batch[0] = null!;
                        bool keepGoing = true;
                        if (ruleObj is not null)
                        {
                            try
                            {
                                keepGoing = visit((dynamic)ruleObj);
                            }
                            finally
                            {
                                ReleaseComObject(ruleObj);
                            }
                        }
                        if (!keepGoing || hr != 0) break;
                    }
                }
                finally
                {
                    ReleaseComObject(batch[0]);
                    batch[0] = null!;
                    Marshal.FreeCoTaskMem(fetchedPtr);
                }
                return;
            }

            LastEnumerationUsedDirectEnumVariant = false;
            var enumerator = ((IEnumerable)rulesObj).GetEnumerator();
            try
            {
                while (enumerator.MoveNext())
                {
                    object? ruleObj = enumerator.Current;
                    if (ruleObj is null) continue;
                    bool keepGoing;
                    try
                    {
                        keepGoing = visit((dynamic)ruleObj);
                    }
                    finally
                    {
                        ReleaseComObject(ruleObj);
                    }
                    if (!keepGoing) break;
                }
            }
            finally
            {
                if (enumerator is IDisposable disp) disp.Dispose();
                ReleaseComObject(enumerator);
            }
        }
        finally
        {
            ReleaseComObject(rawEnum);
            ReleaseComObject(rulesObj);
        }
    }

    public bool AddOutboundBlockRule(string name, string programPath, bool enabled, string description)
    {
        var policy = RequirePolicy();
        object? ruleObj = null;
        object? rulesObj = null;
        try
        {
            ruleObj = Activator.CreateInstance(_ruleType)!;
            dynamic rule = ruleObj;
            rule.Name = name;
            rule.ApplicationName = programPath;
            rule.Direction = DirectionOut;
            rule.Action = ActionBlock;
            rule.Profiles = ProfilesAll;
            rule.Description = description;
            rule.Enabled = enabled;
            rulesObj = ((dynamic)policy).Rules;
            ((dynamic)rulesObj).Add(rule);
            return true;
        }
        finally
        {
            ReleaseComObject(ruleObj);
            ReleaseComObject(rulesObj);
        }
    }

    public bool AddRule(FirewallRuleSpec spec)
    {
        var policy = RequirePolicy();
        object? ruleObj = null;
        object? rulesObj = null;
        try
        {
            ruleObj = Activator.CreateInstance(_ruleType)!;
            dynamic rule = ruleObj;
            rule.Name = spec.Name;
            rule.Direction = DirectionOut;
            rule.Action = spec.Allow ? ActionAllow : ActionBlock;
            rule.Protocol = spec.Protocol.Equals("TCP", StringComparison.OrdinalIgnoreCase) ? 6 : 17;
            rule.RemotePorts = spec.RemotePorts;
            rule.RemoteAddresses = spec.RemoteAddresses;
            rule.Profiles = ProfilesAll;
            rule.Description = spec.Description;
            rule.Enabled = true;
            rulesObj = ((dynamic)policy).Rules;
            ((dynamic)rulesObj).Add(rule);
            return true;
        }
        finally
        {
            ReleaseComObject(ruleObj);
            ReleaseComObject(rulesObj);
        }
    }

    // What the firewall holds for a rule (for tests and diagnostics): action, protocol, ports, addresses, enabled.
    internal string? Describe(string name)
    {
        string? described = null;
        ForEachRule(rule =>
        {
            string n = rule.Name;
            if (!string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
            described = $"action={(int)rule.Action} protocol={(int)rule.Protocol} ports={(string)rule.RemotePorts} addresses={(string)rule.RemoteAddresses} enabled={(bool)rule.Enabled} direction={(int)rule.Direction}";
            return false;
        });
        return described;
    }

    public int SetEnabled(IReadOnlyCollection<string> names, bool enabled)
    {
        if (names.Count == 0) return 0;
        var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ForEachRule(rule =>
        {
            string name = rule.Name;
            if (!wanted.Contains(name)) return true;
            rule.Enabled = enabled;
            done.Add(name);
            return true;
        });
        return done.Count;
    }

    public int Remove(IReadOnlyCollection<string> names)
    {
        var policy = RequirePolicy();
        if (names.Count == 0) return 0;
        object? rulesObj = null;
        try
        {
            rulesObj = ((dynamic)policy).Rules;
            dynamic rules = rulesObj;
            var removed = 0;
            foreach (var name in names)
            {
                try
                {
                    rules.Remove(name);
                    removed++;
                }
                catch
                {
                }
            }
            return removed;
        }
        finally
        {
            ReleaseComObject(rulesObj);
        }
    }

    public List<string> FindByPrefixes(IReadOnlyList<string> prefixes)
    {
        var found = new List<string>();
        if (prefixes.Count == 0) return found;
        ForEachRule(rule =>
        {
            string name = rule.Name;
            if (string.IsNullOrEmpty(name)) return true;
            foreach (var prefix in prefixes)
            {
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    found.Add(name);
                    break;
                }
            }
            return true;
        });
        return found;
    }
}
