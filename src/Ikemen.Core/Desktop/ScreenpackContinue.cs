// Ikemen GO v1.0.0 motif.go: MotifContinue.init, processSelection, skipCounter, step and draw.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

public sealed record ContinuePoses(IReadOnlyList<int> Loser, IReadOnlyList<int> Winner)
{
    internal IReadOnlyList<IReadOnlyList<int>> LoserPartners { get; init; } = [];
    internal IReadOnlyList<IReadOnlyList<int>> WinnerPartners { get; init; } = [];

    internal IReadOnlyList<int> ForMember(bool won, int index)
    {
        var first = won ? Winner : Loser;
        var others = won ? WinnerPartners : LoserPartners;
        return index > 0 && others.Count > 0 ? others[Math.Min(index - 1, others.Count - 1)] : first;
    }
}
public readonly record struct ContinueMarker(int Tick, ScreenpackSoundCue Sound);

public sealed record ScreenpackContinue(bool Enabled, bool Legacy, bool SeparateGameOver, bool CharacterSounds,
    string MoveKeys, string DoneKeys, string SkipKeys, ScreenpackSoundCue MoveSound, ScreenpackSoundCue DoneSound,
    ScreenpackTitleFades Fades, ScreenpackFooterOverlay Overlay, ScreenpackFooterText Prompt,
    ScreenpackFooterText Yes, ScreenpackFooterText ActiveYes, ScreenpackFooterText No, ScreenpackFooterText ActiveNo,
    ScreenpackFooterText CreditLabel, ScreenpackSelectSpriteStyle Counter, int CounterStart, int CounterEnd,
    int SkipStart, IReadOnlyList<ContinueMarker> Markers, ContinueMarker EndMarker, ContinuePoses Entry,
    ContinuePoses Accepted, ContinuePoses Declined)
{
    public static ScreenpackContinue Load(DesktopStartupPlan startup)
    {
        const string section = "Continue Screen";
        var fields = new Fields(null, startup.Motif, section, startup.Language);
        var files = new Fields(null, startup.Motif, "Files", startup.Language);
        var info = new Fields(null, startup.Motif, "Info", startup.Language);
        var local = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", new(320, 240)), new(320, 240));
        var position = fields.Vector("pos", new(160, 40));
        var color = fields.Parts("overlay.col");
        var alpha = fields.Parts("overlay.alpha");
        var overlaySize = ScreenpackMenuStyle.PositiveSize(fields.IntegerVector("overlay.localcoord", local), local);
        var overlay = new ScreenpackFooterOverlay(overlaySize,
            fields.Window("overlay.window"), Channel(color, 0, 0), Channel(color, 1, 0), Channel(color, 2, 0),
            Channel(alpha, 0, 0), Channel(alpha, 1, 128), fields.Integer("overlay.layerno", 1));
        var counter = new ScreenpackSelectSpriteStyle(
            ScreenpackSelectLayout.ReadSprite(fields, "counter", new(-1, -1, 0, Vector2.Zero, Vector2.One)),
            ScreenpackMenuStyle.PositiveSize(fields.IntegerVector("counter.localcoord", local), local),
            fields.Integer("counter.layerno", 2), fields.Window("counter.window"));
        var markers = fields.Keys.Where(key => key.StartsWith("counter.", StringComparison.Ordinal) &&
                key.EndsWith(".skiptime", StringComparison.Ordinal) && key.Length > 17 && key[8..^9].All(char.IsAsciiDigit))
            .Distinct(StringComparer.Ordinal).OrderDescending(StringComparer.Ordinal)
            .Select(key => new ContinueMarker(fields.Integer(key, 0), Cue(key[..^9], -1))).ToArray();
        var fades = ScreenpackTitleFades.Load(startup, section);
        fades = new(Fade(fades.Enter, "fadein", 8), Fade(fades.Leave, "fadeout", 120));
        return new(Flag("enabled", true), Flag("legacymode.enabled", true), Flag("gameover.enabled", true),
            Flag("sounds.enabled", false), fields.Value("move.key") ?? "D, R, U, L", fields.Value("done.key") ?? "s",
            fields.Value("skip.key") ?? "a, b, c, x, y, z", Cue("move", 100, 0), Cue("done", 100, 1),
            fades, overlay, Text("continue", "Continue?", Vector2.Zero, true), Text("yes", "Yes", new(-17, 20), true, 191),
            Text("yes.active", "Yes", new(-17, 20), true), Text("no", "No", new(15, 20), true, 191),
            Text("no.active", "No", new(15, 20), true),
            Text("credits", "CREDITS: %02d", Vector2.Zero, false), counter,
            fields.Integer("counter.starttime", 0), fields.Integer("counter.endtime", 0),
            fields.Integer("counter.skipstart", 0), markers,
            new(fields.Integer("counter.end.skiptime", 0), Cue("counter.end", -1)),
            Poses("state", [5500, 5300]), Poses("yes.state", [5510, 180]), Poses("no.state", [5520, 170]));

        ScreenpackFadeStyle Fade(ScreenpackFadeStyle fade, string key, int defaultTime) => fade with
        {
            Time = fields.Contains(key + ".time") ? fade.Time : defaultTime,
            AnimationLocalSize = ScreenpackMenuStyle.PositiveSize(fade.AnimationLocalSize, local),
        };

        bool Flag(string key, bool fallback) => fields.Contains(key) ? fields.Flag(key) : fallback;

        ScreenpackSoundCue Cue(string key, int group, int number = 0)
        {
            var pair = fields.Parts(key + ".snd");
            return new(Integer(pair, 0, group), Integer(pair, 1, number));
        }

        ScreenpackFooterText Text(string key, string fallback, Vector2 offset, bool anchored, int tint = 255)
        {
            var font = new ScreenpackMenuFont(true, 0, anchored ? "f-6x9.def" : "jg.fnt",
                0, anchored ? 0 : 1, tint, tint, tint, 255, -1);
            var style = ScreenpackMenuStyle.ReadText(fields, files, key, local, offset, font);
            return new(fields.Value(key + ".text") ?? fallback, style with
            {
                Offset = style.Offset + (anchored ? position : Vector2.Zero),
                Layer = fields.Integer(key + ".layerno", 2),
            });
        }

        ContinuePoses Poses(string key, int[] defaultLoser)
        {
            var loser = States("p1." + key, defaultLoser);
            var winner = States("p2." + key, []);
            return new(loser, winner)
            {
                LoserPartners = Enumerable.Range(1, 3).Select(index => States($"p{2 * index + 1}.{key}", loser)).ToArray(),
                WinnerPartners = Enumerable.Range(1, 3).Select(index => States($"p{2 * index + 2}.{key}", winner)).ToArray(),
            };
        }

        IReadOnlyList<int> States(string key, IReadOnlyList<int> fallback) =>
            fields.Contains(key) ? fields.Parts(key).Where(part => part.Length > 0)
                .Select(part => int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)
                    ? number : 0).ToArray() : fallback;
    }

    public string CreditsCaption(int credits) => CreditLabel.Text
        .Replace("%02d", credits.ToString("D2", CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("%d", credits.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("%i", credits.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    private static int Integer(string[] values, int index, int fallback) =>
        index < values.Length && int.TryParse(values[index], NumberStyles.Integer, CultureInfo.InvariantCulture,
            out int number) ? number : fallback;

    private static byte Channel(string[] values, int index, int fallback) =>
        (byte)Math.Clamp(Integer(values, index, fallback), 0, 255);
}

[Flags]
public enum ContinueInput { None = 0, Move = 1, Done = 2, Skip = 4 }

public sealed class ContinuePlayback(ScreenpackContinue style, int credits, Func<int, int>? fadeAnimationLength)
{
    public ContinuePlayback(ScreenpackContinue style, int credits) : this(style, credits, null) { }

    private static ScreenpackColorFade CreateFade(ScreenpackFadeStyle fade, bool entering, Func<int, int>? length) =>
        new(fade, entering, fade.Animation < 0 ? 0 : length?.Invoke(fade.Animation) ?? 0);

    private int poseWait = -1;
    private bool tail;
    private ScreenpackColorFade? outgoing;

    private readonly ScreenpackColorFade incoming = CreateFade(style.Fades.Enter, true, fadeAnimationLength);
    public int CounterTick { get; private set; }
    public int Credits { get; private set; } = credits;
    public bool YesSelected { get; private set; } = true;
    public bool? Accepted { get; private set; }
    public bool Complete { get; private set; }
    public bool ShowCounter => !style.Legacy && (Accepted is null || tail);
    public bool ShowCredits => Credits >= 0 && CounterTick >= style.SkipStart;
    public ScreenpackFadeStyle FadeStyle => outgoing is null ? style.Fades.Enter : style.Fades.Leave;
    public byte FadeAlpha => (outgoing ?? incoming).Alpha;
    public int? FadeAnimationTick => Complete ? null : (outgoing ?? incoming).PostMatchAnimationTick;
    public bool EndMusic { get; private set; }
    public ScreenpackSoundCue Cue { get; private set; }

    public bool Advance(ContinueInput input, int animationLength)
    {
        if (Complete) return false;
        Cue = new(-1, 0);
        EndMusic = false;
        bool selected = false;
        if (Accepted is not null)
        {
            if (outgoing is not null) outgoing.Advance();
            else if (ReadyForFade(animationLength)) outgoing = CreateFade(style.Fades.Leave, false, fadeAnimationLength);
            if (outgoing is { IsFading: false })
            {
                Complete = true;
                return false;
            }
        }
        else
        {
            selected = style.Legacy ? ReadLegacy(input) : ReadCounter(input);
        }
        if (outgoing is null) incoming.Advance();
        CounterTick++;
        return selected;
    }

    private bool ReadyForFade(int animationLength)
    {
        if (tail) return style.CounterEnd > 0 && CounterTick >= style.CounterEnd;
        if (poseWait < 0) poseWait = Math.Clamp(animationLength, 0, 120);
        if (poseWait == 0) return true;
        poseWait--;
        return false;
    }

    private bool ReadLegacy(ContinueInput input)
    {
        if (input.HasFlag(ContinueInput.Move))
        {
            YesSelected = !YesSelected;
            Cue = style.MoveSound;
        }
        else if ((input & (ContinueInput.Done | ContinueInput.Skip)) != 0 && (!YesSelected || Credits != 0))
        {
            Cue = style.DoneSound;
            Select(YesSelected);
            return true;
        }
        return false;
    }

    private bool ReadCounter(ContinueInput input)
    {
        if (CounterTick >= style.EndMarker.Tick)
        {
            Cue = style.EndMarker.Sound;
            EndMusic = true;
            tail = !style.SeparateGameOver;
            Select(false);
            return true;
        }
        if (input.HasFlag(ContinueInput.Done) && Credits != 0)
        {
            Cue = style.DoneSound;
            Select(true);
            return true;
        }
        if (input.HasFlag(ContinueInput.Skip) && CounterTick >= style.CounterStart + style.SkipStart)
        {
            foreach (var marker in style.Markers)
            {
                if (marker.Tick <= CounterTick) continue;
                CounterTick = marker.Tick;
                break;
            }
        }
        foreach (var marker in style.Markers)
        {
            if (marker.Tick != CounterTick) continue;
            Cue = marker.Sound;
            break;
        }
        return false;
    }

    private void Select(bool accepted)
    {
        Accepted = accepted;
        if (accepted && Credits > 0) Credits--;
    }
}
