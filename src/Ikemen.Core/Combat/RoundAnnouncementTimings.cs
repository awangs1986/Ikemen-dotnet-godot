// Ikemen GO v1.0.0 fightscreen.go: readFightScreenRound and common.go: AnimTextSnd.End.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Globalization;
using System.Linq;
using Ikemen.Core.Animation;
using Ikemen.Core.Content;

namespace Ikemen.Core.Combat;

internal readonly record struct RoundAnnouncementCue(int Start, int Sound, int? DisplayLength, int AnimationLength)
{
    internal bool Ended(int elapsed, int animationSteps) => DisplayLength is { } duration
        ? (long)elapsed - Start + 1 >= duration
        : AnimationLength >= 0 && animationSteps >= AnimationLength;
}

internal readonly record struct RoundResultCues(RoundAnnouncementCue Win,
    RoundAnnouncementCue? AiWin, RoundAnnouncementCue? AiLose);

internal readonly record struct RoundResultStyle(string PlayerPrefix, string SharedPrefix, string BodyPrefix, bool Declared)
{
    internal const int MaxTeamSize = 4;

    internal static RoundResultStyle Read(CharacterSection round, string kind, int side, int size)
    {
        var style = Find(side, size);
        // The original loads P1 and then P2, copying the whole two-member result when a larger
        // body is absent. A missing P2 body can replace P1's art while leaving its AI flag set.
        if (size <= 2 || (style.Declared && (side == 1 || Find(1, size).Declared))) return style;
        var fallback = Find(side, 2);
        return fallback with { Declared = style.Declared || fallback.Declared };

        RoundResultStyle Find(int player, int members)
        {
            string shared = members == 1 ? kind : kind + members.ToString(CultureInfo.InvariantCulture);
            string specific = (player == 0 ? "p1." : "p2.") + shared;
            bool hasPlayerBody = HasBody(specific);
            return new(specific, shared, hasPlayerBody ? specific : shared, hasPlayerBody || HasBody(shared));
        }

        bool HasBody(string prefix) => round.Get(prefix + ".text") is not null ||
            round.Get(prefix + ".anim") is not null || round.Get(prefix + ".spr") is not null;
    }
}

internal sealed record RoundAnnouncementTimings(RoundAnnouncementCue Fight, RoundAnnouncementCue Knockout,
    RoundAnnouncementCue DoubleKnockout, RoundAnnouncementCue TimeOver,
    RoundResultCues[] Player1, RoundResultCues[] Player2, RoundAnnouncementCue Draw, bool ShowDoubleKnockoutDraw)
{
    private static readonly RoundResultCues[] EmptyResults = new RoundResultCues[RoundResultStyle.MaxTeamSize];
    internal static RoundAnnouncementTimings Default { get; } = new(default, default, default, default,
        EmptyResults, EmptyResults, default, false);

    public bool Equals(RoundAnnouncementTimings? other) => other is not null &&
        Fight == other.Fight && Knockout == other.Knockout && DoubleKnockout == other.DoubleKnockout &&
        TimeOver == other.TimeOver && Draw == other.Draw && ShowDoubleKnockoutDraw == other.ShowDoubleKnockoutDraw &&
        Player1.AsSpan().SequenceEqual(other.Player1) && Player2.AsSpan().SequenceEqual(other.Player2);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Fight);
        hash.Add(Knockout);
        hash.Add(DoubleKnockout);
        hash.Add(TimeOver);
        hash.Add(Draw);
        hash.Add(ShowDoubleKnockoutDraw);
        foreach (var result in Player1) hash.Add(result);
        foreach (var result in Player2) hash.Add(result);
        return hash.ToHashCode();
    }

    internal RoundResultCues ResultFor(int side, int size) => (side == 0 ? Player1 : Player2)[size - 1];

    internal static RoundAnnouncementTimings Read(CharacterSection? round, CharacterSection? info, AirActionTable actions)
    {
        if (round is null) return Default;
        var (major, minor, _) = CharacterIni.ReadIkemenVersion(info?.Get("ikemenversion")?.Text);
        int legacyDelay = major == 0 && minor == 0 ? 10 : 0;
        int koTime = ReadInt("ko.time", 0), koSound = ReadInt("ko.sndtime", koTime);
        int winTime = ReadInt("win.time", 0), winSound = ReadInt("win.sndtime", winTime);
        int fightTime = ReadInt("fight.time", 0);
        return new(ReadCue("fight", fightTime, ReadInt("fight.sndtime", fightTime), endOnHold: true),
            ReadFinish("ko"), ReadFinish("dko"), ReadFinish("to"),
            TeamResults(0), TeamResults(1), ReadCue("draw", winTime, winSound),
            ReadInt("dko.showdraw", 0) != 0);

        RoundAnnouncementCue ReadFinish(string prefix) =>
            ReadCue(prefix, ReadInt(prefix + ".time", koTime) + legacyDelay,
                ReadInt(prefix + ".sndtime", koSound) + legacyDelay);

        RoundResultCues[] TeamResults(int side) => Enumerable.Range(1, RoundResultStyle.MaxTeamSize).Select(size =>
        {
            var win = RoundResultStyle.Read(round, "win", side, size);
            return new RoundResultCues(ReadCue(win.BodyPrefix, winTime, winSound), Optional("ai.win"), Optional("ai.lose"));

            RoundAnnouncementCue? Optional(string kind)
            {
                var style = RoundResultStyle.Read(round, kind, side, size);
                return style.Declared ? ReadCue(style.BodyPrefix, winTime, winSound) : null;
            }
        }).ToArray();

        RoundAnnouncementCue ReadCue(string prefix, int start, int sound, bool endOnHold = false)
        {
            int display = ReadInt(prefix + ".displaytime", -2);
            int length = 0;
            if (display < 0)
            {
                if (actions.Find(ReadInt(prefix + ".anim", -1)) is { Elements.Count: > 0 } action)
                    length = action.TotalTime >= 0 ? Math.Max(1, action.TotalTime)
                        : endOnHold ? action.Elements.Sum(element => Math.Max(0, element.Duration)) : -1;
                else if (!endOnHold && round.Get(prefix + ".spr") is { Text.Length: > 0 }) length = -1;
            }
            return new(start, sound, display >= 0 ? display : null, length);
        }

        int ReadInt(string name, int fallback) =>
            round.Get(name) is { Text.Length: > 0 } field ? CharacterIni.ReadInteger(field.Text) : fallback;
    }
}
