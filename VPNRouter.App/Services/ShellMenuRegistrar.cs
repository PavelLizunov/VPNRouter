#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Serilog;

namespace VPNRouter.App.Services;

internal interface IShellMenuRegistry
{
    bool SubKeyExists(string path);
    string? GetStringValue(string path, string? valueName);
    string[] GetSubKeyNames(string path);
    void DeleteSubKeyTree(string path);
    void SetStringValue(string path, string? valueName, string value);
}

[SupportedOSPlatform("windows")]
public static class ShellMenuRegistrar
{
    private static string MenuLabel =>
        VPNRouter.Core.Localization.Strings.ShellMenuRouteLabel;

    private static string ParentLabel =>
        VPNRouter.Core.Localization.Strings.ShellMenuParentLabel;

    private static string UnrouteLabel =>
        VPNRouter.Core.Localization.Strings.ShellMenuUnrouteLabel;

    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(
        int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

    private static void NotifyShellAssocChanged()
    {
        try { SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero); }
        catch { }
    }

    public static void Register(IReadOnlyList<string>? categories = null, ILogger? logger = null)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var dir = AppContext.BaseDirectory.TrimEnd('\\');
            var gui = Path.Combine(dir, "VPNRouter.GUI.exe");
            if (!File.Exists(gui))
            {
                logger?.Debug("[ShellMenu] GUI exe not at {Path} — skip register", gui);
                return;
            }

            var appExe = Path.Combine(dir, "VPNRouter.App.exe");
            var iconSource = File.Exists(appExe) ? appExe : gui;
            var icon = $"\"{iconSource}\",0";

            ShellMenuSync.RegisterCore(
                WindowsShellMenuRegistry.Instance,
                gui,
                icon,
                MenuLabel,
                ParentLabel,
                UnrouteLabel,
                categories,
                NotifyShellAssocChanged,
                logger);
        }
        catch (Exception ex)
        {
            logger?.Warning(ex, "[ShellMenu] register failed (non-fatal)");
        }
    }

    public static void Unregister(ILogger? logger = null)
    {
        if (!OperatingSystem.IsWindows()) return;
        foreach (var cls in ShellMenuSync.FileClasses)
        {
            foreach (var key in new[] { ShellMenuSync.VerbKey, ShellMenuSync.UnverbKey })
            {
                try
                {
                    Registry.CurrentUser.DeleteSubKeyTree(
                        $@"Software\Classes\{cls}\shell\{key}",
                        throwOnMissingSubKey: false);
                }
                catch (Exception ex)
                {
                    logger?.Debug(ex, "[ShellMenu] unregister {Class}\\{Key} failed", cls, key);
                }
            }
        }
        NotifyShellAssocChanged();
        logger?.Information("[ShellMenu] unregistered context-menu verbs");
    }

    [SupportedOSPlatform("windows")]
    private sealed class WindowsShellMenuRegistry : IShellMenuRegistry
    {
        internal static readonly WindowsShellMenuRegistry Instance = new();

        public bool SubKeyExists(string path)
        {
            using var key = Registry.CurrentUser.OpenSubKey(path, writable: false);
            return key != null;
        }

        public string? GetStringValue(string path, string? valueName)
        {
            using var key = Registry.CurrentUser.OpenSubKey(path, writable: false);
            return key?.GetValue(valueName) as string;
        }

        public string[] GetSubKeyNames(string path)
        {
            using var key = Registry.CurrentUser.OpenSubKey(path, writable: false);
            return key?.GetSubKeyNames() ?? Array.Empty<string>();
        }

        public void DeleteSubKeyTree(string path) =>
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);

        public void SetStringValue(string path, string? valueName, string value)
        {
            using var key = Registry.CurrentUser.CreateSubKey(path);
            key?.SetValue(valueName, value);
        }
    }
}

internal static class ShellMenuSync
{
    internal const string VerbKey = "VPNRouterRoute";
    internal const string UnverbKey = "VPNRouterUnroute";
    internal static readonly string[] FileClasses = { "exefile", "lnkfile" };

