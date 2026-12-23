// Ikemen GO v1.0.0 fightscreen.go: legacy FightFX load in loadFightScreen.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Frozen;
using System.IO;
using System.Linq;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.Combat;

/// <summary>Animation, sprite archive and scale of a FightFX library.</summary>
public sealed record FightEffectVisuals(AirActionTable Actions, IndexedSpriteArchive Sprites, float Scale);

internal sealed record FightEffectPack(FightEffectVisuals? Visuals, SoundBank? Sounds);


/// <summary>The resolved, authored definition shared by startup validation and the match loader.</summary>
internal sealed record FightEffectSource(string Root, string Motif, string Path, string Prefix,
    CharacterSection? Info, CharacterSection? Files)
{
    // Exact triggerMap keys from the fixed Go baseline (81c6da7), checked against the upstream inventory.
    private static readonly FrozenSet<string> triggerPrefixes = """
        abs acos ailevel ailevelf airjumpcount alive alpha analog angle anim animelem animelemno
        animelemtime animelemvar animexist animlength animplayerno animtime asin atan atan2 attack
        attackmul authorname backedge backedgebodydist backedgedist bgmvar botboundbodydist
        botbounddist bottomedge camerapos camerazoom canrecover ceil clamp clsnoverlap clsnvar
        combocount command cond consecutivewins const const1080p const240p const480p const720p cos ctrl
        decisiveround defence defencemul deg displayname dizzy dizzypoints dizzypointsmax drawgame e
        enemy enemynear envshakevar exp explodvar facing fightscreenstate fightscreenvar fighttime
        firstattack float floor frontedge frontedgebodydist frontedgedist fvar gameheight gamemode
        gameoption gametime gamevar gamewidth gethitvar groundangle guardbreak guardcount guardpoints
        guardpointsmax helper helperindex helperindexexist helpername helpervar hitbyattr hitcount
        hitdefattr hitfall hitover hitoverridden hitpausetime hitshakeover hitvel id ifelse
        ikemenversion incustomanim incustomstate index inguarddist inputtime introstate isasserted
        ishelper ishometeam ishost lastplayerid layerno leftedge lerp life lifemax ln localcoord log
        lose loseko losetime map matchno matchover max memberno min motifstate motifvar movecontact
        movecountered moveguarded movehit movehitvar movereversed movetype mugenversion name numenemy
        numexplod numhelper numpartner numplayer numproj numprojid numstagebg numtarget numtext offset
        outrostate p1name p2 p2bodydist p2dist p2life p2movetype p2name p2stateno p2statetype p3name
        p4name p5name p6name p7name p8name palfxvar palno parent parentdist parentexist partner
        pausetime physics pi player playerid playeridexist playerindex playerindexexist playerno
        playernoexist pos power powermax prevanim prevmovetype prevstateno prevstatetype projcanceltime
        projclsnoverlap projcontact projcontacttime projguarded projguardedtime projhit projhittime
        projvar rad random randomrange receiveddamage receivedhits redlife reversaldefattr rightedge
        root rootdist round roundno roundsexisted roundstate roundswon roundtime runorder scale score
        scoretotal screenheight screenpos screenwidth selfanimexist selfcommand selfstatenoexist shader
        sign sin soundvar spriteplayerno spritevar sprpriority stagebackedgedist stagebgvar stageconst
        stagefrontedgedist stagetime stagevar standby stateno stateowner statetype sysfvar sysvar tan
        target teamleader teammode teamside teamsize tickspersecond time timeelapsed timemod
        timeremaining timetotal topboundbodydist topbounddist topedge uniqhitcount var vel win
        winclutch winhyper winko winperfect winspecial wintime xangle xshear yangle zoomvar
        """.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToFrozenSet(StringComparer.Ordinal);

    internal static FightEffectSource? Read(string root, string fight, string motif, IniValue setting,
        Func<string, byte[]> read, Func<string, string> displayPath, string? character = null)
    {
        string reference = Reference(setting);
        if (reference.Length == 0) return null;
        // Character FX definitions do not search by the motif. Their own
        // SFF/AIR/SND entries still use the normal FightFX media search.
        string? path = character is null
            ? ScreenpackAssets.Search(root, reference, "", fight, motif, "", "data/")
            : ScreenpackAssets.Search(root, reference, "", character, "", "data/");
        if (path is null)
        {
            // Preserve the optional embedded engine default for standalone M.U.G.E.N games.
            if (setting.Source.StartsWith("upstream:", StringComparison.Ordinal)) return null;
            throw new FileNotFoundException($"FightFX definition '{reference}' was not found.", reference);
        }
        var sections = CharacterIni.Read(path, read(path));
        var info = sections.FirstOrDefault(section => section.Name == "info");
        string? prefix = info?.Get("prefix") is { } value
            ? CharacterIni.Unquote(value.Text, files: false).ToLowerInvariant() : null;
        if (string.IsNullOrEmpty(prefix) || prefix is "f" or "s")
            throw new InvalidDataException($"Invalid FightFX prefix in '{displayPath(path)}'.");
        if (triggerPrefixes.Contains(prefix))
            throw new InvalidDataException($"FightFX prefix '{prefix}' conflicts with an existing trigger in '{displayPath(path)}'.");
        return new(root, motif, path, prefix, info, sections.FirstOrDefault(section => section.Name == "files"));
    }

    internal T? ReadOptionalArt<T>(string kind, Func<string, T> load) where T : class =>
        OptionalFightAsset.Read(Resolve(kind, required: false), load);

    internal string? Resolve(string kind, bool required = true)
    {
        if (Files?.Get(kind) is not { } resource) return null;
        string reference = Reference(resource);
        if (reference.Length == 0) return null;
        string? selected = ScreenpackAssets.Search(Root, reference, "", Path, Motif, "", "data/");
        if (selected is null && required)
            throw new FileNotFoundException($"{Path}:{resource.Line}: FightFX {kind} '{reference}' was not found.", reference);
        return selected;
    }

    private static string Reference(IniValue value) => CharacterIni.Unquote(value.Text, files: true).Replace('\\', '/');
}


// Fixed Go's legacy fight and named art callbacks can fail without aborting the fight screen.
internal static class OptionalFightAsset
{
    internal static T? Read<T>(string? path, Func<string, T> load) where T : class
    {
        if (path is null) return null;
        try { return load(path); }
        catch (Exception error) when (error is IOException or InvalidDataException or FormatException
            or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
