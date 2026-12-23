using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

/// <summary>Writes bounded, opt-in observations without changing match or acceptance state.</summary>
internal sealed class ArcadeCollisionEvidence : IDisposable
{
    private const int MaxClocks = 512;
    private const int MaxRows = 4_096;
    private const int MaxBytes = 12 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private readonly string path;
    private readonly string description;
    private readonly ClockWindow[] windows;
    private FileStream? stream;
    private bool stopped;
    private int rows, bytes;
    private long passOrdinal;
    private Pass? activePass;
    private (long Ordinal, int? SessionClock) currentPass;
    private (long Ordinal, int? SessionClock) actorPass;

    private readonly record struct ClockWindow(int First, int Last);

    private readonly record struct Pass(long Ordinal, int SessionClock, long NextLogicalFrame, int BattleTick,
        bool LogicPending, bool CompletesLogicTick, float PositionInterpolation, float SpeedMultiplier,
        bool IntroPending, bool Settling, bool ActionPending);

    private ArcadeCollisionEvidence(string path, ClockWindow[] windows, string description)
    {
        this.path = path;
        this.windows = windows;
        this.description = description;
    }

    public static ArcadeCollisionEvidence? FromEnvironment(bool demo = false)
    {
        string prefix = demo ? "IKEMEN_DEMO" : "IKEMEN_ARCADE";
        var path = System.Environment.GetEnvironmentVariable($"{prefix}_COLLISION_EVIDENCE");
        if (string.IsNullOrWhiteSpace(path)) return null;
        string description = demo ? "Demo collision evidence" : "Arcade collision evidence";
        var ranges = System.Environment.GetEnvironmentVariable($"{prefix}_COLLISION_CLOCKS");
        if (!Path.IsPathFullyQualified(path) || ParseWindows(ranges) is not { } windows)
        {
            GD.PushWarning($"{description} requires an absolute path and up to eight disjoint first:last ranges totaling at most 512 session clocks.");
            return null;
        }
        return new(path, windows, description);
    }

    private static ClockWindow[]? ParseWindows(string? value)
    {
        if (value?.Split(',') is not { Length: >= 1 and <= 8 } ranges) return null;
        var windows = new ClockWindow[ranges.Length];
        long count = 0;
        for (int index = 0; index < ranges.Length; index++)
        {
            if (ranges[index].Split(':') is not [var first, var last] ||
                !int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out int start) ||
                !int.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out int end) || end < start)
                return null;
            count += (long)end - start + 1;
            if (count > MaxClocks) return null;
            windows[index] = new(start, end);
        }
        Array.Sort(windows, static (first, second) => first.First.CompareTo(second.First));
        for (int index = 1; index < windows.Length; index++)
            if (windows[index - 1].Last >= windows[index].First) return null;
        return windows;
    }

    public void BeginPass(DesktopMatchClock clock, FightingMatch match, int? sessionClock, int battleTick,
        bool settling, bool actionPending)
    {
        activePass = null;
        long ordinal = passOrdinal++;
        currentPass = (ordinal, sessionClock);
        if (stopped || sessionClock is not { } sampleClock ||
            !windows.Any(window => sampleClock >= window.First && sampleClock <= window.Last)) return;
        if (stream is null)
        {
            try { stream = new(path, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.Read); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Stop(error.Message);
                return;
            }
        }
        activePass = new(ordinal, sampleClock, match.NextFrame, battleTick, clock.LogicPending,
            clock.CompletesLogicTick, clock.PositionInterpolation,
            match.PresentationSpeedMultiplier, match.IntroPending, settling, actionPending);
        Write(new { kind = "presentation_pass", pass = activePass });
    }

    public void MarkActorPass() => actorPass = currentPass;

    public Action<CombatCollisionObservation>? Observer => activePass is not null && !stopped ? Observe : null;

    private void Observe(CombatCollisionObservation sample) =>
        Write(new
        {
            kind = "combat_boundary", pass = activePass, sample,
            actor_pass_ordinal = actorPass.Ordinal, actor_session_clock = actorPass.SessionClock,
        });

    public void ObserveCommit(CombatFrame frame, int nextBattleTick, float speedMultiplierAfter)
    {
        if (activePass is not { } pass || stopped) return;
        var state = new
        {
            logical_frame = frame.Frame, engine_tick = frame.Tick, frame.ScriptGameTime, frame.RoundState,
            frame.Time, frame.RngState, frame.Round.Number, frame.Round.Finish, frame.Round.Winner,
            frame.Round.FirstWins, frame.Round.SecondWins, frame.Round.Over, frame.Round.MatchOver,
            frame.RoundRestarted, input = new[] { (int)frame.Input.Player1, (int)frame.Input.Player2 },
            players = new[] { Player(frame.Player1), Player(frame.Player2) },
            contacts = frame.Contacts.Take(32).Select(contact => new
            {
                contact.Attacker, contact.Target, contact.Guarded, contact.Reversed, contact.ProjectileId
            }).ToArray(),
            contact_count = frame.Contacts.Count,
        };
        string digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(state, JsonOptions)));
        Write(new
        {
            kind = "frame_commit", pass, nextBattleTick, speedMultiplierAfter, protectionSha256 = digest, state,
            actor_pass_ordinal = actorPass.Ordinal, actor_session_clock = actorPass.SessionClock,
        });

        static object Player(FighterFrame fighter) =>
            new { fighter.Slot, fighter.State, fighter.Action, fighter.Position, fighter.Facing, fighter.Life, fighter.HitPauseTime };
    }

    private void Write<T>(T row)
    {
        if (stopped || stream is null) return;
        try
        {
            byte[] line = JsonSerializer.SerializeToUtf8Bytes(row, JsonOptions);
            if (rows >= MaxRows || line.Length + 1 > MaxBytes - bytes)
            {
                Stop("output limit reached");
                return;
            }
            stream.Write(line);
            stream.WriteByte((byte)'\n');
            rows++;
            bytes += line.Length + 1;
        }
        catch (IOException error) { Stop(error.Message); }
    }

    private void Stop(string reason)
    {
        GD.PushWarning($"{description} stopped: {reason}");
        Dispose();
    }

    public void Dispose()
    {
        stopped = true;
        try { stream?.Dispose(); }
        catch (IOException error) { GD.PushWarning($"{description} could not be flushed: {error.Message}"); }
        stream = null;
    }
}
