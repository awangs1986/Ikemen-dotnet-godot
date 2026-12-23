using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ikemen.Core.Combat;

/// <summary>Optional timing adjustments for one match definition. Unspecified fields use the game content.</summary>
/// <remarks>Supply the parameters before loading a match. They are shared by its fighters and retained by diagnostic replays.</remarks>
public sealed record CombatParameters
{
    private static readonly JsonSerializerOptions FileOptions = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>Reads the combat-parameters.json format used by the desktop game and MatchTrace.</summary>
    public static CombatParameters Read(string path)
    {
        using var file = File.OpenRead(path);
        try
        {
            var parameters = JsonSerializer.Deserialize<CombatParameters>(file, FileOptions)
                ?? throw new JsonException("Expected an object containing the timing overrides.");
            parameters.Validate();
            return parameters;
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"{path}: {error.Message}", error);
        }
    }

    /// <summary>Overrides for authored round clocks and KO slowdown.</summary>
    public RoundTimingParameters? Round { get; init; }
    /// <summary>Overrides for authored command recognition and buffering windows.</summary>
    public CommandTimingParameters? Commands { get; init; }
    /// <summary>Overrides for the attacker and defender on clean hits and guards.</summary>
    public HitPauseParameters? HitPause { get; init; }

    private readonly IReadOnlyList<MoveTimingParameters>? moves;

    /// <summary>Optional adjustments keyed by character DEF and active state. Rule order has no effect.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<MoveTimingParameters>? Moves
    {
        get => moves;
        init
        {
            if (value is not { Count: > 0 }) { moves = null; return; }
            if (value.Any(move => move is null)) throw new ArgumentException("Moves contains a null rule.");
            // Snapshot the caller's list. A running match and its replay must keep the same rules.
            moves = Array.AsReadOnly(value.OrderBy(move => move.Character, StringComparer.Ordinal)
                .ThenBy(move => move.State).ToArray());
        }
    }

    public bool Equals(CombatParameters? other) => other is not null &&
        Round == other.Round && Commands == other.Commands && HitPause == other.HitPause &&
        (moves == other.moves || moves is not null && other.moves is not null && moves.SequenceEqual(other.moves));

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Round);
        hash.Add(Commands);
        hash.Add(HitPause);
        if (moves is not null) foreach (var move in moves) hash.Add(move);
        return hash.ToHashCode();
    }

    internal void Validate()
    {
        Round?.Validate();
        Commands?.Validate();
        HitPause?.Validate();
        if (moves is null) return;
        MoveTimingParameters? previous = null;
        foreach (var move in moves)
        {
            move.Validate();
            if (previous is not null && previous.Character == move.Character && previous.State == move.State)
                throw new ArgumentException($"Duplicate move timing for {move.Character}, state {move.State}.");
            previous = move;
        }
    }

    internal static void ValidateFrames(int? value, string property, int minimum = 0, int maximum = int.MaxValue)
    {
        if (value is { } frames && (frames < minimum || frames > maximum))
            throw new ArgumentOutOfRangeException(property, frames, $"Expected a frame count from {minimum} to {maximum}.");
    }
}
