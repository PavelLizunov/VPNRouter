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
        void Add([In] INetFwRuleName rule);

        [DispId(3)]
        void Remove([In, MarshalAs(UnmanagedType.BStr)] string name);

        [DispId(4)]
        INetFwRuleName Item([In, MarshalAs(UnmanagedType.BStr)] string name);

        [DispId(-4)]
        object NewEnum
        {
            [return: MarshalAs(UnmanagedType.IUnknown)]
            get;
        }
    }

    // Exact netfw.idl prefix for INetFwRule (IID AF230D27-BABA-4E42-ACED-F524F22CFCE2):
    // slot 0..6 = IUnknown + IDispatch; slot 7 = [propget, id(1)] HRESULT Name([out, retval] BSTR *name).
    // Calling get_Name directly via vtable avoids per-rule DLR dispatch during full ruleset scans.
    [ComImport]
    [Guid("AF230D27-BABA-4E42-ACED-F524F22CFCE2")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface INetFwRuleName
    {
        [DispId(1)]
        string? Name
        {
            [return: MarshalAs(UnmanagedType.BStr)]
            get;
        }
    }

    // Keep an RCW alive until its last operation finishes. Each COM property read
    // returns one reference. Other components may still share the wrapper.
    private readonly object _sync = new();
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
        lock (_sync)
        {
            var policy = _policy;
            _policy = null;
            Release(policy);
        }
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
            Marshal.ReleaseComObject(value);
    }

    private T WithRules<T>(Func<object, T> action)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_policy is null, this);
            object rules = ((dynamic)_policy).Rules;
            try { return action(rules); }
            finally { Release(rules); }
        }
    }

    private bool Add(Action<dynamic> configure) => WithRules(rules =>
    {
        object rule = Activator.CreateInstance(_ruleType)!;
        try
        {
            configure(rule);
            ((dynamic)rules).Add((dynamic)rule);
            return true;
        }
        finally { Release(rule); }
    });

    public bool AddOutboundBlockRule(string name, string programPath, bool enabled, string description) =>
        Add(rule =>
        {
            rule.Name = name;
            rule.ApplicationName = programPath;
            rule.Direction = DirectionOut;
            rule.Action = ActionBlock;
            rule.Profiles = ProfilesAll;
            rule.Description = description;
            rule.Enabled = enabled;
        });

    public bool AddRule(FirewallRuleSpec spec) => Add(rule =>
    {
        rule.Name = spec.Name;
        rule.Direction = DirectionOut;
        rule.Action = spec.Allow ? ActionAllow : ActionBlock;
        rule.Protocol = spec.Protocol.Equals("TCP", StringComparison.OrdinalIgnoreCase) ? 6 : 17;
        rule.RemotePorts = spec.RemotePorts;
        rule.RemoteAddresses = spec.RemoteAddresses;
        rule.Profiles = ProfilesAll;
        rule.Description = spec.Description;
        rule.Enabled = true;
    });

    // The delegate and its arguments are statically typed. Dynamic invocation
    // here can compile a new call site for each individual firewall rule.
    private static bool Visit(object rule, Func<object, string?, bool> visit)
    {
        try
        {
            string? name = rule is INetFwRuleName typed ? typed.Name : (string?)((dynamic)rule).Name;
            return visit(rule, name);
        }
        finally { Release(rule); }
    }

    private static void ReadSnapshot(IEnumVARIANT snapshot, Func<object, string?, bool> visit)
    {
        var item = new object[1];
        var fetched = Marshal.AllocCoTaskMem(sizeof(int));
        try
        {
            while (true)
            {
                Marshal.WriteInt32(fetched, 0);
                int hr = snapshot.Next(1, item, fetched);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                if (Marshal.ReadInt32(fetched) == 0) break;
                var rule = item[0];
                item[0] = null!;
                if (rule is not null && !Visit(rule, visit)) break;
                if (hr != 0) break;
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(fetched);
            Release(item[0]);
        }
    }

    // The ordinary IEnumerable wrapper holds a native snapshot until finalization.
    // Request the snapshot directly and release it even when a visitor stops early.
    internal bool LastScanUsedNativeSnapshot { get; private set; }

    private void ForEachRule(Func<object, string?, bool> visit) => WithRules(rules =>
    {
        LastScanUsedNativeSnapshot = false;
        object? snapshot = null;
        try
        {
            if (rules is INetFwRulesDual dual)
            {
                try { snapshot = dual.NewEnum; }
                catch (COMException) { /* Older providers can still expose IEnumerable. */ }
            }
            if (snapshot is IEnumVARIANT native)
            {
                LastScanUsedNativeSnapshot = true;
                ReadSnapshot(native, visit);
            }
            else
            {
                foreach (object rule in (IEnumerable)rules)
                    if (rule is not null && !Visit(rule, visit)) break;
            }
        }
        finally { Release(snapshot); }
        return true;
    });

    internal string? Describe(string name)
    {
        string? description = null;
        ForEachRule((value, ruleName) =>
        {
            if (!string.Equals(ruleName, name, StringComparison.OrdinalIgnoreCase)) return true;
            dynamic rule = value;
            description = $"action={(int)rule.Action} protocol={(int)rule.Protocol} ports={(string)rule.RemotePorts} addresses={(string)rule.RemoteAddresses} enabled={(bool)rule.Enabled} direction={(int)rule.Direction}";
            return false;
        });
        return description;
    }

    public int SetEnabled(IReadOnlyCollection<string> names, bool enabled)
    {
        if (names.Count == 0)
        {
            lock (_sync) ObjectDisposedException.ThrowIf(_policy is null, this);
            return 0;
        }
        var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ForEachRule((rule, name) =>
        {
            if (name is null || !wanted.Contains(name)) return true;
            ((dynamic)rule).Enabled = enabled;
            done.Add(name);
            return true;
        });
        return done.Count;
    }

    public int Remove(IReadOnlyCollection<string> names) => WithRules(rules =>
    {
        var removed = 0;
        foreach (var name in names)
        {
            try
            {
                ((dynamic)rules).Remove(name);
                removed++;
            }
            catch (Exception ex) when (ex.HResult == unchecked((int)0x80070002))
            {
                // A missing rule already satisfies the requested removal.
            }
        }
        return removed;
    });

    public List<string> FindByPrefixes(IReadOnlyList<string> prefixes)
    {
        var found = new List<string>();
        ForEachRule((_, name) =>
        {
            if (string.IsNullOrEmpty(name)) return true;
            for (int i = 0; i < prefixes.Count; i++)
            {
                if (!name.StartsWith(prefixes[i], StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(name);
                break;
            }
            return true;
        });
        return found;
    }
}
