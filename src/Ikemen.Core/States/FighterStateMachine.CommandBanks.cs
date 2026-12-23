// Ikemen GO v1.0.0 bytecode.go OC_command/OC_ex_selfcommand, char.go command and commandUpdate.
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Commands;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    // A subject must have sampled a borrowed command table BEFORE switching
    // state, otherwise a sequence spanning TargetState loses its first steps.
    private Dictionary<int, FighterCommandBuffer>? foreignCommandBanks;

    internal void ConfigureForeignCommandBanks(IReadOnlyCollection<FighterStateMachine> authors)
    {
        // A legacy caller can query another player while that player runs a
        // third author's state. Modern-only rosters need just SelfCommand banks.
        bool legacy = authors.Any(a => a.program.UsesLegacyCommand);
        Dictionary<int, FighterCommandBuffer>? banks = null;
        foreach (var author in authors)
        {
            if (author.PlayerNumber == PlayerNumber || (!legacy && !author.program.UsesSelfCommand)) continue;
            var definition = author.program.Commands;
            var previous = foreignCommandBanks?.GetValueOrDefault(author.PlayerNumber);
            var bank = previous?.Definition == definition ? previous : definition.CreatePlayer(commandDirections);
            (banks ??= new()).Add(author.PlayerNumber, bank);
        }
        foreignCommandBanks = banks;
    }

    // bytecode.go:2194-2212: stWgi selects the rule, but ss.sb.playerNo
    // selects the command table even during an actor-owned negative state.
    internal bool IsScriptCommandActive(FighterStateMachine origin, string name)
    {
        if (!CanReadCommandInput) return false;
        var bank = Commands;
        if (name != "recovery" && !origin.ExecutingStateOwner.program.UsesIkemenVersion)
        {
            int owner = stateOwner.PlayerNumber;
            if (owner != PlayerNumber)
            {
                if (foreignCommandBanks is null || !foreignCommandBanks.TryGetValue(owner, out var foreign)) return false;
                bank = foreign;
            }
            var source = origin.stateOwner.program.Commands;
            if (source != bank.Definition)
            {
                int position = source.Ordinal(name);
                if ((uint)position >= (uint)bank.Definition.Names.Count) return false;
                name = bank.Definition.Names[position];
            }
        }
        return bank.IsActiveForScript(name, IsHelper, !assertions.HasFlag(MovementAssertion.NoAiCheat));
    }

    internal bool IsSelfCommandActive(int authorSlot, string name)
    {
        if (!CanReadCommandInput) return false;
        var bank = authorSlot == PlayerNumber ? Commands : foreignCommandBanks?.GetValueOrDefault(authorSlot);
        if (bank is null) return false;
        bool canCheat = !assertions.HasFlag(MovementAssertion.NoAiCheat);
        if (!IsHelper || authorSlot != PlayerNumber)
            return bank.IsActiveForScript(name, IsHelper, canCheat);

        // A helper uses the root controller's selection without changing ordinary
        // Command (which has separate version and redirection compatibility rules).
        if (bank.IsActive(name, allowCpuShortcut: false)) return true;
        var rootCommands = RootCharacter.Commands;
        int index = rootCommands.CpuCommandIndex;
        return canCheat && rootCommands.IsCpuControlled &&
            index >= 0 && index < bank.Definition.Names.Count &&
            bank.Definition.Names[index] == name;
    }

    private Dictionary<int, FighterCommandBuffer>? CopyForeignCommandBanks()
    {
        if (foreignCommandBanks is null) return null;
        var copy = new Dictionary<int, FighterCommandBuffer>(foreignCommandBanks.Count);
        foreach (var (slot, buffer) in foreignCommandBanks) copy.Add(slot, buffer.Copy());
        return copy;
    }

    internal void ResetCommandBanks()
    {
        Commands.Reset();
        if (foreignCommandBanks is null) return;
        foreach (var bank in foreignCommandBanks.Values) bank.Reset();
    }

    private void ReleaseCommandCpu()
    {
        Commands.ReleaseCpuControl();
        if (foreignCommandBanks is null) return;
        foreach (var bank in foreignCommandBanks.Values) bank.ReleaseCpuControl();
    }

    private void AssertCommandBanks(string name, int duration, CombatRandom random)
    {
        (name, duration) = Commands.ResolveAssertion(name, duration, random);
        if (name.Length == 0) return;
        Commands.Assert(name, duration);
        if (foreignCommandBanks is null) return;
        foreach (var bank in foreignCommandBanks.Values) bank.Assert(name, duration);
    }
}
