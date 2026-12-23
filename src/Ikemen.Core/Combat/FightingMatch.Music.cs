// Ikemen GO v1.0.0 music.go Music.act, Music.tryPlay and Music.matchSelection.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    private enum StageMusicPhase { Idle, Round, LowLife, Victory }

    private HashSet<BackgroundMusicTrack> musicSelections = new(ReferenceEqualityComparer.Instance);
    private StageMusicPhase stageMusicPhase;
    private BackgroundMusicTrack? victoryStageMusic;
    private List<CombatMusicCommand> musicCommands = new();
    private readonly Func<BackgroundMusicTrack, bool>? canOpenMusicTrack;
    private bool musicControllerExists;
    private CombatMusicScriptState musicScriptState;
    private int maximumMusicScriptVolume;
    private bool hasMusicScriptObservation, pendingUnobservedMusicTrack;
    private BackgroundMusicTrack? pendingScriptTrack;
    private readonly Func<BackgroundMusicTrack, CombatMusicScriptState, CombatMusicScriptState>? probeMusicTrack;

    /// <summary>Supplies an immutable observation before a local simulation step.</summary>
    /// <remarks>Synchronized matches must not branch on a device-local mixer position.</remarks>
    public void ObserveMusicScriptState(CombatMusicScriptState observation, int maximumVolume = 100)
    {
        if (externalInput || rollbackInput) return;
        musicScriptState = observation;
        maximumMusicScriptVolume = maximumVolume;
        hasMusicScriptObservation = true;
        pendingUnobservedMusicTrack = false;
        pendingScriptTrack = null;
    }

    private CombatMusicScriptState ReadMusicScriptState()
    {
        if (externalInput || rollbackInput) return default;
        ResolvePendingMusic();
        return pendingUnobservedMusicTrack ? musicScriptState with { Transport = null } : musicScriptState;
    }

    private void ResolvePendingMusic()
    {
        if (pendingScriptTrack is not { } track || probeMusicTrack is null) return;
        pendingScriptTrack = null;
        musicScriptState = probeMusicTrack(track, musicScriptState);
        pendingUnobservedMusicTrack = false;
    }

    private void QueueMusicObservation(BackgroundMusicTrack track)
    {
        if (!hasMusicScriptObservation || externalInput || rollbackInput) return;
        ResolvePendingMusic();
        pendingUnobservedMusicTrack = true;
        pendingScriptTrack = track;
    }

    internal bool CanContinueRoundMusic => stageMusicPhase == StageMusicPhase.Round;

    /// <summary>Records a controller the host opened outside character and stage scripts.</summary>
    public void ObserveMusicControllerOpened() => musicControllerExists = true;

    private void RequestMusic(CombatMusicCommand command)
    {
        if (command is CombatMusicCommand.Play play) ObserveMusicOpen(play.Track);
        UpdateObservedMusic(command);
        musicCommands.Add(command);
    }

    private void UpdateObservedMusic(CombatMusicCommand command)
    {
        if (!hasMusicScriptObservation || externalInput || rollbackInput) return;
        switch (command)
        {
            case CombatMusicCommand.Play play:
                QueueMusicObservation(play.Track);
                break;
            case CombatMusicCommand.Stop:
                ResolvePendingMusic();
                // Go clears the filename but retains its last decoder and enclosing looper.
                musicScriptState = musicScriptState with { FileName = null };
                break;
            case CombatMusicCommand.SetVolume volume:
                ResolvePendingMusic();
                musicScriptState = musicScriptState with { Volume = Math.Min(volume.Percent, maximumMusicScriptVolume) };
                break;
            case CombatMusicCommand.Modify modify:
                ResolvePendingMusic();
                if (modify.Volume is { } percent)
                    musicScriptState = musicScriptState with
                    {
                        Volume = (int)Math.Clamp(percent / 100d * maximumMusicScriptVolume,
                            int.MinValue, maximumMusicScriptVolume)
                    };
                if (pendingUnobservedMusicTrack || musicScriptState.Transport is not { } source) break;
                musicScriptState = musicScriptState with { Transport = source.ApplyScriptEdit(modify) };
                break;
        }
    }

    private void ObserveMusicOpen(BackgroundMusicTrack track)
    {
        if (musicControllerExists || track.Path is null) return;
        // Headless matches resolve authored files. Hosts can also check decoding and launch-time audio flags.
        musicControllerExists = canOpenMusicTrack?.Invoke(track) ?? true;
    }

    private void AdvanceStageMusic()
    {
        if (!definition.AllowsAutomaticStageMusic) return;
        var previous = StageMusic;
        if (tick == 0 && roundNumber == 1 && ModeContext is { KeepsRoundMusicAtStart: true })
            stageMusicPhase = StageMusicPhase.Round;
        int home = definition.Setup.ModeContext?.HomeTeam ?? MatchModeContext.Standalone.HomeTeam;
        // The stage observes the previous character update and gives P2 the first attempt.
        for (int side = 2; side >= 1; side--)
        {
            int leaderSlot = roster.Team(side).Leader;
            foreach (var actor in roots)
            {
                if (actor.State.TeamSide != side || MusicFor(actor) is not { } music) continue;
                bool leadsTeam = actor.Slot == leaderSlot;
                if (leadsTeam && tick == 0 && side == home)
                {
                    ChooseRoundMusic(music);
                    stageMusicPhase = StageMusicPhase.Round;
                }
                else if (leadsTeam && stageMusicPhase == StageMusicPhase.Round && TryChooseLowLifeMusic(side, music))
                    stageMusicPhase = StageMusicPhase.LowLife;
                else if (stageMusicPhase != StageMusicPhase.Victory && TryChooseVictoryMusic(actor, music))
                    stageMusicPhase = StageMusicPhase.Victory;
            }
        }
        if (StageMusic is { } track && !ReferenceEquals(track, previous))
        {
            ObserveMusicOpen(track);
            if (!string.Equals(track.Path, previous?.Path, StringComparison.Ordinal) &&
                !string.Equals(track.Path, musicScriptState.FileName, StringComparison.Ordinal))
                QueueMusicObservation(track);
        }
    }

    private BackgroundMusicTrack ReadScriptMusic(FighterStateMachine fighter, BackgroundMusicLookup? lookup, string? file)
    {
        var member = ContentMember(fighter);
        var track = BackgroundMusic.EmptyTrack;
        if (lookup is { } source)
        {
            var music = source.Source switch
            {
                BackgroundMusicSource.Match => member.Music,
                BackgroundMusicSource.StageDef => definition.StageDefinitionMusic,
                BackgroundMusicSource.CharParams => member.MusicParameters,
                BackgroundMusicSource.StageParams => definition.StageParameterMusic,
                BackgroundMusicSource.LaunchParams => definition.LaunchParameterMusic,
                BackgroundMusicSource.Motif => definition.MotifMusic,
                _ => null,
            };
            if (music is not null) track = music.ReadScriptTrack(source.Key, random);
        }
        return file is null ? track : BackgroundMusic.ReadScriptFile(definition.ContentRoot,
            member.Source.DefinitionPath, definition.Setup.Stage, file, track);
    }

    private MatchDefinition.Member ContentMember(FighterStateMachine fighter) =>
        fighter.PlayerNumber >= 9 ? definition.GetActiveMember(fighter.PlayerNumber) :
            definition.GetMember(fighter.SlotTeamSide, fighter.MemberIndex);

    private BackgroundMusic? MusicFor(Actor actor) => ContentMember(actor.State).Music;

    private void ChooseRoundMusic(BackgroundMusic music)
    {
        bool final = ModeContext?.PersistRounds != true && roundNumber > 1 && firstWins == firstWinsRequired - 1 &&
            secondWins == secondWinsRequired - 1 && AwardDraw;
        // In persistent modes roundN first refers to the encounter index, then the local round.
        StageMusic = (final ? music.SelectForMatch("final", random, musicSelections) : null) ??
            (ModeContext is { PersistMusic: true } mode
                ? music.SelectForMatch($"round{mode.MatchNumber}", random, musicSelections) : null) ??
            music.SelectForMatch($"round{roundNumber}", random, musicSelections) ??
            music.SelectForMatch("", random, musicSelections) ?? StageMusic;
    }

    private bool TryChooseLowLifeMusic(int side, BackgroundMusic music)
    {
        // With the default trigger, the low-life team's opponent must be at match point.
        if (RoundState != 2 || !music.HasCandidates("life") ||
            !(definition.LowLifeMusicAnyRound || IsDecisiveRound(3 - side))) return false;
        foreach (var actor in roots)
            if (actor.State.TeamSide == side && actor.LifeFraction > definition.LowLifeMusicRatio)
                return false;
        if (music.SelectForMatch("life", random, musicSelections) is not { } track) return false;
        StageMusic = track;
        return true;
    }

    private bool TryChooseVictoryMusic(Actor actor, BackgroundMusic music)
    {
        int side = actor.State.TeamSide;
        if (winner != side - 1 || !actor.State.Alive || !IsDecisiveRound(side)) return false;
        // SearchFile returns the authored path on a miss. The attempt still completes the transition.
        if (music.SelectForMatch("victory", random, musicSelections) is not { } track) return false;
        victoryStageMusic = track;
        StageMusic = track;
        return true;
    }

}
