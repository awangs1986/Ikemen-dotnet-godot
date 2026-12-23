// Ikemen GO v1.0.0 motif.go: MotifWin.initResultsVariant, step and draw.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

/// <summary>The Screenpack's result caption, actor states and UI clock for a completed run.</summary>
public sealed record ScreenpackMatchResults(string Background, ScreenpackFooterText Caption,
    ScreenpackFooterOverlay Overlay, ScreenpackTitleFades Fades, bool CharacterSounds, string CancelKeys,
    int ShowTime, int CaptionTime, int StateTime, int[] Player1States, int[] Player2States)
{
    public IReadOnlyList<IReadOnlyList<int>> FirstPartnerStates { get; init; } = [];
    public IReadOnlyList<IReadOnlyList<int>> SecondPartnerStates { get; init; } = [];

    public static ScreenpackMatchResults? LoadSurvival(DesktopStartupPlan startup, int wins, bool lost) =>
        LoadSurvival(startup, wins, lost, online: false);

    public static ScreenpackMatchResults? LoadSurvival(DesktopStartupPlan startup, int wins, bool lost, bool online) =>
        Load(startup, online ? "netplaysurvivalcoop" : "survival", "Survival Results Screen",
            "Rounds survived: %i", lost, qualified: false,
            (caption, ranking) =>
            {
                if (!ranking.Equals("win", StringComparison.OrdinalIgnoreCase)) return caption;
                int argument = 0;
                return Regex.Replace(caption, "%%|%[id]", match => match.Value == "%%" ? "%" : (++argument switch
                {
                    1 => wins.ToString(CultureInfo.InvariantCulture),
                    2 => lost ? "1" : "0",
                    _ => "%!d(MISSING)",
                }));
            }, defaultRanking: "win", useWinScreenFallback: online);

    /// <summary>Uses the completed online run for the results variant, win pose and clear statistics.</summary>
    public static ScreenpackMatchResults? LoadOnlineSurvival(DesktopStartupPlan startup, CampaignRunStatistics run,
        int matchNumber, bool lost, out bool cleared) =>
        LoadSurvivalRun(startup, "netplaysurvivalcoop", run, matchNumber, lost, out cleared);

    /// <summary>Resolves the actual run's result caption and clear and ranking conditions.</summary>
    public static ScreenpackMatchResults? LoadSurvivalRun(DesktopStartupPlan startup, string mode, CampaignRunStatistics run,
        int matchNumber, bool lost, out bool cleared)
    {
        const string defaultSection = "Survival Results Screen";
        bool online = mode == "netplaysurvivalcoop";
        var winScreen = new Fields(null, startup.Motif, "Win Screen", startup.Language);
        var ranking = new Fields(null, startup.Motif, "Hiscore Info", startup.Language);
        string section = (winScreen.Value("results." + mode) ?? (online ? "Win Screen" : defaultSection)).Trim();
        var fields = new Fields(null, startup.Motif, section, startup.Language);
        bool variant = HasResultsVariant(section, fields, defaultSection);
        int defaultRounds = section.Equals(defaultSection, StringComparison.OrdinalIgnoreCase) ? 5 : 0;
        int roundsToWin = variant ? fields.Integer("roundstowin", defaultRounds) : 0;
        bool reachedTarget = roundsToWin > 0 && matchNumber >= roundsToWin;
        cleared = !lost || reachedTarget;
        bool usesWinRanking = (ranking.Value("ranking." + mode) ?? "win").Trim().Equals("win", StringComparison.OrdinalIgnoreCase);
        bool qualified = variant && (!usesWinRanking || reachedTarget) && run.WouldRank(cleared);
        return Load(startup, mode, defaultSection, "Rounds survived: %i", lost, qualified,
            (caption, rankingType) => FormatRun(caption, rankingType, run), defaultRanking: "win", useWinScreenFallback: online);
    }

    public static ScreenpackMatchResults? LoadTimeAttack(DesktopStartupPlan startup, int elapsed, bool qualified) =>
        Load(startup, "timeattack", "Time Attack Results Screen", "Clear Time: %m:%s.%x", false, qualified,
            (caption, ranking) => ranking.Equals("time", StringComparison.OrdinalIgnoreCase)
                ? FormatTime(caption, elapsed / 60d) : caption, defaultRanking: "time");

    public static ScreenpackMatchResults? LoadArcade(DesktopStartupPlan startup, CampaignRunStatistics run, bool cleared) =>
        LoadArcade(startup, run, cleared, "arcade");

    public static ScreenpackMatchResults? LoadArcade(DesktopStartupPlan startup, CampaignRunStatistics run, bool cleared, string mode) =>
        Load(startup, mode, "Win Screen", "Congratulations!", !cleared, run.WouldRank(cleared),
            (caption, ranking) => FormatRun(caption, ranking, run), defaultRanking: "score", useWinScreenFallback: cleared);

    private const string ResultsSuffix = " Results Screen";

    private static bool HasResultsVariant(string section, Fields fields, string defaultSection) =>
        section.EndsWith(ResultsSuffix, StringComparison.OrdinalIgnoreCase) &&
        (fields.Contains("enabled") ? fields.Flag("enabled") : section.Equals(defaultSection, StringComparison.OrdinalIgnoreCase));

    private static string FormatRun(string caption, string ranking, CampaignRunStatistics run) =>
        ranking.Trim().ToLowerInvariant() switch
        {
            "score" => FormatIntegers(caption, run.Score),
            "time" => FormatTime(caption, run.ElapsedTicks / 60d),
            "win" => FormatIntegers(caption, run.Wins, run.Losses),
            _ => caption,
        };

    private static ScreenpackMatchResults? Load(DesktopStartupPlan startup, string mode, string defaultSection,
        string defaultCaption, bool lost, bool qualified, Func<string, string, string> format, string defaultRanking,
        bool useWinScreenFallback = false)
    {
        var winScreen = new Fields(null, startup.Motif, "Win Screen", startup.Language);
        string section = (winScreen.Value("results." + mode) ?? (useWinScreenFallback ? "Win Screen" : defaultSection)).Trim();
        var fields = new Fields(null, startup.Motif, section, startup.Language);
        bool variant = HasResultsVariant(section, fields, defaultSection);
        if (!variant)
        {
            if ((!useWinScreenFallback && (mode != "arcade" || lost)) ||
                winScreen.Contains("enabled") && !winScreen.Flag("enabled")) return null;
            section = "Win Screen";
            fields = winScreen;
        }
        else if (mode != "arcade" && !lost && winScreen.Contains("enabled") && !winScreen.Flag("enabled"))
            return null;

        var files = new Fields(null, startup.Motif, "Files", startup.Language);
        var info = new Fields(null, startup.Motif, "Info", startup.Language);
        Vector2 fallbackSize = new(320, 240);
        var localSize = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", fallbackSize), fallbackSize);
        string text = variant ? "winstext" : "wintext";
        var defaultFont = new ScreenpackMenuFont(true, 0, variant ? "jg.fnt" : "f-6x9.def", 0, 0, 255, 255, 255, 255, -1);
        var style = ScreenpackMenuStyle.ReadText(fields, files, text, localSize, new(159, 70), defaultFont);
        string caption = fields.Value(text + ".text") ?? (variant ? defaultCaption : "Congratulations!");
        if (variant)
        {
            var ranking = new Fields(null, startup.Motif, "Hiscore Info", startup.Language);
            caption = format(caption, ranking.Value("ranking." + mode) ?? defaultRanking);
        }

        var overlaySize = ScreenpackMenuStyle.PositiveSize(fields.IntegerVector("overlay.localcoord", localSize), localSize);
        var color = fields.Parts("overlay.col");
        var alpha = fields.Parts("overlay.alpha");
        var overlay = new ScreenpackFooterOverlay(overlaySize, fields.Window("overlay.window"),
            ReadChannel(color, 0, 0), ReadChannel(color, 1, 0), ReadChannel(color, 2, 0),
            ReadChannel(alpha, 0, 0), ReadChannel(alpha, 1, 128), fields.Integer("overlay.layerno", 1));
        var fades = ScreenpackTitleFades.Load(startup, section);
        if (!fields.Contains("fadein.time")) fades = fades with { Enter = fades.Enter with { Time = 32 } };
        if (!fields.Contains("fadeout.time")) fades = fades with { Leave = fades.Leave with { Time = 64 } };

        string background = variant ? section[..^ResultsSuffix.Length].Replace(" ", "", StringComparison.Ordinal) + "resultsbg" : "winbg";
        bool winPose = variant && qualified;
        string stateKey = winPose ? "win.state" : "state";
        int[] firstStates = States("p1." + stateKey, winPose || !variant ? [180] : [175, 170]);
        int[] secondStates = States("p2." + stateKey, []);
        return new(background, new(caption, style with { Layer = fields.Integer(text + ".layerno", 2) }),
            overlay, fades, fields.Flag("sounds.enabled"), fields.Value("cancel.key") ?? "a, b, c, x, y, z, s",
            fields.Integer(variant ? "show.time" : "pose.time", 300), fields.Integer(text + ".displaytime", 0),
            fields.Integer("state.time", 0), firstStates, secondStates)
        {
            FirstPartnerStates = PartnerStates(3, firstStates),
            SecondPartnerStates = PartnerStates(4, secondStates),
        };

        // An omitted partner list inherits its side's leader list. An explicit empty list disables that actor.
        IReadOnlyList<IReadOnlyList<int>> PartnerStates(int first, int[] leaderStates) => Enumerable.Range(0, 3)
            .Select(member => (IReadOnlyList<int>)States($"p{first + member * 2}.{stateKey}", leaderStates))
            .ToArray();

        int[] States(string key, int[] fallback) => fields.Contains(key)
            ? fields.Parts(key).Where(part => part.Length > 0)
                .Select(part => int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : 0)
                .ToArray()
            : fallback;
    }

    private static string FormatIntegers(string text, params int[] values)
    {
        int argument = 0;
        return Regex.Replace(text, @"%%|%([0-9]*)[di]", field =>
        {
            if (field.Value == "%%") return "%";
            if (argument >= values.Length) return "%!d(MISSING)";
            string width = field.Groups[1].Value;
            int count = int.TryParse(width, CultureInfo.InvariantCulture, out int size) && size <= 4096 ? size : 0;
            return values[argument++].ToString(CultureInfo.InvariantCulture).PadLeft(count, width.StartsWith('0') ? '0' : ' ');
        });
    }

    public static string FormatTime(string text, double seconds)
    {
        int whole = (int)seconds;
        return text.Replace("%h", (whole / 3600).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%m", (whole / 60 % 60).ToString("D2", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%s", (whole % 60).ToString("D2", CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%x", ((int)((seconds - whole) * 100)).ToString("D2", CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private static byte ReadChannel(string[] parts, int index, int fallback) =>
        index < parts.Length && int.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? (byte)Math.Clamp(value, 0, 255) : (byte)fallback;
}
