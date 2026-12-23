// Port of Ikemen GO v1.0.0 input.go Command.Step, CommandList.Step, ClearName and GetState.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core.Commands;

/// <summary>Mutable command progress for one fighter. Step once, then query from its states.</summary>
public sealed class FighterCommandBuffer
{
    private readonly InputMemory memory;
    private readonly CommandProgress[] commands;
    private readonly Dictionary<string, CommandProgress[]> byName;
    private readonly HashSet<string> completedNames = new(StringComparer.Ordinal);
    private bool cpuControlled;
    private string? cpuCommand;
    public FighterCommandSet Definition { get; }

    internal int CpuCommandIndex { get; private set; } = -1;
    internal bool IsCpuControlled => cpuControlled;

    internal void SetCpuCommand(int index)
    {
        cpuControlled = true;
        CpuCommandIndex = index;
        cpuCommand = null;
        if (index < 0 || index >= Definition.Names.Count) return;
        string name = Definition.Names[index];
        var steps = byName[name][0].Definition.Steps;
        if (steps.Length > 1 || steps.Length == 1 && steps[0].Keys.Length > 1)
            cpuCommand = name;
    }
    internal void ReleaseCpuControl()
    {
        cpuControlled = false;
        CpuCommandIndex = -1;
        cpuCommand = null;
    }

    public static IReadOnlyList<string> CounterNames { get; } = Array.AsReadOnly(
        new[] { "U", "D", "L", "R", "B", "F", "N", "a", "b", "c", "x", "y", "z", "s", "d", "w", "m" });
    private static readonly Dictionary<string, Key> Counters =
        CounterNames.ToDictionary(name => name, Enum.Parse<Key>, StringComparer.Ordinal);

    internal FighterCommandBuffer(FighterCommandSet definition, CommandDefinition[] definitions,
        OpposingDirectionResolution resolution)
        : this(definition, new InputMemory(resolution), definitions.Select(c => new CommandProgress(c)).ToArray())
    {
    }

    private FighterCommandBuffer(FighterCommandSet definition, InputMemory memory, CommandProgress[] commands)
    {
        Definition = definition;
        this.memory = memory;
        this.commands = commands;
        byName = commands.GroupBy(c => c.Definition.Name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
    }

    internal FighterCommandBuffer Copy()
    {
        var copy = new FighterCommandBuffer(Definition, memory.Copy(), Array.ConvertAll(commands, command => command.Copy()))
        {
            cpuControlled = cpuControlled,
            CpuCommandIndex = CpuCommandIndex,
            cpuCommand = cpuCommand
        };
        copy.completedNames.UnionWith(completedNames);
        return copy;
    }

    public int InputTime(string name) => memory.Counter(Counters[name]);
    public int PreviousInputTime(string name) => memory.Counter(Counters[name], true);

    internal void Reset()
    {
        memory.Reset();
        completedNames.Clear();
        foreach (var command in commands) command.Reset();
    }

    public bool IsActive(string name) => IsActive(name, allowCpuShortcut: true);

    internal bool IsActive(string name, bool allowCpuShortcut)
    {
        if (allowCpuShortcut && name == cpuCommand) return true;
        if (byName.TryGetValue(name, out var alternatives))
            foreach (var command in alternatives)
                if (command.BufferTime > 0) return true;
        return false;
    }

    internal bool IsActiveForScript(string name, bool helper, bool allowCpuShortcut)
    {
        if (IsActive(name, allowCpuShortcut)) return true;
        return helper && allowCpuShortcut && cpuControlled &&
            CpuCommandIndex >= 0 && CpuCommandIndex < Definition.Names.Count &&
            string.Equals(Definition.Names[CpuCommandIndex], name, StringComparison.Ordinal);
    }

    internal (string Name, int Duration) ResolveAssertion(string name, int duration, Combat.CombatRandom random)
    {
        if (name.Length == 0)
        {
            if (Definition.Names.Count == 0) return (name, duration);
            name = Definition.Names[random.Range(0, Definition.Names.Count - 1)];
            if (duration <= 0) duration = Math.Max(1, byName[name][0].Definition.BufferTime);
        }
        return (name, duration);
    }

    internal void Assert(string name, int duration)
    {
        if (byName.TryGetValue(name, out var alternatives))
            foreach (var command in alternatives) command.SetBufferTime(duration);
    }

    /// <summary>True only on completion of the last CMD step, before subsequent buffer ticks.</summary>
    public bool CompletedThisTick(string name) => completedNames.Contains(name);

    public void Step(InputBits bits, int facing, bool hitPauseBuffer = false, bool pauseEndBuffer = false) =>
        Step(bits, facing, hitPauseBuffer, pauseEndBuffer, winMugen: false);

    internal void Step(InputBits bits, int facing, bool hitPauseBuffer, bool pauseEndBuffer, bool winMugen)
    {
        if (facing is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(facing));
        memory.Advance(bits, facing);
        completedNames.Clear();
        // char.go commandUpdate grants one extra tick only for buffered WinMUGEN
        // hitpause. Overlapping Pause/SuperPause never grants another base tick.
        int extra = hitPauseBuffer || pauseEndBuffer ? 1 : 0;
        if (winMugen && hitPauseBuffer) extra++;
        foreach (var command in commands)
            if (command.Step(memory, hitPauseBuffer, pauseEndBuffer, cpuControlled, extra))
                completedNames.Add(command.Definition.Name);
        foreach (var name in completedNames)
            foreach (var command in byName[name])
                if (command.Definition.BufferShared) command.ClearProgress();
    }
}

internal sealed class CommandProgress(CommandDefinition definition)
{
    internal CommandDefinition Definition { get; } = definition;
    internal int BufferTime { get; private set; }
    internal void SetBufferTime(int duration) => BufferTime = duration;
    private readonly bool[] completed = new bool[definition.Steps.Length];
    private readonly int[] ages = new int[definition.Steps.Length];
    private int elapsed;

