using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace VPNRouter.Core.Services;

internal enum AssistantRouteGoal
{
    GamesDirect,
    RussianSitesDirect,
}

internal static class AssistantRouteGoalParser
{
    private const string Games = @"(?:все )?игры";
    private const string Region = @"(?:российские|русские|ру|ru|рф)";
    private const string Sites = @"(?:все )?(?:" + Region + @" (?:веб-?)?сайты|сайты " + Region + @")";
    private const string Traffic = @"(?:российского трафика|русского трафика|российский трафик|русский трафик|ру трафик)";
    private const string RuDirect = @"(?:напрямую|(?:вне|мимо|без|в обход|не через) (?:впн|vpn))";
    private const string EnDirect = @"(?:direct(?:ly)?|(?:outside(?: of)?|around|without|bypassing) (?:the )?vpn)";
    private const string EnSites = @"(?:all )?(?:russian|ru) (?:sites|websites)";
    private const string RuStart = @"(?:(?:пустить|пусти|сделать|сделай|направить|направь|отправить|отправь|оставить|оставь) |(?:хочу,? чтобы|пусть) )?";
    private const string RuMotion = @"(?: (?:шли|идут|пойдут|работали|работают|открывались|открываются))? ";
    private const string EnStart = @"(?:(?:send|route|put|keep|make|move|set|let|i want) )?";

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex GamesRu = Command(RuStart + Games + RuMotion + RuDirect +
        @"|(?:убери|убрать|исключи|исключить) " + Games + @" из (?:впн|vpn)|обход (?:впн|vpn) для (?:всех )?игр");
    private static readonly Regex GamesEn = Command(EnStart + @"(?:all )?games (?:(?:to )?(?:go|run|connect) )?" + EnDirect +
        @"|bypass (?:the )?vpn for (?:all )?games|(?:all )?games bypass (?:the )?vpn");
    private static readonly Regex SitesRu = Command(RuStart + Sites + RuMotion + RuDirect +
        @"|(?:убери|убрать|исключи|исключить) " + Sites + @" из (?:впн|vpn)|(?:(?:включи|включить|сделай|сделать) )?обход (?:" +
        Traffic + @"|" + Sites + @")|" + RuStart + Traffic + " " + RuDirect);
    private static readonly Regex SitesEn = Command(EnStart + EnSites + @" (?:(?:to )?(?:open|go) )?" + EnDirect +
        @"|bypass (?:the )?vpn for " + EnSites + @"|" + EnSites + @" bypass (?:the )?vpn" +
        @"|(?:turn on|enable|activate) (?:the )?(?:russian|ru) (?:traffic )?bypass|(?:russian|ru) traffic " + EnDirect);

    internal static AssistantRouteGoal? Parse(string goal)
    {
        if (string.IsNullOrWhiteSpace(goal) || goal.Length > 384 || goal.Any(char.IsControl)) return null;
        string command = Whitespace.Replace(goal.Trim(), " ");
        if (command.EndsWith('.') || command.EndsWith('!')) command = command[..^1].TrimEnd();
        if (GamesRu.IsMatch(command) || GamesEn.IsMatch(command))
            return AssistantRouteGoal.GamesDirect;
        if (SitesRu.IsMatch(command) || SitesEn.IsMatch(command))
            return AssistantRouteGoal.RussianSitesDirect;
        return null;
    }

    private static Regex Command(string body) => new(@"\A(?:(?:пожалуйста|please),? )?(?:" + body + @")(?:,? (?:пожалуйста|please))?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
}
