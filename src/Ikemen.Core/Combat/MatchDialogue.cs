// Ikemen GO v1.0.0 motif.go MotifDialogue and font.go StepTypewriter.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Ikemen.Core.Content;

namespace Ikemen.Core.Combat;

public sealed record DialogueCue(string Kind, int Side, int PlayerSlot, IReadOnlyList<string> Arguments);

public sealed record DialogueFrame(int OwnerSlot, int Line, int ActiveSide, int TalkingSide, bool TextVisible,
    string FirstName, string SecondName, string FirstText, string SecondText, IReadOnlyList<DialogueCue> Cues)
{
    public int OpponentSlot => OwnerSlot % 2 + 1;
}

internal sealed record DialogueTiming(bool AllowsControllers, bool LayoutEnabled, int Start, int End, int Switch, int Skip,
    int FirstDelay, int SecondDelay, InputBits SkipKeys, InputBits CancelKeys)
{
    internal static DialogueTiming Disabled { get; } = new(false, false, 0, 0, 0, 0, 2, 2, InputBits.A,
        InputBits.B | InputBits.C | InputBits.X | InputBits.Y | InputBits.Z | InputBits.S);

    internal static DialogueTiming Read(IEnumerable<CharacterSection> sections)
    {
        var info = sections.FirstOrDefault(s => s.Name == "dialogue " && s.Subname == "info");
        int Number(string field, int fallback) => info?.Get(field) is { Text.Length: > 0 } value
            ? CharacterIni.ReadInteger(value.Text) : fallback;
        InputBits Keys(string field, InputBits fallback)
        {
            if (info?.Get(field) is not { } value) return fallback;
            const string keys = "UDLRabcxyzsdwm";
            var result = InputBits.None;
            foreach (string token in value.Text.Split(',', StringSplitOptions.TrimEntries))
            {
                int key = token switch
                {
                    "B" or "LS_X-" => 2, "F" or "LS_X+" => 3, "LS_Y-" => 0, "LS_Y+" => 1,
                    _ => token.Length == 1 ? keys.IndexOf(token[0]) : -1
                };
                if (key >= 0) result |= (InputBits)(1 << key);
            }
            return result;
        }
        bool enabled = info?.Get("enabled")?.Text is "1" or "t" or "T" or "true" or "True" or "TRUE";
        return new(true, enabled, Number("starttime", 0), Number("endtime", 0),
            Number("switchtime", 0), Number("skiptime", 0), Number("p1.text.textdelay", 2), Number("p2.text.textdelay", 2),
            Keys("skip.key", Disabled.SkipKeys), Keys("cancel.key", Disabled.CancelKeys));
    }
}

internal sealed class MatchDialogue(MatchDefinition definition, CombatRandom initialRandom)
{
    private sealed record Token(int Offset, string Kind, int Side, string Redirection, string[] Arguments);
    private sealed record Line(int Side, string Text, Token[] Tokens);

