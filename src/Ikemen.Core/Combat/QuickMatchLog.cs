// Ikemen GO v1.0.0 stats.go nextRound/finalizeMatch and main.lua f_printTable.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Ikemen.Core.Combat;

/// <summary>Collects end-of-round snapshots and writes the public -log file when a quick match exits.</summary>
public sealed class QuickMatchLog(MatchDefinition definition, float player1Ai, float player2Ai, int palette1, int palette2, long startFrame = 0)
{
    private sealed record FighterResult(string Name, int ID, int MemberNo, int SelectNo, float AILevel, int PalNo,
        int Life, int LifeMax, int WinQuote, bool Win, bool WinKO, bool WinTime, bool WinPerfect, bool WinClutch,
        bool WinSpecial, bool WinHyper, bool DrawGame, bool KO, bool OverKO);
    private sealed record RoundResult(int Index, int Timer, int[] Score, FighterResult[][] Fighters);

    private readonly List<RoundResult> rounds = new();
    private long nextFrame = startFrame;
    private int activeTicks;
    private bool decided;
    private RoundFrame? final;

    public void Observe(CombatFrame frame)
    {
        if (final is not null || frame.Frame != nextFrame || frame.Round.Number != rounds.Count + 1)
            throw new InvalidOperationException($"Expected the next frame {nextFrame} of this match.");
        nextFrame++;
        // The timer advances on the tick that decides KO or timeout. Intros and victory poses are excluded.
        if (!decided)
        {
            if (frame.Round.Intro == 0 || frame.Round.Finish != RoundFinish.Pending) activeTicks++;
            decided = frame.Round.Finish != RoundFinish.Pending;
        }
        if (!frame.Round.Over) return;
        if (!decided) throw new InvalidOperationException("Round ended without a decision.");

        int elapsed = definition.Timing.TimeLimit > 0 ? definition.Timing.TimeLimit - frame.Time : activeTicks;
        rounds.Add(new(frame.Round.Number, elapsed, [(int)frame.Player1.Score, (int)frame.Player2.Score],
            [SnapshotSide(frame, frame.Player1), SnapshotSide(frame, frame.Player2)]));
        if (frame.Round.MatchOver) final = frame.Round;
        activeTicks = 0;
        decided = false;
    }

    private FighterResult[] SnapshotSide(CombatFrame frame, FighterFrame leader)
    {
        var snapshots = new List<FighterResult> { Snapshot(leader, frame.Round) };
        if (frame.Partners is { } partners)
            foreach (var partner in partners)
                if ((partner.Slot - leader.Slot) % 2 == 0) snapshots.Add(Snapshot(partner, frame.Round));
        return snapshots.ToArray();
    }

    private FighterResult Snapshot(FighterFrame fighter, RoundFrame round)
    {
        int side = (fighter.Slot - 1) % 2 + 1;
        int index = fighter.Team?.MemberIndex ?? 0;
        var member = definition.GetMember(side, index);
        int selectionSlot = side + index * 2;
        int selectNo = definition.Setup.ModeContext?.QuickSelectNumbers?.GetValueOrDefault(selectionSlot)
            ?? (side == 2 && definition.Setup.Player1 != definition.Setup.Player2 ? 1 : 0);
        int id = fighter.Team?.CharacterId ?? definition.FirstPlayerId + fighter.Slot - 1;
        float ai = fighter.Team.HasValue || fighter.ScriptControlsAi ? fighter.AiLevel : side == 1 ? player1Ai : player2Ai;
        int fallbackPalette = fighter.Team.HasValue && member.Palette is { } selectedPalette
            ? selectedPalette : side == 1 ? palette1 : palette2;
        int palette = fighter.PaletteNumber ?? fallbackPalette;
        bool win = round.Winner == side - 1;
        bool koWin = win && round.Finish == RoundFinish.Knockout;
        bool perfect = win && round.WinQuality == RoundWinQuality.Perfect;
        bool clutch = win && round.WinQuality == RoundWinQuality.Clutch;
        // Tag reorders the reported member number, not the roster slot used for
        // character identity, selection or palette (stats.go: StatsLog.nextRound).
        int memberNo = fighter.Tag?.Order ?? index;
        return new(member.Fighter.Name, id, memberNo, selectNo, ai, palette,
            fighter.Life, fighter.MaximumLife, fighter.VictoryQuoteIndex, win, koWin, win && round.Finish == RoundFinish.Time,
            perfect, clutch, win && round.WinTrigger == RoundWinTrigger.Special,
            win && round.WinTrigger == RoundWinTrigger.Hyper, round.Winner < 0,
            !fighter.Recovery.Alive, fighter.Recovery.OverKo);
    }