    internal CommandProgress Copy()
    {
        var copy = new CommandProgress(Definition) { elapsed = elapsed, BufferTime = BufferTime };
        completed.CopyTo(copy.completed, 0);
        ages.CopyTo(copy.ages, 0);
        return copy;
    }

    public void ClearProgress()
    {
        elapsed = 0;
        Array.Clear(completed);
        Array.Clear(ages);
    }

    internal void Reset()
    {
        BufferTime = 0;
        ClearProgress();
    }

    public bool Step(InputMemory memory, bool hitPause, bool pauseEnd, bool cpuControlled, int extra)
    {
        if (!Definition.BufferHitPause) { hitPause = false; extra = 0; }
        if (!Definition.BufferPauseEnd) { pauseEnd = false; extra = 0; }
        if (BufferTime > 0 && !hitPause && !pauseEnd) BufferTime--;
        if (completed.Length == 0) return false;

        bool anyCompleted = false;
        for (int i = 0; i < completed.Length; i++)
        {
            if (!completed[i]) continue;
            ages[i]++;
            if (Definition.StepTime > 0 && ages[i] > Definition.StepTime)
            {
                completed[i] = false;
                ages[i] = 0;
            }
            else anyCompleted = true;
        }
        if (anyCompleted) elapsed++;
        else if (elapsed > 0) ClearProgress();

        foreach (int i in Definition.Order)
        {
            if (i > 0 && !completed[i - 1]) continue;
            var step = Definition.Steps[i];
            bool matched = Matches(step, memory);
            if (step.Greater && i > 0 && !completed[i] && GreaterCheckFail(step, memory))
            {
                completed[i - 1] = false;
                ages[i - 1] = 0;
                continue;
            }
            if (!matched) continue;
            completed[i] = true;
            ages[i] = 0;
            if (i == 0) elapsed = 0;
            else
            {
                completed[i - 1] = false;
                ages[i - 1] = 0;
            }
        }

        bool complete = completed[^1];
        if (!complete && (cpuControlled || elapsed < Definition.Time)) return false;
        ClearProgress();
        if (complete) BufferTime = Math.Max(BufferTime, Definition.BufferTime + extra);
        return complete;
    }

    private static bool Matches(CommandStep step, InputMemory memory)
    {
        foreach (var key in step.Keys)
        {
            int value = memory.State(key);
            bool match = key.Held ? value > 0 : value == 1;
            if (match && key.Charge > 1) match = memory.Charge(key) >= key.Charge;
            if (match == step.Any) return match;
        }
        return !step.Any;
    }

    private static readonly Key[] Relative = [Key.B, Key.F, Key.UF, Key.UB, Key.DF, Key.DB];
    private static readonly Key[] Absolute = [Key.L, Key.R, Key.UL, Key.UR, Key.DL, Key.DR];

    private static bool GreaterCheckFail(CommandStep step, InputMemory memory)
    {
        bool Disallowed(Key key)
        {
            bool release;
            if (memory.State(new(key)) == 1) release = false;
            else if (memory.State(new(key, Released: true)) == 1) release = true;
            else return false;
            foreach (var accepted in step.Keys)
                if (accepted.Key == key && accepted.Released == release) return false;
            return true;
        }
        if (Disallowed(Key.U) || Disallowed(Key.D)) return true;
        bool absolute = false;
        foreach (var k in step.Keys)
            if (k.Key is Key.L or Key.R or Key.UL or Key.UR or Key.DL or Key.DR) absolute = true;
        foreach (var key in absolute ? Absolute : Relative)
            if (Disallowed(key)) return true;
        for (var key = Key.a; key <= Key.m; key++)
            if (Disallowed(key)) return true;
        return false;
    }
}
