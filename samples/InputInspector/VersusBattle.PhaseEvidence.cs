using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Samples;

/// <summary>Opt-in sidecar for a single Windows headless QuickVS acceptance run.</summary>
internal sealed class QuickVersusPhaseEvidence : IDisposable
{
    private const int MaxPasses = 4096;
    private const int MaxRows = 65536;
    private const int MaxBytes = 64 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    private FileStream? stream;
    private FightingMatch? match;
    private SpriteDuelPresentation? view;
    private readonly CombatConsumption consumption = new();
    private int pass = -1, ordinal, rows, bytes, battleTick;
    private int? sessionClock;
    private IReadOnlyList<string> lastHistory = Array.Empty<string>();
    private readonly bool captureNeutralAngles =
        System.Environment.GetEnvironmentVariable("IKEMEN_QUICKVS_ANGLE_EVIDENCE") == "1";
    private readonly bool captureBlend =
        System.Environment.GetEnvironmentVariable("IKEMEN_QUICKVS_BLEND_EVIDENCE") == "1";
    private readonly bool captureConsole =
        System.Environment.GetEnvironmentVariable("IKEMEN_QUICKVS_CONSOLE_EVIDENCE") == "1";
    private readonly bool captureControllers =
        System.Environment.GetEnvironmentVariable("IKEMEN_QUICKVS_CONTROLLER_EVIDENCE") == "1";
    private QuickVersusPhaseEvidence(FileStream output) => stream = output;