    private static readonly Regex Tags = new("<([^>]+)>", RegexOptions.CultureInvariant);
    private static readonly Regex InlineNames = new("<(displayname|name)=([^>]+)>",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex SideAndKind = new("^p([0-9]+)([a-z]+)$", RegexOptions.CultureInvariant);

    private CombatRandom random = initialRandom;
    private Dictionary<int, string[]> pending = new();
    private string[] names = ["", ""], visibleText = ["", ""];
    private Line[] lines = [];
    private int forcedSlot, ownerSlot, counter, lineIndex, activeSide, talkingSide;
    private int typed, delay, wait, switchCounter, endCounter, nextToken;
    private bool fullyTyped, hideBars;
    private InputBits[] previousButtons = new InputBits[8];

    internal Func<int, string?>? LiveDisplayName { get; set; }
    private string ReadDisplayName(int slot) => LiveDisplayName?.Invoke(slot) ?? Fighter(slot).DisplayName;

    internal bool AllowsControllers => definition.Dialogue.AllowsControllers;
    internal bool LayoutEnabled => definition.Dialogue.LayoutEnabled;
    internal bool Active => lines.Length > 0;
    internal bool Forced => forcedSlot != 0;
    internal bool HasScriptDialogue => Forced ? pending.ContainsKey(forcedSlot) : pending.Count > 0;
    // A mode can accept dialogue controllers when its motif layout disables drawing.
    // The original still suppresses the normal final-round fade for queued dialogue in that case.
    internal bool MatchEndPending => AllowsControllers && !Forced && !MatchEndDone && pending.Count > 0;
    internal bool AtMatchEnd { get; private set; }
    internal bool MatchEndDone { get; private set; }
    internal bool AwaitingCancel => Active && lineIndex >= lines.Length && definition.Dialogue.End == 0;
    internal bool HideHud => hideBars || Active;
    internal DialogueFrame? Frame { get; private set; }

    internal MatchDialogue Copy(CombatRandom matchRandom)
    {
        var copy = (MatchDialogue)MemberwiseClone();
        copy.random = matchRandom;
        copy.pending = pending.ToDictionary(entry => entry.Key, entry => (string[])entry.Value.Clone());
        copy.names = (string[])names.Clone();
        copy.visibleText = (string[])visibleText.Clone();
        copy.lines = (Line[])lines.Clone();
        copy.previousButtons = (InputBits[])previousButtons.Clone();
        return copy;
    }

    internal void Queue(int slot, string[] text, bool? hideHud, bool force)
    {
        if (hideHud is { } hidden) hideBars = hidden;
        if (text.Length > 0) pending[slot] = text;
        if (force) forcedSlot = slot;
    }

    internal void ResetRound()
    {
        Finish();
        MatchEndDone = false;
    }

    internal void Advance(TwoPlayerInputFrame raw, IReadOnlyList<PlayerSlotInput>? partners, bool atOpening, bool atMatchEnd)
    {
        if (!LayoutEnabled) return;
        // System.uiRawInput with controller -1 accepts new presses from any controller.
        Span<InputBits> buttons = stackalloc InputBits[previousButtons.Length];
        buttons.Clear();
        buttons[0] = raw.Player1;
        buttons[1] = raw.Player2;
        if (partners is not null)
            foreach (var partner in partners) buttons[partner.Slot - 1] = partner.Buttons;
        InputBits pressed = InputBits.None;
        for (int slot = 0; slot < buttons.Length; slot++)
            pressed |= buttons[slot] & ~previousButtons[slot];
        buttons.CopyTo(previousButtons);
        List<DialogueCue> cues = new();
        if (Active) Step(pressed, cues);
        // System.uiAction steps an active motif before detecting a newly queued dialogue.
        if (!Active && (atOpening || atMatchEnd || Forced)) Start(atMatchEnd && !Forced);
        Frame = Active
            ? new(ownerSlot, lineIndex, activeSide, talkingSide, counter >= definition.Dialogue.Start,
                names[0], names[1], visibleText[0], visibleText[1], cues.AsReadOnly())
            : null;
    }

    private void Start(bool atMatchEnd)
    {
        if (forcedSlot != 0)
        {
            if (!pending.ContainsKey(forcedSlot)) return;
            ownerSlot = forcedSlot;
        }
        else
        {
            int[] chosenSlots = pending.Keys.Order().ToArray();
            if (chosenSlots.Length == 0) return;
            ownerSlot = chosenSlots[random.Range(0, chosenSlots.Length - 1)];
        }

        lines = pending[ownerSlot].Select(ParseLine).ToArray();
        AtMatchEnd = atMatchEnd;
        names[0] = ReadDisplayName(ownerSlot);
        names[1] = ReadDisplayName(Resolve("enemy"));
        activeSide = -1;
    }

    private void Step(InputBits pressed, List<DialogueCue> cues)
    {
        var timing = definition.Dialogue;
        if ((pressed & timing.CancelKeys) != 0)
        {
            Finish();
            return;
        }
        if (counter < timing.Start && ++counter < timing.Start) return;
        if (lineIndex >= lines.Length)
        {
            if (endCounter == 0) endCounter = timing.End;
            else if (--endCounter <= 0)
            {
                Finish();
                return;
            }
            counter++;
            return;
        }

        var line = lines[lineIndex];
        activeSide = line.Side;
        int length = RuneCount(line.Text);
        bool wasTyped = fullyTyped;
        if (counter >= timing.Skip && (pressed & timing.SkipKeys) != 0)
        {
            if (fullyTyped)
            {
                AdvanceLine(line);
                return;
            }
            typed = length;
            fullyTyped = true;
            switchCounter = wait = 0;
        }

        if (wait > 0) wait--;
        else if (!fullyTyped)
        {
            int charDelay = line.Side switch { 1 => timing.FirstDelay, 2 => timing.SecondDelay, _ => 1 };
            if (length == 0 || charDelay <= 0) typed = length;
            else if (delay <= 0)
            {
                typed++;
                delay = charDelay - 1;
            }
            else delay--;
        }
        string text = line.Text;
        while (nextToken < line.Tokens.Length && line.Tokens[nextToken].Offset <= Math.Min(typed, length))
        {
            var token = line.Tokens[nextToken++];
            if (token.Kind == "clear")
            {
                text = "";
                lines[lineIndex] = line = line with { Text = "" };
            }
            else if (token.Kind == "wait")
            {
                if (token.Arguments.Length > 0 && float.TryParse(token.Arguments[0], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out float delayFrames)) wait = (int)delayFrames;
            }
            else
            {
                int player = Resolve(token.Redirection);
                if (token.Kind == "name" && token.Side is 1 or 2)
                {
                    string name = player == 0 ? token.Arguments.FirstOrDefault() ?? token.Redirection : ReadDisplayName(player);
                    if (name.Length > 0) names[token.Side - 1] = name;
                }
                cues.Add(new(token.Kind, token.Side, player, Array.AsReadOnly(token.Arguments)));
            }
        }

        int visible = Math.Min(typed, RuneCount(text));
        if (visible >= RuneCount(text) && !wasTyped)
        {
            fullyTyped = true;
            switchCounter = 0;
        }
        if (fullyTyped && wait <= 0 && ++switchCounter >= timing.Switch)
        {
            AdvanceLine(line);
            return;
        }
        if (line.Side is 1 or 2)
        {
            int end = 0;
            foreach (var rune in text.EnumerateRunes())
            {
                if (visible-- <= 0) break;
                end += rune.Utf16SequenceLength;
            }
            visibleText[line.Side - 1] = text[..end].Replace("\\n", "\n", StringComparison.Ordinal);
        }
        talkingSide = wait == 0 && !fullyTyped && line.Side is 1 or 2 ? line.Side : 0;
        counter++;
    }

    private void AdvanceLine(Line current)
    {
        lineIndex++;
        if (lineIndex < lines.Length && lines[lineIndex].Side == current.Side && current.Side is 1 or 2)
            visibleText[current.Side - 1] = "";
        fullyTyped = false;
        typed = wait = delay = switchCounter = nextToken = 0;
    }

    private void Finish()
    {
        MatchEndDone |= AtMatchEnd;
        AtMatchEnd = false;
        pending.Clear();
        visibleText[0] = visibleText[1] = "";
        lines = [];
        ownerSlot = forcedSlot = counter = lineIndex = activeSide = talkingSide = endCounter = 0;
        typed = delay = switchCounter = wait = nextToken = 0;
        fullyTyped = hideBars = false;
        Frame = null;
    }

    private MatchDefinition.Fighter Fighter(int slot) => definition.GetActiveMember(slot).Fighter;

    private Line ParseLine(string raw)
    {
        string WithNames(Match match) => Resolve(match.Groups[2].Value) is int slot and > 0
            ? match.Groups[1].Value.Equals("displayname", StringComparison.OrdinalIgnoreCase)
                ? ReadDisplayName(slot) : Fighter(slot).Name
            : "";
        raw = InlineNames.Replace(raw, WithNames);
        var text = new StringBuilder();
        var tokens = new List<Token>();
        int side = 1, end = 0, runes = 0;
        foreach (Match match in Tags.Matches(raw))
        {
            string segment = raw[end..match.Index];
            text.Append(segment);
            runes += RuneCount(segment);
            string tag = match.Groups[1].Value.Trim().ToLowerInvariant();
            int equal = tag.IndexOf('=');
            if (tag.StartsWith('p') && int.TryParse(tag.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int speaker))
                side = speaker;
            else if (equal >= 0)
                tokens.Add(ParseToken(runes, tag[..equal].Trim(), match.Groups[1].Value.Split('=', 2)[1]));
            end = match.Index + match.Length;
        }
        text.Append(raw[end..]);
        return new(side, text.ToString().Trim(), tokens.AsEnumerable().Reverse().OrderBy(token => token.Offset).ToArray());
    }

    private static Token ParseToken(int offset, string kind, string value)
    {
        int side = -1;
        var prefixed = SideAndKind.Match(kind);
        if (prefixed.Success)
        {
            side = CharacterIni.ReadInteger(prefixed.Groups[1].Value);
            kind = prefixed.Groups[2].Value;
        }
        string[] arguments = value.Split(',', StringSplitOptions.TrimEntries);
        if (int.TryParse(arguments[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            return new(offset, kind, side, "", arguments);
        return new(offset, kind, side, arguments[0], arguments[1..]);
    }

    private int Resolve(string redirection)
    {
        string redirect = redirection.Trim().ToLowerInvariant();
        if (redirect == "self") return ownerSlot;
        int separator = redirect.IndexOf('(');
        string kind = separator < 0 ? redirect : redirect[..separator].Trim();
        string argument = separator < 0 ? "" : redirect[(separator + 1)..].TrimEnd(')').Trim();
        int number = CharacterIni.ReadInteger(argument);
        return kind switch
        {
            "playerno" => definition.ActivePlayerSlots.Contains(number) ? number : 0,
            "enemy" => Members(partner: false).ElementAtOrDefault(number),
            "partner" => Members(partner: true).ElementAtOrDefault(Math.Max(0, number)),
            "enemyname" => Members(partner: false).FirstOrDefault(HasName),
            "partnername" => Members(partner: true).FirstOrDefault(HasName),
            _ => 0
        };

        IEnumerable<int> Members(bool partner) => definition.ActivePlayerSlots
            .Where(slot => slot != ownerSlot && ((slot % 2 == ownerSlot % 2) == partner));
        bool HasName(int slot) => string.Equals(Fighter(slot).Name, argument, StringComparison.OrdinalIgnoreCase);
    }

    private static int RuneCount(string value) => value.EnumerateRunes().Count();
}
