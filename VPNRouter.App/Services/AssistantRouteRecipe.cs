using VPNRouter.Core.Models;
using VPNRouter.Core.Services;
using Strings = VPNRouter.Core.Localization.Strings;

namespace VPNRouter.App.Services;

internal enum AssistantRouteRecipeKind
{
    GamesDirect,
    RussianSitesDirect,
}

internal sealed record AssistantRouteRecipe(AssistantRouteRecipeKind Kind)
{
    internal static bool SupportsGameDetection => OperatingSystem.IsWindows();

    internal static AssistantRouteRecipe? Parse(string goal) => AssistantRouteGoalParser.Parse(goal) switch
    {
        AssistantRouteGoal.GamesDirect => new(AssistantRouteRecipeKind.GamesDirect),
        AssistantRouteGoal.RussianSitesDirect => new(AssistantRouteRecipeKind.RussianSitesDirect),
        _ => null,
    };

    internal static IReadOnlyList<string> ReadDetectedGameProcesses(CancellationToken ct) =>
        SteamLibraryScanner.FindInstalledGames(ct).Select(game => game.ProcessName).ToArray();

    private static IReadOnlyList<string> NormalizeDetectedGames(IEnumerable<string> names)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string raw in names)
        {
            string name = (raw ?? string.Empty).Trim();
            if (!ValidProcessName(name) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
            if (seen.Add(name)) result.Add(name);
        }
        result.Sort(StringComparer.OrdinalIgnoreCase);
        return result;
    }

    internal static AssistantRoutePlanResult PlanGames(AppSettings saved, IReadOnlyList<string> detected,
        string splitProfile, AcceptedTunnelInfo? session)
    {
        var names = NormalizeDetectedGames(detected);
        if (names.Count == 0) return AssistantRoutePlanResult.Fail(Strings.AssistantGamesNotFound);

        var savedApp = saved.App;
        bool wasFull = string.Equals(savedApp.RoutingMode, "full", StringComparison.OrdinalIgnoreCase);
        bool wasExclude = !wasFull
            && string.Equals(savedApp.RoutingAppsMode, "exclude", StringComparison.OrdinalIgnoreCase);
        bool wasInclude = !wasFull && !wasExclude;
        var existing = savedApp.RoutingAppsExclude ?? [];

        var candidate = SettingsLoader.Copy(saved);
        candidate.App.RoutingMode = "split";
        if (wasFull) candidate.ActiveProfile = splitProfile;
        candidate.App.RoutingAppsMode = "exclude";
        var detectedNames = names.ToDictionary(name => name, StringComparer.OrdinalIgnoreCase);
        var remaining = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var exclusions = new List<string>();
        foreach (string previous in existing)
        {
            if (detectedNames.TryGetValue(previous, out var actual))
            {
                if (remaining.Remove(actual)) exclusions.Add(actual);
            }
            else
            {
                exclusions.Add(previous);
            }
        }
        exclusions.AddRange(names.Where(remaining.Contains));
        if (wasExclude && existing.SequenceEqual(exclusions) && (session == null || session.RoutesGamesDirect(names)))
            return AssistantRoutePlanResult.Fail(Strings.AssistantGamesAlreadySet);

        candidate.App.RoutingAppsExclude = exclusions;
        var previousExceptions = ConfigGenerator.ResolveEffectiveAppProcesses([], candidate)
            .Where(name => !detectedNames.ContainsKey(name)).ToArray();
        var preview = Strings.AssistantGamesPreview(names, previousExceptions, wasFull, wasInclude, session != null);
        return AssistantRoutePlanResult.Ready(new AssistantRoutePlan(candidate, preview, names));
    }

    internal static AssistantRoutePlanResult PlanRussianSites(AppSettings saved, bool ruleSetsAvailable,
        AcceptedTunnelInfo? session)
    {
        if (saved.App.BypassRussianTraffic && (session == null || session.RoutesRussianTrafficDirect()))
            return AssistantRoutePlanResult.Fail(session != null || ruleSetsAvailable
                ? Strings.AssistantRuAlreadyOn : Strings.AssistantRuRuleSetsPending);

        var candidate = SettingsLoader.Copy(saved);
        candidate.App.BypassRussianTraffic = true;
        return AssistantRoutePlanResult.Ready(new AssistantRoutePlan(candidate,
            Strings.AssistantRuPreview(session != null, ruleSetsAvailable), []));
    }

    internal static string CompletedMessage(AssistantRouteRecipeKind kind, bool connected, bool keptNewerSettings) =>
        keptNewerSettings
            ? (connected ? Strings.AssistantRecipeAppliedKeptNewer : Strings.AssistantRecipeSavedKeptNewer)
            : kind switch
            {
                AssistantRouteRecipeKind.GamesDirect => connected
                    ? Strings.AssistantGamesApplied : Strings.AssistantGamesSaved,
                _ => connected ? Strings.AssistantRuApplied : Strings.AssistantRuSaved,
            };

    private static bool ValidProcessName(string name) => name.Length is > 4 and <= 255
        && name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0
        && !name.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);
}

internal sealed record AssistantRoutePlan(AppSettings Candidate, string Preview,
    IReadOnlyList<string> VerifiedProcesses);

internal sealed record AssistantRoutePlanResult(AssistantRoutePlan? Plan, string? Message)
{
    internal static AssistantRoutePlanResult Ready(AssistantRoutePlan plan) => new(plan, null);
    internal static AssistantRoutePlanResult Fail(string message) => new(null, message);
}
