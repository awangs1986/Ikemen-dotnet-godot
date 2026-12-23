using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Godot;
using Ikemen.Core.Sprites;

namespace Ikemen.Authoring;

// Emits the same CMD, CNS and AIR consumed by the translated loaders and the original engine.
internal static class MoveSourceWriter
{
    internal sealed record Sources(string Command, string State, string Animation);
    private static readonly Regex ActionHeader = new(@"^\s*\[\s*begin\s+action\s+(-?\d+)\s*\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static Sources Compile(FighterMovesResource fighter, string baseAir, IndexedSpriteArchive sprites)
    {
        var commands = new HashSet<string>(StringComparer.Ordinal);
        var states = new HashSet<int>();
        var actions = new HashSet<int>();
        var input = new StringBuilder();
        var entries = new StringBuilder("[Statedef -1]\n");
        foreach (var cmd in fighter.Commands)
        {
            if (cmd is null || string.IsNullOrWhiteSpace(cmd.CommandName) || cmd.CommandName.IndexOfAny(['"', '\n', '\r']) >= 0
                || string.IsNullOrWhiteSpace(cmd.Sequence))
                throw new InvalidDataException("Commands: supply a command name and button sequence.");
            commands.Add(cmd.CommandName);  // Named alternatives are legal CMD.
            input.AppendLine($"[Command]\nname = \"{cmd.CommandName}\"\ncommand = {cmd.Sequence}\ntime = {cmd.Time}\nbuffer.time = {cmd.BufferTime}\nbuffer.hitpause = {(cmd.BufferHitPause ? 1 : 0)}\n");
            if (cmd.EnterStateOnControl >= 0)
                entries.AppendLine($"[State -1, {cmd.CommandName}]\ntype = ChangeState\ntriggerall = Ctrl\ntrigger1 = Command = \"{cmd.CommandName}\"\nvalue = {cmd.EnterStateOnControl}\n");
        }
        input.Append(entries);

        var animation = new StringBuilder();
        foreach (var action in fighter.Actions)
        {
            if (action is null || !actions.Add(action.ActionNumber))
                throw new InvalidDataException($"Actions: missing or duplicate action {action?.ActionNumber}.");
            WriteAction(action, sprites, animation);
        }
        var available = new HashSet<int>(actions);
        bool keep = true;
        using (var inherited = new StringReader(baseAir))
        {
            while (inherited.ReadLine() is { } line)
            {
                var header = ActionHeader.Match(line.TrimStart('\uFEFF'));
                if (header.Success)
                {
                    int id = int.Parse(header.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                    keep = !actions.Contains(id);
                    available.Add(id);
                }
                if (keep) animation.AppendLine(line);
            }
        }
        var stateText = new StringBuilder();
        foreach (var move in fighter.Moves)
        {
            if (move is null || move.StateNumber < 0 || !states.Add(move.StateNumber))
                throw new InvalidDataException($"Moves: missing or duplicate state {move?.StateNumber}.");
            if (!available.Contains(move.ActionNumber))
                throw new InvalidDataException($"Moves[{move.StateNumber}].ActionNumber: missing AIR action {move.ActionNumber}.");
            WriteState(move, commands, stateText);
        }
        foreach (var move in fighter.Moves)
            if (move.CancelToState >= 0 && !states.Contains(move.CancelToState))
                throw new InvalidDataException($"Moves[{move.StateNumber}].CancelToState: missing authored state {move.CancelToState}.");
        return new(input.ToString().ReplaceLineEndings("\n"), stateText.ToString().ReplaceLineEndings("\n"), animation.ToString().ReplaceLineEndings("\n"));
    }

    private static void WriteAction(FighterActionResource action, IndexedSpriteArchive sprites, StringBuilder text)
    {
        string path = $"Actions[{action.ActionNumber}]";
        if (action.Elements.Count == 0 || action.LoopFromElement < -1 || action.LoopFromElement >= action.Elements.Count)
            throw new InvalidDataException($"{path}: supply elements and a valid zero-based loop start.");
        text.AppendLine($"[Begin Action {action.ActionNumber}]");
        for (int i = 0; i < action.Elements.Count; i++)
        {
            var element = action.Elements[i];
            if (element is null || element.Ticks < -1) throw new InvalidDataException($"{path}.Elements[{i}]: invalid frame duration.");
            if (element.Sprite.X >= 0 && sprites.Find(element.Sprite.X, element.Sprite.Y) is null)
                throw new InvalidDataException($"{path}.Elements[{i}].Sprite: no sprite {element.Sprite.X},{element.Sprite.Y} in {sprites.Source}.");
            if (i == action.LoopFromElement) text.AppendLine("LoopStart");
            WriteBoxes(text, "Clsn1", element.AttackBoxes);
            WriteBoxes(text, "Clsn2", element.HurtBoxes);
            string flip = (element.FlipHorizontal ? "H" : "") + (element.FlipVertical ? "V" : "");
            text.AppendLine($"{element.Sprite.X},{element.Sprite.Y},{element.Offset.X},{element.Offset.Y},{element.Ticks}" +
                            (flip.Length == 0 ? "" : "," + flip));
        }
        text.AppendLine();
    }

    private static void WriteBoxes(StringBuilder text, string type, global::Godot.Collections.Array<Vector4I> boxes)
    {
        text.AppendLine($"{type}: {boxes.Count}");
        for (int i = 0; i < boxes.Count; i++)
        {
            var b = boxes[i];
            text.AppendLine($"{type}[{i}] = {b.X},{b.Y},{b.Z},{b.W}");
        }
    }

    private static void WriteState(FighterMoveResource move, HashSet<string> commands, StringBuilder text)
    {
        int n = move.StateNumber;
        text.AppendLine($"[Statedef {n}]\ntype = S\nmovetype = A\nphysics = N\nanim = {move.ActionNumber}\nctrl = 0\nvelset = 0,0\n");
        text.AppendLine($"[State {n}, attack]\ntype = HitDef\ntrigger1 = Time = {move.HitDefAt}\nattr = {move.AttackAttribute}");
        text.AppendLine($"damage = {move.Damage.X},{move.Damage.Y}\npausetime = {move.HitPause.X},{move.HitPause.Y}\nguard.pausetime = {move.GuardPause.X},{move.GuardPause.Y}");
        text.AppendLine($"ground.hittime = {move.HitStun}\nguard.hittime = {move.GuardStun}");
        text.AppendLine(move.OtherHitParameters.Trim());
        if (move.CancelToState >= 0)
        {
            if (move.CancelWindow.X < 0 || move.CancelWindow.Y < move.CancelWindow.X)
                throw new InvalidDataException($"Moves[{n}].CancelWindow: end {move.CancelWindow.Y} precedes start {move.CancelWindow.X} or start is negative.");
            if (!commands.Contains(move.CancelCommand))
                throw new InvalidDataException($"Moves[{n}].CancelCommand: undefined command '{move.CancelCommand}'.");
            text.AppendLine($"\n[State {n}, cancel]\ntype = ChangeState");
            if (move.RequiredContact == CancelContact.Hit) text.AppendLine("triggerall = MoveHit > 0\ntriggerall = MoveGuarded = 0");
            if (move.RequiredContact == CancelContact.Guarded) text.AppendLine("triggerall = MoveGuarded > 0\ntriggerall = MoveHit = 0");
            if (move.RequiredContact == CancelContact.Contact) text.AppendLine("triggerall = MoveContact > 0");
            text.AppendLine($"triggerall = Command = \"{move.CancelCommand}\"\ntrigger1 = Time >= {move.CancelWindow.X}\ntrigger1 = Time <= {move.CancelWindow.Y}\nvalue = {move.CancelToState}");
        }
        text.AppendLine($"\n[State {n}, recover]\ntype = ChangeState\ntrigger1 = AnimTime = 0\nvalue = {move.RecoveryState}\n");
    }
}