    public void Write(string path)
    {
        if (final is null) throw new InvalidOperationException("The quick match has not finished.");
        Write(path, final, unfinishedRoundTime: 0);
    }

    /// <summary>Writes the totals recorded before an explicit pause-menu exit.</summary>
    public void WriteInterrupted(string path, FightingMatch match)
    {
        ArgumentNullException.ThrowIfNull(match);
        var outcome = match.SampleRound();
        int pendingTime = outcome.Number > rounds.Count ? match.RecordedInterruptedRoundTime : 0;
        Write(path, outcome, pendingTime);
    }

    private void Write(string path, RoundFrame outcome, int unfinishedRoundTime)
    {
        var result = JsonSerializer.SerializeToElement(new
        {
            MatchTime = rounds.Sum(r => r.Timer) + unfinishedRoundTime, RoundTime = definition.Timing.TimeLimit,
            WinSide = outcome.Winner, LastRound = rounds.Count == 0 ? 0 : rounds[^1].Index, outcome.Draws,
            Wins = new[] { outcome.FirstWins, outcome.SecondWins },
            TeamModes = new[] { (int)definition.FirstSide.Team.Mode, (int)definition.SecondSide.Team.Mode },
            TotalScore = new[]
            {
                (int)(definition.Setup.ModeContext?.InitialScores.Player1 ?? 0) + rounds.Sum(r => r.Score[0]),
                (int)(definition.Setup.ModeContext?.InitialScores.Player2 ?? 0) + rounds.Sum(r => r.Score[1])
            },
            Rounds = rounds
        });
        // Keep a previous complete result intact if the replacement cannot be fully written.
        if (path.Length == 0) throw new IOException("Unable to write quick match report: the destination is empty.");
        string full = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(full)!, Path.GetRandomFileName());
        try
        {
            WriteAtomic();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new IOException($"Unable to write quick match report to '{full}'.", error);
        }

        void WriteAtomic()
        {
            var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (stream)
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n" })
                {
                    int nextTable = 0;
                    WriteTable(writer, result, "", "", ref nextTable);
                }
                File.Move(temporary, full, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }

    // f_printTable's addresses distinguish tables only within one dump. Use per-dump identities
    // instead of exposing process addresses. Its keys, numeric indexing, values and indentation are preserved.
    private static void WriteTable(TextWriter output, JsonElement table, string indent, string key, ref int nextTable)
    {
        string prefix = key.Length == 0 ? "" : key + " => ";
        output.WriteLine($"{indent}{prefix}table: 0x{++nextTable:x} {{");
        string body = indent + new string(' ', prefix.Length + 2);
        if (table.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in table.EnumerateObject())
                WriteValue(output, property.Value, body, $"[\"{property.Name}\"]", ref nextTable);
        }
        else
        {
            int index = 0;
            foreach (var value in table.EnumerateArray())
                WriteValue(output, value, body, $"[{++index}]", ref nextTable);
        }
        output.WriteLine(indent + new string(' ', prefix.Length) + "}");
    }

    private static void WriteValue(TextWriter output, JsonElement value, string indent, string key, ref int nextTable)
    {
        if (value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
        {
            WriteTable(output, value, indent, key, ref nextTable);
            return;
        }
        string text = value.ValueKind == JsonValueKind.String ? $"\"{value.GetString()}\"" : value.GetRawText();
        output.WriteLine($"{indent}{key} => {text}");
    }
}
