using System.Text.Json;
using Ikemen.Core.Combat;

internal static class SnapshotBranches
{
    internal static List<CombatFrame> Run(FightingMatch match, CombatInputTape main, int next,
        CombatInputTape alternate, string directory, EffectCommands? effects, MatchDefinition assets)
    {
        if (next < 0 || next >= main.Frames.Count || next >= alternate.Frames.Count ||
            alternate.Seed != main.Seed || alternate.PreMatchTime != main.PreMatchTime ||
            !main.Frames.Take(next).SequenceEqual(alternate.Frames.Take(next)))
            throw new ArgumentException("Snapshot branches need a valid boundary and the same seed, clock and input prefix.");
        if (Directory.Exists(directory))
            throw new IOException("Snapshot branch output directory already exists.");

        var prefix = main.Frames.Take(next).Select(input => effects?.Step(match, input, assets) ?? match.Step(input)).ToList();
        var saved = match.CaptureSnapshot();
        if (saved.NextFrame != next)
            throw new InvalidOperationException("The snapshot must resume at the first unconsumed input.");

        Directory.CreateDirectory(directory);
        CombatTrace.WriteDetails(Path.Combine(directory, "boundary.json"), prefix.TakeLast(1));
        var operations = new List<object> { new { kind = "capture", branch = "a", next_input = saved.NextFrame } };
        prefix.AddRange(main.Frames.Skip(next).Select(input => effects?.Step(match, input, assets) ?? match.Step(input)));

        foreach (var (name, tape) in new[] { ("b", alternate), ("a", main), ("a-repeat", main) })
        {
            var restored = saved.Restore();
            if (restored.NextFrame != next)
                throw new InvalidOperationException("The restored branch must resume at the captured input.");
            operations.Add(new { kind = "restore", branch = name, next_input = restored.NextFrame });
            var tail = effects is null ? null : new EffectCommands();
            var frames = tape.Frames.Skip(next)
                .Select(input => tail?.Step(restored, input, assets) ?? restored.Step(input)).ToArray();
            CombatTrace.Write(Path.Combine(directory, name + ".json"), tape.Seed, frames);
            CombatTrace.WriteDetails(Path.Combine(directory, name + "-details.json"), frames);
            tail?.Write(Path.Combine(directory, name + "-effects.json"), frames);
        }

        using var receipt = File.Open(Path.Combine(directory, "operations.json"), FileMode.CreateNew);
        JsonSerializer.Serialize(receipt, operations);
        return prefix;
    }
}