    public static QuickVersusPhaseEvidence? Open()
    {
        string? path = System.Environment.GetEnvironmentVariable("IKEMEN_QUICKVS_PHASE_EVIDENCE");
        if (string.IsNullOrWhiteSpace(path) || !OperatingSystem.IsWindows() || System.Environment.UserInteractive ||
            DisplayServer.GetName() != "headless") return null;
        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            if (process.SessionId != 0 || !Path.IsPathFullyQualified(path)) return null;
            return new(new FileStream(path, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.Read));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            GD.PushWarning($"QuickVS phase file not opened: {e.Message}");
            return null;
        }
    }

    public void BeginPass(DesktopMatchClock clock, FightingMatch current, SpriteDuelPresentation presentation,
        int? session, int tick, bool settling)
    {
        if (stream is null) return;
        if (++pass >= MaxPasses) { Stop("pass limit"); return; }
        if (match != current || view != presentation)
        {
            Detach();
            match = current;
            match.PhaseObserved += OnPhase;
            view = presentation;
            view.CombatSoundsConsumed += OnSounds;
            view.WorldSubmitted += OnWorld;
        }
        current.ObserveConsumption(consumption);
        ordinal = 0;
        sessionClock = session;
        // The acceptance cursor stays at the pending input until publication.
        // Opening draws in an engine scenario do not advance this cursor.
        battleTick = tick;
        Write("refresh", new { timing = Timing(clock), settling, current.IntroPending, current.NextFrame });
    }

    private static object Timing(DesktopMatchClock clock)
    {
        var raw = clock.ReadTiming();
        return new { raw.Tick, raw.AccumulatedTicks, raw.NextStep, clock.LogicPending,
            clock.CompletesLogicTick, clock.PositionInterpolation };
    }

    private void OnPhase(CombatPhaseObservation sample) =>
        Write(JsonNamingPolicy.KebabCaseLower.ConvertName(sample.Phase.ToString()), sample);

    private void OnSounds(CombatFrame frame, int accepted) =>
        Write("sound-dispatch", new { frame.Frame, frame.Tick, accepted, events = frame.SoundEvents });

    private void OnWorld(CombatFrame frame, int fighters) =>
        Write("world-submitted", new
        {
            frame.Frame, frame.Tick, fighters, life1 = frame.Player1.Life, life2 = frame.Player2.Life,
            pending1 = frame.Player1.Hit.PendingDamage, pending2 = frame.Player2.Hit.PendingDamage,
            blend = captureBlend ? view?.ReadSubmittedSprites(frame) : null,
            drawAngles = captureNeutralAngles || frame.Player1.DrawAngles.HasValue || frame.Player2.DrawAngles.HasValue
                ? new
                {
                    player1 = frame.Player1.DrawAngles.GetValueOrDefault(),
                    player2 = frame.Player2.DrawAngles.GetValueOrDefault(),
                    hasPlayer1 = frame.Player1.DrawAngles.HasValue, hasPlayer2 = frame.Player2.DrawAngles.HasValue
                }
                : null
        });

    // A delta describes the retained console snapshot, not the total number of writes.
    // Identical saturated snapshots cannot prove that no line was emitted in between.
    private object? ConsoleDelta(CombatFrame frame)
    {
        if (!captureConsole || stream is null || match is null) return null;
        var current = match.ConsoleHistory;
        if (current.SequenceEqual(lastHistory)) return null;
        int keep = Math.Min(current.Count, lastHistory.Count);
        while (keep > 0)
        {
            int i = 0;
            while (i < keep && lastHistory[lastHistory.Count - keep + i] == current[i]) i++;
            if (i == keep) break;
            keep--;
        }
        lastHistory = current;
        return new { frame.Tick, frame.ScriptGameTime, match.GameTime, keepLast = keep,
            append = current.Skip(keep).ToArray(), count = current.Count };
    }

    // Keep only bounded value samples. Counts distinguish clipping from absent effects.
    private static object ControllerOutput(CombatFrame frame)
    {
        static object? Cast(FighterStageEffectStyle? style) => style is { } s
            ? new { s.Color, s.Intensity, s.OffsetX, s.OffsetY, s.Transform.XShear } : null;
        static object Actor(FighterFrame actor) => new
        {
            actor.Slot, actor.VictoryQuoteIndex,
            shadow = Cast(actor.ShadowStyle), reflection = Cast(actor.ReflectionStyle),
            shader = actor.SpriteShader?.Kind,
            trailCount = actor.AfterImages?.Count ?? 0,
            trail = actor.AfterImages?.Take(32).Select(a => new
            {
                a.Action, a.Element, a.AnimationSlot, a.Position, a.Facing, a.Layer, a.Priority
            }).ToArray()
        };
        static string? Clip(string? text) => text is { Length: > 256 } ? text[..256] : text;
        return new
        {
            player1 = Actor(frame.Player1), player2 = Actor(frame.Player2),
            // System effects such as dust have negative IDs and are invisible to NumExplod.
            explodCount = frame.Explods.Count,
            explods = frame.Explods.Take(32).Select(e => new
            {
                e.Instance, e.OwnerSlot, e.Id, e.Action, e.FightEffects, e.Layer, e.Priority,
                e.Age, e.SpawnTick, e.Position, e.Facing
            }).ToArray(),
            textCount = frame.Texts?.Count ?? 0,
            texts = frame.Texts?.Take(32).Select(t => new
            {
                value = Clip(t.Text), length = t.Text.Length, t.Layer, t.X, t.Y
            }).ToArray(),
            actionCount = frame.LifebarActions?.Count ?? 0,
            actions = frame.LifebarActions?.Take(32).Select(a => new
            {
                a.Team, a.Group, a.Number, a.AnimationTick, caption = Clip(a.Caption), length = a.Caption?.Length
            }).ToArray(),
            dialogue = frame.Dialogue is { } d ? new { d.OwnerSlot, d.Line, d.ActiveSide, d.TextVisible } : null,
            musicCount = frame.MusicCommands.Count,
            music = frame.MusicCommands.Take(32).Select(m => m.GetType().Name).ToArray()
        };
    }

    // A published sound command is not an audio-device callback. Likewise the desktop
    // presentation counter is distinct from an actual graphics EndFrame.
    public void Frame(CombatFrame frame) => Write("frame", new
    {
        frame.Frame, frame.Tick, frame.ScriptGameTime, frame.RngState,
        consoleDelta = ConsoleDelta(frame),
        controllerOutput = captureControllers ? ControllerOutput(frame) : null,
        // These belong to the sampled fighter scripts. Never poll the OS clipboard or a device.
        scriptOutput = captureConsole && (frame.Player1.DebugClipboard is { Count: > 0 } ||
            frame.Player2.DebugClipboard is { Count: > 0 } || frame.ForceFeedback is { Count: > 0 })
            ? new
            {
                player1 = frame.Player1.DebugClipboard, player2 = frame.Player2.DebugClipboard,
                frame.ForceFeedback
            }
            : null,
        soundEventCount = frame.SoundEvents.Count, events = frame.SoundEvents, contactCount = frame.Contacts.Count,
    });

    public void ClockAdvanced(DesktopMatchClock clock, bool presentationDue) =>
        Write("clock", new { timing = Timing(clock), presentationDue });

    public void PresentationAccounted() => Write("presentation-accounted", null);

    public void FinishSettlement()
    {
        Write("settlement-return", null);
        Dispose();
    }

    private void Write(string phase, object? sample)
    {
        if (stream is null || match is null) return;
        try
        {
            byte[] line = JsonSerializer.SerializeToUtf8Bytes(new
            {
                seq = rows, pass, ordinal, phase, battleTick, sessionClock,
                match.GameTime, match.RngState, matchTime = match.ReadMatchTime(collisionTickPending: false),
                match.PresentationSpeedMultiplier, sample, consumption,
            }, Json);
            if (rows >= MaxRows || line.Length + 1 > MaxBytes - bytes)
            {
                Stop("row or byte limit");
                return;
            }
            stream.Write(line);
            stream.WriteByte((byte)'\n');
            bytes += line.Length + 1;
            rows++;
            ordinal++;
        }
        catch (Exception e) when (e is IOException or JsonException or NotSupportedException)
        {
            Stop(e.Message);
        }
    }

    // A truncated sidecar has no closed marker. Acceptance must check the marker and
    // reconcile all rows with the main trace and the process exit status.
    private void Detach()
    {
        if (match is not null)
        {
            match.PhaseObserved -= OnPhase;
            match.ObserveConsumption(null);
        }
        if (view is not null)
        {
            view.CombatSoundsConsumed -= OnSounds;
            view.WorldSubmitted -= OnWorld;
        }
        match = null;
        view = null;
    }

    private void Stop(string? warning)
    {
        Detach();
        lastHistory = Array.Empty<string>();
        var output = stream;
        stream = null;
        try { output?.Dispose(); }
        catch (IOException e) { warning ??= e.Message; }
        if (warning is not null) GD.PushWarning($"QuickVS phase capture stopped: {warning}");
    }

    public void Dispose()
    {
        if (stream is null) return;
        Write("closed", new { precedingRows = rows, passes = pass + 1 });
        Stop(null);
    }
}

