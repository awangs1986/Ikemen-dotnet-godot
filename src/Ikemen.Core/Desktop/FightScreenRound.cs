// Ikemen GO v1.0.0 fightscreen.go: readFightScreenRound, handleRoundIntro, handleRoundOutro and draw.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Core;

/// <summary>One drawable from the selected call, with the timer that its authored artwork consumes.</summary>
public readonly record struct FightRoundLayer(FightLifeBarArt? Art, ScreenpackTextStyle? Font, string Caption, int Tick);

public readonly record struct FightRoundFade(ScreenpackFadeStyle Style, byte Alpha, int? AnimationTick);

/// <summary>The authored round calls, team result layouts and their fight-screen sound cues.</summary>
public sealed class FightScreenRound
{
    private static readonly Regex Directive = new(@"%%|%([0-9]{0,2})([idsu])",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private readonly FightScreenContent content;
    private readonly Lazy<SoundBank?> sounds;
    private readonly Call normal, single, final, fight, knockout, doubleKnockout, timeOver, draw;
    private readonly Call[] numbered;
    private readonly Call[][] win, aiWin, aiLose;

    private FightScreenRound(FightScreenContent content, CharacterSection section)
    {
        this.content = content;
        var settings = FightScreenContent.Fields(section);
        var info = FightScreenContent.Fields(content.Section("info"));
        var (major, minor, _) = CharacterIni.ReadIkemenVersion(info.Value("ikemenversion"));
        int legacyFinishDelay = major == 0 && minor == 0 ? 10 : 0;
        Position = settings.IntegerVector("pos", Vector2.Zero);
        FilterTrueColor = content.Startup.Configuration.FilterTrueColorSprites;
        sounds = new(content.ReadRoundSounds);

        int roundTime = settings.Integer("round.time", 0);
        int roundSound = settings.Integer("round.sndtime", roundTime);
        normal = Read("round.default", 2, roundTime, roundSound);
        single = Read("round.single", 2, roundTime, roundSound);
        final = Read("round.final", 2, roundTime, roundSound);
        numbered = new Call[9];
        for (int i = 0; i < numbered.Length; i++)
            numbered[i] = Read("round" + (i + 1).ToString(CultureInfo.InvariantCulture), 2, roundTime, roundSound, overlays: false);
        int fightTime = settings.Integer("fight.time", 0);
        fight = Read("fight", 2, fightTime, settings.Integer("fight.sndtime", fightTime));

        int koTime = settings.Integer("ko.time", 0), koSound = settings.Integer("ko.sndtime", koTime);
        knockout = Read("ko", 1, koTime + legacyFinishDelay, koSound + legacyFinishDelay, backgroundLayer: 2);
        doubleKnockout = Read("dko", 1, settings.Integer("dko.time", koTime) + legacyFinishDelay,
            settings.Integer("dko.sndtime", koSound) + legacyFinishDelay, backgroundLayer: 2);
        timeOver = Read("to", 1, settings.Integer("to.time", koTime) + legacyFinishDelay,
            settings.Integer("to.sndtime", koSound) + legacyFinishDelay, backgroundLayer: 2);
        int winTime = settings.Integer("win.time", 0);
        int winSound = settings.Integer("win.sndtime", winTime);
        draw = Read("draw", 1, winTime, winSound);
        win = Results("win");
        aiWin = Results("ai.win");
        aiLose = Results("ai.lose");

        Call[][] Results(string kind) => [ForSide(0, kind), ForSide(1, kind)];
        Call[] ForSide(int side, string kind) => Enumerable.Range(1, RoundResultStyle.MaxTeamSize).Select(size =>
        {
            var style = RoundResultStyle.Read(section, kind, side, size);
            return Read(style.PlayerPrefix, 1, winTime, winSound, fallback: style.SharedPrefix);
        }).ToArray();

        Call Read(string prefix, int layer, int time, int soundTime, int? backgroundLayer = null,
            string? fallback = null, bool overlays = true)
        {
            string body = Component(prefix, fallback);
            var art = ReadArt(body, layer);
            var text = content.ReadText(settings, body, layer);
            string caption = CharacterIni.Unquote(settings.Value(body + ".text") ?? "", files: false);
            var cueFields = settings.Parts(body + ".snd");
            var cue = new ScreenpackSoundCue(Number(cueFields, 0, -1), Number(cueFields, 1, 0));
            var backgrounds = new List<FightLifeBarArt>();
            bool firstBackground = false;
            if (overlays)
            {
                for (int i = 0; i < 32; i++)
                {
                    string suffix = ".bg" + i.ToString(CultureInfo.InvariantCulture);
                    var item = ReadArt(Component(prefix + suffix, fallback is null ? null : fallback + suffix), backgroundLayer ?? layer);
                    if (item is null) continue;
                    backgrounds.Add(item);
                    if (i == 0) firstBackground = true;
                }
            }

            var top = overlays ? ReadArt(Component(prefix + ".top", fallback is null ? null : fallback + ".top"), layer) : null;
            return new(art, text, caption, cue, time, soundTime, settings.Integer(body + ".displaytime", -2),
                backgrounds.ToArray(), firstBackground, top);
        }

        string Component(string prefix, string? fallback) =>
            fallback is not null && fallback.Length > 0 && !Exists(prefix) ? fallback : prefix;
        bool Exists(string prefix) =>
            settings.Contains(prefix + ".text") || settings.Contains(prefix + ".spr") || settings.Contains(prefix + ".anim");
        FightLifeBarArt? ReadArt(string prefix, int layer) => FightScreenLifeBars.ReadArt(section, prefix + ".", content.Actions, layer);
        static int Number(string[] fields, int index, int fallback) =>
            index < fields.Length && fields[index].Length > 0 ? CharacterIni.ReadInteger(fields[index]) : fallback;
    }

    public Vector2 Position { get; }
    public Vector2 LocalSize => content.LocalSize;
    public bool FilterTrueColor { get; }
    public int WavChannels => Math.Max(1, content.Startup.Configuration.GetInt("Sound", "WavChannels"));
    public IndexedSpriteArchive? Sprites => content.Sprites;
    public AirActionTable Actions => content.Actions;
    public ScreenpackFadeStyle FadeOutStyle => content.Match.Timing.FadeOut;

    public static FightScreenRound? Load(FightScreenContent content)
    {
        if (content.Section("round") is not { } section) return null;
        var round = new FightScreenRound(content, section);
        var timing = content.Match.Timing;
        return timing.FadeIn.Time > 0 || timing.FadeOutDuration > 0 || round.AllCalls().Any(call => call.HasPresentation)
            ? round : null;
    }

    public SoundEntry? GetSound(ScreenpackSoundCue cue) => cue.IsEnabled ? sounds.Value?.Get(cue.Group, cue.Number) : null;

    /// <summary>Returns cues reached on this tick. A held timer from the same round stays silent.</summary>
    public IEnumerable<ScreenpackSoundCue> SoundsAt(CombatFrame frame, RoundFrame? previousRound = null)
    {
        var ticks = frame.Round.Announcements;
        RoundAnnouncementFrame? previous = previousRound?.Number == frame.Round.Number ? previousRound.Announcements : null;
        if (previous is null && frame.FadeInTick == 1 && content.Match.Timing.FadeIn.Sound is { IsEnabled: true } fadeSound)
            yield return fadeSound;
        if (frame.Round.FadeOutTick == 1 && (previous is null || previousRound?.FadeOutTick != 1) &&
            content.Match.Timing.FadeOut.Sound is { IsEnabled: true } fadeOutSound)
            yield return fadeOutSound;
        var round = SelectTimedRound(frame.Round.Number, ticks.SingleRound, ticks.FinalRound);
        if (Matches(round is { Sound.Group: not -1 } ? round : normal, ticks.RoundTick, previous?.RoundTick) is { } roundSound)
            yield return roundSound;
        if (Matches(fight, ticks.FightTick, previous?.FightTick) is { } fightSound) yield return fightSound;
        if (Matches(SelectFinish(ticks.FinishKind), ticks.FinishTick, previous?.FinishTick) is { } finishSound)
            yield return finishSound;
        if (Matches(SelectResult(ticks), ticks.ResultTick, previous?.ResultTick) is { } resultSound)
            yield return resultSound;

        static ScreenpackSoundCue? Matches(Call? call, int tick, int? previousTick) =>
            call is not null && tick >= 0 && tick != previousTick && tick == call.SoundTime && call.Sound.IsEnabled ? call.Sound : null;
    }

    public FightRoundFade? FadeInAt(CombatFrame frame) =>
        SampleFade(content.Match.Timing.FadeIn, frame.FadeInTick, entering: true);

    public FightRoundFade? FadeOutAt(CombatFrame frame) =>
        SampleFade(content.Match.Timing.FadeOut, frame.Round.FadeOutTick, entering: false);

    private static FightRoundFade? SampleFade(ScreenpackFadeStyle style, int? tick, bool entering)
    {
        if (tick is not { } elapsed || style.Time <= 0 || elapsed > style.Time) return null;
        return style.Animation >= 0
            ? new(style, 0, Math.Max(0, elapsed - 1))
            : new(style, ScreenpackColorFade.AlphaAt(style.Time, entering, elapsed), null);
    }

    /// <summary>Samples the draw list in authored order. The scene may redraw a sample without advancing it.</summary>
    public IEnumerable<FightRoundLayer> LayersAt(CombatFrame frame)
    {
        var ticks = frame.Round.Announcements;
        if (ticks.RoundVisible)
        {
            int artTick = ticks.RoundTick - Math.Max(0, normal.Time);
            var timed = SelectTimedRound(frame.Round.Number, ticks.SingleRound, ticks.FinalRound);
            Call? special = ticks.SingleRound ? single : ticks.FinalRound ? final : null;
            var drawn = special is { HasDrawable: true } || special is { HasFirstBackground: true }
                ? special : Numbered(frame.Round.Number) is { HasDrawable: true } numberedCall ? numberedCall : null;
            bool advanceSpecial = special is not null && ReferenceEquals(special, timed);
            bool advanceSpecialBackground = advanceSpecial && special!.HasFirstBackground;
            if (!advanceSpecialBackground)
            {
                foreach (var bg in normal.Background) yield return Sprite(bg, artTick);
            }
            else if (ReferenceEquals(drawn, special))
            {
                foreach (var bg in special!.Background) yield return Sprite(bg, artTick);
            }

            string fallback = string.IsNullOrEmpty(drawn?.Caption) ? FormatRoundNumber(normal.Caption, frame.Round.Number) : "";
            if (Body(normal, artTick, fallback) is { } normalBody) yield return normalBody;
            if (drawn is not null)
            {
                int variantTick = ReferenceEquals(drawn, timed) ? artTick : -1;
                if (Body(drawn, variantTick, FormatRoundNumber(drawn.Caption, frame.Round.Number)) is { } variantBody)
                    yield return variantBody;
            }
            var top = special?.Top is { } specialTop ? advanceSpecial ? specialTop : null : normal.Top;
            if (top is not null) yield return Sprite(top, artTick);
        }

        if (ticks.FightVisible)
        {
            int artTick = ticks.FightTick - Math.Max(0, fight.Time);
            foreach (var part in Parts(fight, artTick, artTick, fight.Caption)) yield return part;
        }

        if (ticks.FinishVisible && SelectFinish(ticks.FinishKind) is { } finish)
        {
            int main = ticks.FinishTick - Math.Max(0, finish.Time);
            foreach (var part in Parts(finish, main, ticks.FinishTick, finish.Caption)) yield return part;
        }

        if (ticks.ResultVisible && SelectResult(ticks) is { } result)
        {
            int main = ticks.ResultTick - Math.Max(0, result.Time);
            int side = ticks.ResultSide;
            string text = side < 0 ? result.Caption : FormatResult(result.Caption, frame, side);
            foreach (var part in Parts(result, main, ticks.ResultTick, text)) yield return part;
        }
    }

    private Call? Numbered(int number) => (uint)(number - 1) < numbered.Length ? numbered[number - 1] : null;

    private Call? SelectTimedRound(int number, bool singleRound, bool finalRound) =>
        singleRound && single.Sound.Group != -1 ? single : finalRound && final.Sound.Group != -1 ? final : Numbered(number);

    private Call? SelectFinish(RoundFinish finish) => finish switch
    {
        RoundFinish.Knockout => knockout,
        RoundFinish.DoubleKnockout => doubleKnockout,
        RoundFinish.Time or RoundFinish.TimeDraw => timeOver,
        _ => null,
    };

    private Call? SelectResult(RoundAnnouncementFrame announcement) => announcement.ResultKind switch
    {
        RoundResultAnnouncementKind.Draw => draw,
        RoundResultAnnouncementKind.Win => win[announcement.ResultSide][announcement.ResultTeamSize - 1],
        RoundResultAnnouncementKind.AiWin => aiWin[announcement.ResultSide][announcement.ResultTeamSize - 1],
        RoundResultAnnouncementKind.AiLose => aiLose[announcement.ResultSide][announcement.ResultTeamSize - 1],
        _ => null,
    };

    private IEnumerable<Call> AllCalls() =>
        new[] {normal, single, final, fight, knockout, doubleKnockout, timeOver, draw}.Concat(numbered)
            .Concat(win.Concat(aiWin).Concat(aiLose).SelectMany(side => side));

    private static IEnumerable<FightRoundLayer> Parts(Call call, int mainTick, int artworkTick, string text)
    {
        if (artworkTick >= 0)
        {
            foreach (var bg in call.Background) yield return Sprite(bg, artworkTick);
        }
        if (Body(call, mainTick, text) is { } body) yield return body;
        if (artworkTick >= 0 && call.Top is { } top) yield return Sprite(top, artworkTick);
    }

    private static FightRoundLayer? Body(Call call, int tick, string text)
    {
        if (call.DisplayTime > 0 && tick >= call.DisplayTime) return null;
        if (call.Art is { } art) return tick < 0 ? null : Sprite(art, tick);
        return string.IsNullOrEmpty(text) || call.Text.Font.IsDisabled ? null : new(null, call.Text, text, Math.Max(0, tick));
    }

    private static FightRoundLayer Sprite(FightLifeBarArt art, int tick) => new(art, null, "", tick);

    private string FormatResult(string caption, CombatFrame frame, int side)
    {
        bool needsSlots = caption.Contains("%d", StringComparison.Ordinal);
        bool needsNames = caption.Contains("%s", StringComparison.Ordinal);
        if (!needsSlots && !needsNames) return caption;

        var arguments = new List<object>();
        foreach (int slot in content.Match.ActivePlayerSlots)
        {
            if ((slot - 1) % 2 != side || frame.FindPlayer(slot) is not { } fighter) continue;
            if (needsSlots) arguments.Add(slot);
            if (needsNames)
            {
                var member = slot <= 2 ? content.Match.GetMember(slot, fighter.Team?.MemberIndex ?? 0)
                    : content.Match.GetActiveMember(slot);
                arguments.Add(fighter.LiveDisplayName ?? member.Fighter.DisplayName);
            }
        }
        if (arguments.Count == 0) return caption;

        int index = 0;
        return Directive.Replace(caption, match =>
        {
            if (match.Value == "%%") return "%";
            string verb = match.Groups[2].Value == "s" ? "s" : "d";
            if (index >= arguments.Count) return $"%!{verb}(MISSING)";
            string digits = match.Groups[1].Value;
            return arguments[index++] switch
            {
                string name when verb == "s" => name.PadLeft(CaptionWidth(digits)),
                int slot when verb == "d" => PadNumber(slot, digits),
                string name => $"%!{verb}(string={name})",
                int slot => $"%!{verb}(int={slot.ToString(CultureInfo.InvariantCulture)})",
                _ => ""
            };
        });
    }

    private static string FormatRoundNumber(string text, int number) => Directive.Replace(text, match =>
    {
        if (match.Value == "%%") return "%";
        if (match.Groups[2].Value == "s") return "";
        return PadNumber(number, match.Groups[1].Value);
    });

    private static string PadNumber(int number, string digits) =>
        number.ToString(CultureInfo.InvariantCulture).PadLeft(CaptionWidth(digits), digits.StartsWith('0') ? '0' : ' ');

    private static int CaptionWidth(string digits) =>
        int.TryParse(digits, CultureInfo.InvariantCulture, out int width) ? width : 0;

    private sealed record Call(FightLifeBarArt? Art, ScreenpackTextStyle Text, string Caption, ScreenpackSoundCue Sound,
        int Time, int SoundTime, int DisplayTime, FightLifeBarArt[] Background,
        bool HasFirstBackground, FightLifeBarArt? Top)
    {
        public bool HasDrawable => Art is not null || !Text.Font.IsDisabled && Caption.Length != 0;
        public bool HasPresentation => HasDrawable || Sound.IsEnabled || Background.Length > 0 || Top is not null;
    }
}
