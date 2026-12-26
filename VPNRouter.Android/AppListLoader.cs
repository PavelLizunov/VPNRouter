using System;
using System.Collections.Generic;
using System.Linq;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.Util;
using Avalonia.Media.Imaging;
using VPNRouter.Core.Models;

namespace VPNRouter.Android;

internal static class AppListLoader
{
    private const string LogTag = "VPNRouter.AppList";

    public sealed class AppEntry
    {
        public string PackageName { get; set; } = string.Empty;
        public string Label       { get; set; } = string.Empty;
        public Bitmap? IconBitmap { get; set; }
        public bool IsSystem      { get; set; }
    }

    public static List<AppEntry> ListUserApps()
    {
        return Load(includeSystem: false, curatedHintAllowlist: AndroidCategoryDefaults.AllBuiltInPackages());
    }

    public static List<AppEntry> ListAllApps()
    {
        return Load(includeSystem: true, curatedHintAllowlist: null);
    }

    internal static string[] FindSharedUidPackages(string mode, IEnumerable<string> packages)
    {
        var ctx = Application.Context;
        if (ctx?.PackageManager is not { } pm || ctx.PackageName is not { } ownPackage) return [];

        int? PackageUid(string packageName)
        {
            try { return pm.GetApplicationInfo(packageName, 0)?.Uid; }
            catch (PackageManager.NameNotFoundException) { return null; }
        }

        return AndroidPerAppPolicy.FindSharedUidPackages(mode, packages, ownPackage,
            PackageUid, uid => pm.GetPackagesForUid(uid));
    }

    private static List<AppEntry> Load(bool includeSystem, HashSet<string>? curatedHintAllowlist)
    {
        var ctx = Application.Context ?? throw new InvalidOperationException("Android context unavailable.");
        var pm = ctx.PackageManager ?? throw new InvalidOperationException("Package manager unavailable.");

        var merged = new Dictionary<string, ApplicationInfo>(StringComparer.OrdinalIgnoreCase);
        bool queried = false;
        int matchAllCount = 0;
        int launcherCount = 0;
        int launcherUnique = 0;

        try
        {
            var apps = pm.GetInstalledApplications(PackageInfoFlags.MatchAll);
            if (apps is not null)
            {
                matchAllCount = apps.Count;
                foreach (var info in apps)
                {
                    var pkg = info.PackageName;
                    if (string.IsNullOrEmpty(pkg)) continue;
                    merged[pkg] = info;
                }
                queried = true;
            }
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"GetInstalledApplications failed: {ex.GetType().Name}: {ex.Message}");
        }

        try
        {
            using var launcherIntent = new Intent(Intent.ActionMain);
            launcherIntent.AddCategory(Intent.CategoryLauncher);
            var resolved = pm.QueryIntentActivities(launcherIntent, PackageInfoFlags.MatchAll);
            if (resolved is not null)
            {
                launcherCount = resolved.Count;
                foreach (var ri in resolved)
                {
                    var pkg = ri?.ActivityInfo?.PackageName;
                    if (string.IsNullOrEmpty(pkg)) continue;
                    if (merged.ContainsKey(pkg)) continue;
                    var info = ri!.ActivityInfo!.ApplicationInfo;
                    if (info is null) continue;
                    merged[pkg] = info;
                    launcherUnique++;
                }
                queried = true;
            }
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"QueryIntentActivities failed: {ex.GetType().Name}: {ex.Message}");
        }

        // A successful, empty scan is valid. Two failed queries must leave Done disabled.
        if (!queried) throw new InvalidOperationException("Could not enumerate installed apps.");

        Log.Info(LogTag,
            $"AppListLoader.Load(includeSystem={includeSystem}): " +
            $"MatchAll={matchAllCount}, Launcher={launcherCount} " +
            $"(+{launcherUnique} unique), merged={merged.Count}");

        var ownPackage = ctx.PackageName ?? string.Empty;
        var result = new List<AppEntry>(merged.Count);
        foreach (var info in merged.Values)
        {
            if (info.PackageName == ownPackage) continue;

            var isSystem = (info.Flags & ApplicationInfoFlags.System) != 0;
            if (isSystem && !includeSystem)
            {
                if (curatedHintAllowlist is null
                    || string.IsNullOrEmpty(info.PackageName)
                    || !curatedHintAllowlist.Contains(info.PackageName))
                    continue;
            }

            string label;
            try
            {
                label = pm.GetApplicationLabel(info)?.ToString() ?? info.PackageName;
            }
            catch
            {
                label = info.PackageName ?? "(unknown)";
            }

            Drawable? icon = null;
            try
            {
                icon = pm.GetApplicationIcon(info);
            }
            catch
            {
            }

            var pkgName = info.PackageName ?? string.Empty;
            Bitmap? iconBitmap = null;
            if (!string.IsNullOrEmpty(pkgName))
            {
                try
                {
                    iconBitmap = AppIconCache.GetOrConvert(pkgName, icon);
                }
                catch
                {
                    iconBitmap = null;
                }
            }

            result.Add(new AppEntry
            {
                PackageName = pkgName,
                Label = label,
                IconBitmap = iconBitmap,
                IsSystem = isSystem,
            });
        }

        return result.OrderBy(a => a.Label, System.StringComparer.OrdinalIgnoreCase).ToList();
    }
}