    internal static bool RegisterCore(
        IShellMenuRegistry reg,
        string gui,
        string icon,
        string menuLabel,
        string parentLabel,
        string unrouteLabel,
        IReadOnlyList<string>? categories,
        Action notifyShell,
        ILogger? logger = null)
    {
        var cats = (categories ?? Array.Empty<string>())
            .Where(c => !string.IsNullOrWhiteSpace(c)
                && !c.Contains('"') && !c.Contains('%') && !c.Contains('\\'))
            .Select(c => c.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        bool submenu = cats.Count > 1;

        if (IsAlreadyRegistered(reg, gui, icon, menuLabel, parentLabel, unrouteLabel, cats, submenu))
        {
            logger?.Debug("[ShellMenu] verbs already match (route={Mode} + unroute) — skip rewrite",
                submenu ? $"submenu/{cats.Count}" : "flat");
            return false;
        }

        var flatRouteCmd = $"\"{gui}\" --route-app \"%1\"";
        var unrouteCmd = $"\"{gui}\" --unroute-app \"%1\"";

        foreach (var cls in FileClasses)
        {
            var verbPath = $@"Software\Classes\{cls}\shell\{VerbKey}";
            try { reg.DeleteSubKeyTree(verbPath); } catch { }

            reg.SetStringValue(verbPath, "Icon", icon);

            if (!submenu)
            {
                reg.SetStringValue(verbPath, null, menuLabel);
                reg.SetStringValue($@"{verbPath}\command", null, flatRouteCmd);
            }
            else
            {
                reg.SetStringValue(verbPath, "MUIVerb", parentLabel);
                reg.SetStringValue(verbPath, "SubCommands", string.Empty);
                for (int i = 0; i < cats.Count; i++)
                {
                    var childPath = $@"{verbPath}\shell\cmd{i:D2}";
                    reg.SetStringValue(childPath, null, cats[i]);
                    reg.SetStringValue(childPath, "Icon", icon);
                    reg.SetStringValue($@"{childPath}\command", null,
                        $"\"{gui}\" --route-app \"%1\" --category \"{cats[i]}\"");
                }
            }
        }

        foreach (var cls in FileClasses)
        {
            var unverbPath = $@"Software\Classes\{cls}\shell\{UnverbKey}";
            try { reg.DeleteSubKeyTree(unverbPath); } catch { }

            reg.SetStringValue(unverbPath, null, unrouteLabel);
            reg.SetStringValue(unverbPath, "Icon", icon);
            reg.SetStringValue($@"{unverbPath}\command", null, unrouteCmd);
        }

        notifyShell();
        logger?.Information("[ShellMenu] registered verbs (route={Mode} + unroute) on exefile + lnkfile",
            submenu ? $"submenu/{cats.Count}" : "flat");
        return true;
    }

    private static bool IsAlreadyRegistered(
        IShellMenuRegistry reg,
        string gui,
        string icon,
        string menuLabel,
        string parentLabel,
        string unrouteLabel,
        List<string> cats,
        bool submenu)
    {
        var flatRouteCmd = $"\"{gui}\" --route-app \"%1\"";
        var unrouteCmd = $"\"{gui}\" --unroute-app \"%1\"";

        foreach (var cls in FileClasses)
        {
            var verbPath = $@"Software\Classes\{cls}\shell\{VerbKey}";
            if (!reg.SubKeyExists(verbPath)) return false;
            if (!string.Equals(reg.GetStringValue(verbPath, "Icon"), icon, StringComparison.Ordinal))
                return false;

            var subKeys = reg.GetSubKeyNames(verbPath);
            if (!submenu)
            {
                if (subKeys.Length != 1 || !string.Equals(subKeys[0], "command", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (!string.Equals(reg.GetStringValue(verbPath, null), menuLabel, StringComparison.Ordinal))
                    return false;
                if (reg.GetStringValue(verbPath, "MUIVerb") != null || reg.GetStringValue(verbPath, "SubCommands") != null)
                    return false;
                if (!string.Equals(reg.GetStringValue($@"{verbPath}\command", null), flatRouteCmd, StringComparison.Ordinal))
                    return false;
            }
            else
            {
                if (subKeys.Length != 1 || !string.Equals(subKeys[0], "shell", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (reg.GetStringValue(verbPath, null) != null)
                    return false;
                if (!string.Equals(reg.GetStringValue(verbPath, "MUIVerb"), parentLabel, StringComparison.Ordinal))
                    return false;
                if (!string.Equals(reg.GetStringValue(verbPath, "SubCommands"), string.Empty, StringComparison.Ordinal))
                    return false;

                var shellPath = $@"{verbPath}\shell";
                var childKeys = reg.GetSubKeyNames(shellPath);
                if (childKeys.Length != cats.Count)
                    return false;

                for (int i = 0; i < cats.Count; i++)
                {
                    var childPath = $@"{shellPath}\cmd{i:D2}";
                    if (!reg.SubKeyExists(childPath))
                        return false;
                    if (!string.Equals(reg.GetStringValue(childPath, null), cats[i], StringComparison.Ordinal))
                        return false;
                    if (!string.Equals(reg.GetStringValue(childPath, "Icon"), icon, StringComparison.Ordinal))
                        return false;
                    if (!string.Equals(reg.GetStringValue($@"{childPath}\command", null),
                        $"\"{gui}\" --route-app \"%1\" --category \"{cats[i]}\"", StringComparison.Ordinal))
                        return false;
                }
            }

            var unverbPath = $@"Software\Classes\{cls}\shell\{UnverbKey}";
            if (!reg.SubKeyExists(unverbPath)) return false;
            var unSubKeys = reg.GetSubKeyNames(unverbPath);
            if (unSubKeys.Length != 1 || !string.Equals(unSubKeys[0], "command", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.Equals(reg.GetStringValue(unverbPath, null), unrouteLabel, StringComparison.Ordinal))
                return false;
            if (!string.Equals(reg.GetStringValue(unverbPath, "Icon"), icon, StringComparison.Ordinal))
                return false;
            if (!string.Equals(reg.GetStringValue($@"{unverbPath}\command", null), unrouteCmd, StringComparison.Ordinal))
                return false;
        }

        return true;
    }
}