namespace Ikemen.Samples
{
    internal sealed partial class SpriteDuelPresentation
    {
        // Called synchronously from WorldSubmitted. Keep only values, never scene objects or textures.
        internal object ReadSubmittedSprites(CombatFrame frame) => new
        {
            frame.AllPalette, frame.StagePalette, frame.EnvironmentColor,
            bodies = presentedFighters.Select(pair =>
            {
                var (fighter, body) = pair;
                var sprite = fighter.Presented?.GetSpriteElement();
                var tint = body.SelfModulate;
                var transform = body.Transform;
                return new
                {
                    fighter.Slot, fighter.Facing, fighter.RunOrder, fighter.SpriteOrigin, fighter.SpriteTransform,
                    fighter.SpritePriority, fighter.SpriteLayer, fighter.DrawUnder, fighter.Transparency,
                    fighter.DrawTransparency, fighter.PaletteEffect, fighter.PaletteRemap,
                    fighter.ShadowStyle, fighter.ReflectionStyle, fighter.HideShadow,
                    group = sprite?.Group, number = sprite?.Number,
                    body.Visible, body.ZIndex, textured = body.Texture is not null,
                    rgba = new[] { tint.R, tint.G, tint.B, tint.A },
                    matrix = new[] { transform.X.X, transform.X.Y, transform.Y.X, transform.Y.Y,
                        transform.Origin.X, transform.Origin.Y }
                };
            }).ToArray()
        };
    }
}
