// Ikemen GO input.go AiInput.Update and char.go CharList.commandUpdate.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

internal sealed class CpuCommandInput(float level)
{
    private static readonly InputBits[] Directions =
    [
        InputBits.Up, InputBits.Up | InputBits.Right, InputBits.Right, InputBits.Right | InputBits.Down,
        InputBits.Down, InputBits.Down | InputBits.Left, InputBits.Left, InputBits.Left | InputBits.Up
    ];
    private static readonly InputBits[] Buttons =
        [InputBits.A, InputBits.B, InputBits.C, InputBits.X, InputBits.Y, InputBits.Z, InputBits.D, InputBits.W, InputBits.S];

    private readonly int[] held = new int[Buttons.Length];
    private int direction, directionTime;
    internal float Level { get; set; } = level;

    internal CpuCommandInput Copy()
    {
        var copy = new CpuCommandInput(Level) { direction = direction, directionTime = directionTime };
        held.CopyTo(copy.held, 0);
        return copy;
    }

    internal static CpuCommandInput? ForLevel(float level)
    {
        if (!float.IsFinite(level) || level is < 0 or > 8) throw new ArgumentOutOfRangeException(nameof(level));
        return level == 0 ? null : new(level);
    }

    internal InputBits Sample(FighterStateMachine fighter, CombatRandom random, int intro, int roundState, bool updateCommand)
    {
        // A borrowed state uses its owner's command list to size the draw. The fighter
        // resolves that index on its own list for commands such as recovery.
        int selected = -1;
        int commandGroups = fighter.StateOwner.Commands.Definition.Names.Count;
        if (roundState == 2 && random.RangeFloat(0, Level / 2f + 32f) > 32 && commandGroups > 0)
            selected = random.Range(0, commandGroups - 1);
        // The upstream draw still advances RNG when commandUpdate clears this fighter's buffer.
        if (updateCommand) fighter.Commands.SetCpuCommand(selected);
        // InputUpdate skips the random button generator entirely, preserving held counters and RNG.
        if (fighter.SuppressesAiButtonJam) return InputBits.None;
        if (intro != 0)
        {
            directionTime = 0;
            Array.Clear(held);
            return InputBits.None;
        }

        if (Jam(ref directionTime, random, 15, 60)) direction = random.Range(0, 7);
        var bits = directionTime == 0 ? InputBits.None : Directions[direction];
        int chance = (int)((-11.25f * Level + 165f) * 7f);
        for (int i = 0; i < Buttons.Length; i++)
        {
            Jam(ref held[i], random, Buttons[i] == InputBits.S ? 3600 : chance, 30);
            if (held[i] != 0) bits |= Buttons[i];
        }
        return bits;
    }

    // The offline backend reads the held pad state before the next character update.
    internal InputBits HeldButtons
    {
        get
        {
            var bits = directionTime == 0 ? InputBits.None : Directions[direction];
            for (int i = 0; i < Buttons.Length; i++)
                if (held[i] != 0) bits |= Buttons[i];
            return bits;
        }
    }

    private static bool Jam(ref int remaining, CombatRandom random, int chance, int duration)
    {
        if (--remaining > 0) return false;
        if (random.Range(1, chance) == 1)
        {
            remaining = random.Range(1, duration);
            return true;
        }
        remaining = 0;
        return false;
    }
}
