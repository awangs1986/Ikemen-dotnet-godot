using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Ikemen.Core.Combat;

/// <summary>Diagnostic tape and trace for the pinned Go observer. Public Ikemen replay files use a separate format.</summary>
public sealed record CombatInputTape(int Seed, IReadOnlyList<TwoPlayerInputFrame> Frames)
{
    public int PreMatchTime { get; init; }

    public static CombatInputTape Read(string path)
    {
        using var source = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = source.RootElement;
        if (root.GetProperty("schema").GetInt32() != 1) throw new InvalidDataException("Expected input schema 1.");
        return ReadFrames(root);
    }

    internal static CombatInputTape ReadFrames(JsonElement root)
    {
        int seed = root.GetProperty("seed").GetInt32();
        if (seed <= 0 || seed == int.MaxValue) throw new InvalidDataException("Invalid reference RNG seed.");
        var inputs = new List<TwoPlayerInputFrame>();
        var digital = root.GetProperty("inputs");
        bool hasAnalog = root.TryGetProperty("analog", out var analog);
        if (hasAnalog && analog.GetArrayLength() != digital.GetArrayLength())
            throw new InvalidDataException("Analog input must include both player slots for every input frame.");
        bool hasRoundSkips = root.TryGetProperty("round_skip", out var roundSkips);
        if (hasRoundSkips && roundSkips.GetArrayLength() != digital.GetArrayLength())
            throw new InvalidDataException("Round-skip requests must include a value for every input frame.");
        foreach (var row in digital.EnumerateArray())
        {
            if (row.GetArrayLength() != 2) throw new InvalidDataException($"Input {inputs.Count} requires two player slots.");
            int p1 = row[0].GetInt32(), p2 = row[1].GetInt32();
            if ((uint)p1 > 0x3fff || (uint)p2 > 0x3fff)
                throw new InvalidDataException($"Input {inputs.Count} exceeds the 14 physical input bits.");
            var input = new TwoPlayerInputFrame(inputs.Count, (InputBits)p1, (InputBits)p2)
            {
                RoundSkipRequested = hasRoundSkips && roundSkips[inputs.Count].GetBoolean()
            };
            if (hasAnalog)
            {
                var pair = analog[inputs.Count];
                if (pair.GetArrayLength() != 2)
                    throw new InvalidDataException($"Analog input {inputs.Count} requires two player slots.");
                input = input with { Analog1 = ReadAnalog(pair[0]), Analog2 = ReadAnalog(pair[1]) };
            }
            inputs.Add(input);
        }
        if (inputs.Count == 0) throw new InvalidDataException("The diagnostic tape contains no frames.");
        return new(seed, inputs.AsReadOnly())
        {
            PreMatchTime = root.TryGetProperty("preMatchTime", out var offset) ? offset.GetInt32() : 0
        };
    }

    private static PlayerAnalogInput ReadAnalog(JsonElement axes)
    {
        if (axes.GetArrayLength() != 6)
            throw new InvalidDataException("An analog slot requires all six axes.");
        return new(axes[0].GetSByte(), axes[1].GetSByte(), axes[2].GetSByte(), axes[3].GetSByte(),
            axes[4].GetSByte(), axes[5].GetSByte());
    }
}

public static class CombatTrace
{
    public static void WriteRounds(string path, IEnumerable<CombatFrame> frames)
    {
        static object Player(FighterFrame p) => new
        {
            alive = p.Recovery.Alive, control = p.Control, down_time = p.Recovery.DownTime, fall = p.Recovery.Falling,
            hit_animation_type = p.Hit.HitAnimationType,
            fall_count = p.Recovery.FallCount, over_alive = p.Recovery.OverAlive, over_ko = p.Recovery.OverKo,
            victory_sound = p.SoundChannels.Any(sound => sound.Channel == 2),
            power = p.Hit.Power, velocity = new[] { p.Velocity.X, p.Velocity.Y, p.Velocity.Z }
        };
        var rows = frames.Select(f => new { frame = f.Frame, round = f.Round.Number, intro = f.Round.Intro,
            finish = (int)f.Round.Finish, winner = f.Round.Winner, wins = new[] { f.Round.FirstWins, f.Round.SecondWins },
            draws = f.Round.Draws, round_over = f.Round.Over, match_over = f.Round.MatchOver,
            players = new[] { Player(f.Player1), Player(f.Player2) } });
        using var output = File.Create(path);
        JsonSerializer.Serialize(output, rows);
    }

    private static object ObserverPlayer(FighterFrame p) => new
    {
        state = p.State, state_time = p.StateTime, action = p.Action,
        air_element = p.Animation?.ElementIndex, air_element_time = p.Animation?.ElementTime,
        draw_element = p.Presented?.ElementIndex, position = new[] { p.Position.X, p.Position.Y, p.Position.Z },
        facing = p.Facing, life = p.Life, hit_pause_time = p.HitPauseTime
    };

    public static void WriteDetails(string path, IEnumerable<CombatFrame> frames)
    {
        using var output = File.Create(path);
        JsonSerializer.Serialize(output, frames, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower });
    }

    public static void Write(string path, int seed, IEnumerable<CombatFrame> frames)
    {
        var rows = frames.Select(f => new
        {
            frame = f.Frame, tick = f.Tick, round_state = f.RoundState, time = f.Time, rng_state = f.RngState,
            input = new[] { (short)f.Input.Player1, (short)f.Input.Player2 },
            players = new[] { ObserverPlayer(f.Player1), ObserverPlayer(f.Player2) }
        });
        using var output = File.Create(path);
        JsonSerializer.Serialize(output, new { schema = 1, seed, frames = rows });
    }
}
