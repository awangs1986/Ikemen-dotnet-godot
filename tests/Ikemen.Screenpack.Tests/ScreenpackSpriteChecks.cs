using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using Ikemen.Core;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;

internal static class ScreenpackSpriteChecks
{
    private const string Motif = """
        [Files]
        spr = absent.sff
        [fr.Files]
        spr = ../Pixels/Select.sff
        [VS Screen]
        p1.pos = 10, 20
        p1.offset = 100, 30
        p1.num = 4
        p1.spacing = -20, 70
        p1.padding = 1
        p1.face2.spr = 9000, 0
        p1.face2.pos = 83, 71
        p1.face2.localcoord = 640, 480
        p1.face2.window = 200, 100, 10, 20
        p2.face2.anim = 712
        p2.face2.pos = 221, 47
        p2.face2.offset = -5, 2
        p2.face2.num = 3
        p2.face2.spacing = -20, 6
        p2.face2.padding = 1
        p2.face2.scale = 0.5, 1.5
        p2.face2.angle = 23
        p2.face2.layerno = 1
        p2.face2.applypal = 1
        p2.pos = 200, 10
        p2.offset = -10, 40
        p2.num = 3
        p2.spacing = 14, 70
        p2.padding = 1
        p2.loading.anim = 161
        p2.loading.offset = 4, 8
        p2.loading.layerno = 2
        match.text = Visit %i
        match.offset = 174, 22
        orderselect.enabled = 1
        p1.icon.spr = 10, 20
        p1.value.icon.spacing = -15, 1
        p1.value.empty.icon.spr = 10, 21
        p3.icon.spr = 10, 21
        timer.count = 2
        timer.framespercount = 6
        timer.displaytime = 3
        timer.text = Order %i
        [Continue Screen]
        legacymode.enabled = 0
        gameover.enabled = 0
        counter.end.skiptime = 24
        counter.endtime = 32
        fadein.time = 0
        fadein.anim = 9491
        fadein.localcoord = 640,480
        fadeout.time = 19
        fadeout.anim = 9491
        [Begin Action 9491]
        10,20,0,0,2
        10,21,0,0,3
        [Begin Action 160]
        10,20,3,-2,2,H
        LoopStart
        10,21,-4,1,3,V
        -1,0,0,0,1
        [Begin Action 161]
        10,20,0,0,2
        10,21,0,0,-1
        """;

    internal static void Run()
    {
        byte[] bytes = Archive();
        var archive = IndexedSpriteArchive.Decode(bytes, "controlled.sff");
        var authored = archive.Find(10, 20) ?? throw new Exception("No controlled sprite.");
        if (!archive.Rgba(authored, 0).AsSpan().SequenceEqual(new byte[] { 255, 0, 0, 255 }))
            throw new Exception("A palette named 1,0 must not replace the stage's authored palette.");
        var actions = AirActionTable.Read("controlled.def", Encoding.UTF8.GetPreamble()
            .Concat(Encoding.UTF8.GetBytes(Motif)).ToArray());
        var art = new ScreenpackSprites(archive, actions);
        var style = new ScreenpackSpriteStyle(160, 10, 20, new(7, 11), new(2, 3), Facing: -1);
        Frame(art, style, 0, 20, new(-3, 14), new(2, 3));
        Frame(art, style, 1, 20, new(-3, 14), new(2, 3));
        Frame(art, style, 2, 21, new(13, 26), new(-2, -3));
        Frame(art, style, 4, 21, new(13, 26), new(-2, -3));
        Frame(art, style, 5, null, default, default);
        Frame(art, style, 6, 21, new(13, 26), new(-2, -3));
        Frame(art, style, int.MaxValue, 21, new(13, 26), new(-2, -3));
        Frame(art, style, 0, 20, new(-3, 14), new(2, 3));
        Frame(art, style with { Animation = 161 }, int.MaxValue, 21, new(5, -1), new(-2, 3));
        Frame(art, style with { Animation = 999 }, 0, 20, new(11, 20), new(-2, 3));
        if (art.Sample(style with { Animation = -1, Group = 77 }, 0) is not null)
            throw new Exception("Missing still artwork must be distinguishable from blank AIR frames.");

        using var project = new FixtureDirectory();
        File.WriteAllText(Path.Combine(project.Path, "boot.ini"), "[Config]\nSystem = native-preview\nLanguage = fr-CA");
        Directory.CreateDirectory(Path.Combine(project.Path, "data"));
        using (var zip = ZipFile.Open(Path.Combine(project.Path, "data/theme.zip"), ZipArchiveMode.Create))
        {
            Put(zip, "Grid/Motif.def", Encoding.UTF8.GetBytes(Motif));
            Put(zip, "pixels/select.sff", bytes);
            Put(zip, "Grid/story.def", Encoding.UTF8.GetBytes("[SceneDef]\nspr = ../Pixels/Select.sff\n[Scene 0]\nend.time = 5"));
        }
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("native-preview", startup => startup);
        var plan = modes.Open(project.Path, ["-config", "boot.ini", "-r", "data/theme.zip/grid/motif.def"], persist: false);
        var assets = new ScreenpackAssets(plan);
        var backdropArchive = assets.ReadSpriteArchive("../Pixels/Select.sff");
        var mounted = ScreenpackSprites.Load(assets) ?? throw new Exception("Missing motif-relative ZIP sprite bank.");
        if (!ReferenceEquals(backdropArchive, mounted.Archive))
            throw new Exception("The backdrop and roster must share the decoded Screenpack bank.");
        Frame(mounted, style, 2, 21, new(13, 26), new(-2, -3));
        var zipped = ScreenpackStoryboard.Load(plan, "data/theme.zip/Grid/story.def");
        if (!ReferenceEquals(zipped?.Sprites, mounted.Archive))
            throw new Exception("The same theme's storyboard should not decode the live screenpack bank again.");
        CheckStoryBank(project.Path, plan, bytes);
        CheckStages(project.Path, plan);
        CheckStoryboard(project.Path, plan);
        CheckContinue(plan);
        CheckContinueFades(plan, mounted);
        CheckOnlineSurvivalResults(project.Path, modes);
        CheckSelectionPreload(project.Path, modes);
        var versus = ScreenpackVersusLayout.Load(plan);
        if (versus.Player1.Portrait.Sprite.Offset != new Vector2(70, 50) ||
            versus.Player2.Portrait.Sprite.Offset != new Vector2(211, 50))
            throw new Exception("One fighter on each side must honor the authored VS position and portrait padding.");
        if (versus.Player1.MemberLoadingPortrait(0, 1) is not null ||
            versus.Player2.MemberLoadingPortrait(1, 2) is not { Layer: 2, Sprite: { Animation: 161 } } waiting ||
            waiting.Sprite.Offset != new Vector2(235.5f, 88))
            throw new Exception("The VS loading artwork must use its own offset and the side's team padding.");
        if (versus.Player1.SecondaryPortrait is not { Capacity: 1, ApplyPalette: false } left ||
            left.MemberPortrait(0, 2).Sprite is not { Animation: -1, Group: 9000, Number: 0, Facing: 1 } mark ||
            mark.Offset != new Vector2(83, 71) || left.Art.LocalSize != new Vector2(320, 240) ||
            left.Art.Window != new ScreenpackMenuWindow(10, 20, 200, 100))
            throw new Exception("The VS secondary mark must use its own anchor, global coordinates and normalized clip.");
        if (versus.Player2.SecondaryPortrait is not { Capacity: 3, ApplyPalette: true } right ||
            right.Art is not { Layer: 1, Sprite: { Animation: 712, Facing: -1 } } ||
            right.Art.Sprite.Scale != new Vector2(.5f, 1.5f) || right.Art.Sprite.Rotation.Angle != 23 ||
            right.MemberPortrait(0, 2).Sprite.Offset != new Vector2(201, 49) ||
            right.MemberPortrait(1, 2).Sprite.Offset != new Vector2(171, 55))
            throw new Exception("The second VS layer must own its AIR, side, two-axis spacing and padding.");
        CheckUndecodedPalettes(project.Path, plan);
        if (versus.Match?.Offset != new Vector2(174, 22) || versus.MatchCaption(3) != "Visit 3")
            throw new Exception("Arcade VS must honor the authored match caption and position.");
        var orderArt = versus.Player1.OrderArtwork;
        if (!versus.OrderSelection || orderArt.Count != 4 || orderArt[0].Button.Number != 20 ||
            orderArt[1].Button.Number != 21 || orderArt[1].Empty.Number != 21 ||
            versus.Player1.OrderValueSpacing != new Vector2(-15, 1))
            throw new Exception("VS team order must honor member artwork overrides and side defaults.");
        if (versus.OrderTimer is not { TimeoutFrame: 19 } timer || timer.Caption(1) is not null ||
            timer.Caption(2) != "Order 2" || timer.Caption(9) != "Order 1" || timer.Caption(19) != "Order 0")
            throw new Exception("VS team order timer must honor its authored delay, rounding and final zero frame.");
        Console.WriteLine("PASS Screenpack sprite bank, AIR boundaries and loop, signed axes, offsets, flips, localized ZIP lookup and stage and VS layouts");
    }

    private static void CheckSelectionPreload(string root, DesktopGameModes<DesktopStartupPlan> modes)
    {
        const string definition = "chars/preview/preview.def";
        const string stage = "stages/preview.def";
        string fighter = Directory.CreateDirectory(Path.Combine(root, "chars", "preview")).FullName;
        string stages = Directory.CreateDirectory(Path.Combine(root, "stages")).FullName;
        File.WriteAllText(Path.Combine(root, "data/preview-motif.def"), """
            [Files]
            select = preview-roster.def
            [Select Info]
            p1.face.anim = 710
            [VS Screen]
            stage.portrait.anim = 720
            """);
        File.WriteAllText(Path.Combine(root, "data/preview-roster.def"),
            $"[Characters]\npreview, {stage}\nrandomselect\nmissing-preview\npreview\n");
        File.WriteAllText(Path.Combine(root, definition), "[Info]\nname = Preview\n[Files]\nsprite = preview.sff\nanim = preview.air\n");
        File.WriteAllText(Path.Combine(fighter, "preview.air"), "[Begin Action 710]\n10,21,0,0,1\n");
        File.WriteAllText(Path.Combine(root, stage), "[Info]\nname = Preview\n[BGdef]\nspr = preview.sff\n[Begin Action 720]\n10,21,0,0,1\n");
        var plan = modes.Open(root, ["-config", "boot.ini", "-r", "data/preview-motif.def"], persist: false);
        if (ScreenpackVersusLayout.Load(plan).Player1.SecondaryPortrait is not null)
            throw new Exception("Omitting face2 must not duplicate the primary portrait.");
        File.WriteAllText(Path.Combine(root, "data/secondary-preview.def"),
            File.ReadAllText(Path.Combine(root, "data/preview-motif.def")) +
            "\np1.face2.spr = 10,20\np2.face2.spr = 10,20\np2.face2.num = 0\n");
        var secondary = modes.Open(root, ["-config", "boot.ini", "-r", "data/secondary-preview.def"], persist: false);
        if (ScreenpackVersusLayout.Load(secondary).Player2.SecondaryPortrait is not null)
            throw new Exception("A zero capacity hides even a declared secondary sprite.");
        byte[] v2 = Archive();
        BinaryPrimitives.WriteInt32LittleEndian(v2.AsSpan(512 + 28 + 20), 0);
        foreach (byte[] data in new[] { LinkedV1(), v2 })
        {
            File.WriteAllBytes(Path.Combine(fighter, "preview.sff"), data);
            File.WriteAllBytes(Path.Combine(stages, "preview.sff"), data);
            var preloader = new ScreenpackSelectionAssets(plan, SelectRoster.Load(plan), CancellationToken.None);
            preloader.Completion.GetAwaiter().GetResult();
            CheckArchive(preloader.Character(definition)?.GetPreviewArchive(applyPalette: true));
            CheckArchive(preloader.Stage(stage)?.Sprites);
            var registered = new ScreenpackSelectionAssets(plan);
            int checkpoints = 0;
            SelectPortraits? first = null;
            SelectRoster.LoadAtStartup(plan, () =>
            {
                var current = registered.Character(definition);
                if (checkpoints++ == 0)
                {
                    first = current;
                    CheckArchive(first?.Sprites);
                }
                else if (!ReferenceEquals(first, current))
                    throw new Exception("Repeated roster entries must reuse their registered portrait.");
                return System.Threading.Tasks.ValueTask.CompletedTask;
            }, registered).GetAwaiter().GetResult();
            if (checkpoints != 4 || registered.CharacterPending(definition))
                throw new Exception("Playable, random and missing roster entries must keep their registration checkpoints.");
            var extra = new ScreenpackSelectionAssets(secondary, SelectRoster.Load(secondary), CancellationToken.None);
            extra.Completion.GetAwaiter().GetResult();
            if (extra.Character(definition)?.Sprites?.Find(10, 20) is null ||
                extra.Character(definition)?.Sprites?.Find(10, 21) is null)
                throw new Exception("Enable the character sprite used only by VS face2 alongside the linked Select art.");
            if (SelectPortraits.Load(plan, definition).Sprites?.Find(10, 20) is null)
                throw new Exception("Full archive callers must still see the linked pixel source.");
        }
        Console.WriteLine("PASS selection preloads follow authored AIR, preserve V1 and V2 linked pixels, and exclude unused art");

        static void CheckArchive(IndexedSpriteArchive? archive)
        {
            if (archive?.Find(10, 21) is not { Width: 1, Height: 1 } linked ||
                !archive.Rgba(linked, 0).AsSpan().SequenceEqual(new byte[] { 255, 0, 0, 255 }))
                throw new Exception("The preview archive must publish its linked sprite with the original pixels and palette.");
            if (archive.Find(10, 20) is not null)
                throw new Exception("The linked source must stay private to the preview archive's decoding step.");
        }

        static byte[] LinkedV1()
        {
            const int first = 512, pixels = first + 32 + 128, second = pixels + 2 + 768;
            byte[] data = new byte[second + 32];
            "ElecbyteSpr\0"u8.CopyTo(data);
            data[15] = 1;
            WriteInt(20, 2);
            WriteInt(24, first);
            WriteInt(first, second);
            WriteInt(first + 4, second - first - 32);
            WriteShort(first + 12, 10);
            WriteShort(first + 14, 20);
            data[first + 32 + 2] = 1;
            data[first + 32 + 3] = 8;
            WriteShort(first + 32 + 66, 1);
            data[pixels] = 1;
            data[pixels + 1] = 12; // Regular stage PCX needs the palette marker.
            data[pixels + 2 + 3] = 255;
            WriteShort(second + 12, 10);
            WriteShort(second + 14, 21);
            return data;

            void WriteInt(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), value);
            void WriteShort(int offset, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), value);
        }
    }

    private static void CheckUndecodedPalettes(string root, DesktopStartupPlan plan)
    {
        File.WriteAllText(Path.Combine(root, "pending.def"), """
            [Info]
            pal.defaults = 1,3
            [Files]
            sprite = pending.sff
            pal1 = first.act
            pal3 = third.act
            """);
        File.WriteAllBytes(Path.Combine(root, "pending.sff"), [1, 2, 3]);
        var metadata = SelectPortraits.LoadDeclaredPalettes(plan, "pending.def");
        if (metadata.Sprites is not null || metadata.Actions is not null ||
            !metadata.AvailablePalettes.SequenceEqual([1, 3]))
            throw new Exception("Pending AI palette choice must read the declared slots without decoding the SFF.");
        Console.WriteLine("PASS pending AI palettes are available before the character sprite archive is decoded");
    }

    private static void CheckContinueFades(DesktopStartupPlan plan, ScreenpackSprites art)
    {
        var layout = ScreenpackContinue.Load(plan);
        if (layout.Fades.Enter.AnimationLocalSize != new Vector2(640, 480) ||
            layout.Fades.Leave.AnimationLocalSize != new Vector2(320, 240) ||
            layout.Fades.Leave.Animation != 9491 || art.AnimationLength(9491) != 5)
            throw new Exception("Continue fades resolve motif AIR and the two independent coordinate systems.");

        CheckTail(layout, 38, animated: true);
        CheckTail(WithAction(9492), 52, animated: false);
        CheckTail(WithAction(-1), 52, animated: false);

        var skip = new ContinuePlayback(layout with { Markers = [new(7, new(-1, 0))] }, 1, art.AnimationLength);
        if (skip.FadeAnimationTick != 0 || skip.Advance(ContinueInput.Skip, 0) ||
            skip.CounterTick != 8 || skip.FadeAnimationTick != 1 || skip.FadeAlpha != 0)
            throw new Exception("Counter jumps must not seek the incoming AIR or enable a color pass.");

        var yes = new ContinuePlayback(layout with { Legacy = true }, 1, art.AnimationLength);
        if (!yes.Advance(ContinueInput.Done, 0) || yes.Accepted != true || yes.Credits != 0)
            throw new Exception("A legacy continue still consumes one credit.");
        for (int i = 0; i < 2; i++)
            if (yes.Advance(ContinueInput.Done, 2) || yes.FadeStyle != layout.Fades.Enter)
                throw new Exception("The done pose must finish before the outgoing fade starts.");
        if (yes.Advance(ContinueInput.None, 0) || yes.FadeStyle != layout.Fades.Leave ||
            yes.FadeAnimationTick != 0 || yes.Credits != 0)
            throw new Exception("The outgoing action restarts at zero, independent of the incoming timeline.");

        ScreenpackContinue WithAction(int number) => layout with
        {
            Fades = layout.Fades with { Leave = layout.Fades.Leave with { Animation = number } },
        };

        void CheckTail(ScreenpackContinue source, int steps, bool animated)
        {
            var playback = new ContinuePlayback(source, 1, art.AnimationLength);
            for (int tick = 0; tick < steps; tick++)
            {
                if (playback.Advance(ContinueInput.None, 99) != (tick == 24) ||
                    playback.EndMusic != (tick == 24) || playback.Credits != 1 ||
                    playback.Complete != (tick == steps - 1))
                    throw new Exception($"Integrated Continue selection or completion changed at {tick}.");
                if (tick < 32 || playback.Complete) continue;
                if (playback.FadeStyle != source.Fades.Leave || playback.FadeAnimationTick !=
                    (animated ? (int?)(tick - 32) : null) || playback.FadeAlpha !=
                    (animated ? 0 : 255 * (tick - 32) / 19))
                    throw new Exception($"Continue AIR vs color mismatch at {tick}.");
                if (playback.FadeAnimationTick is { } frame &&
                    art.Sample(new(playback.FadeStyle.Animation, -1, -1, Vector2.Zero, Vector2.One),
                        frame, airTransform: true)?.Sprite?.Number != (tick < 34 ? 20 : 21))
                    throw new Exception("The outgoing action must show its actual two sprites for two and three samples.");
            }
            if (playback.Accepted != false || playback.FadeAnimationTick is not null)
                throw new Exception("The expired tail must leave neither a decision nor a draw pending.");
        }
    }

    private static void CheckContinue(DesktopStartupPlan plan)
    {
        var layout = ScreenpackContinue.Load(plan);
        var legacy = new ContinuePlayback(layout with { Legacy = true }, 0);
        if (legacy.Advance(ContinueInput.Done, 0) || legacy.Accepted is not null)
            throw new Exception("A player without credits cannot accept a legacy continue.");
        if (legacy.Advance(ContinueInput.Move | ContinueInput.Done, 0) || legacy.YesSelected || legacy.Accepted is not null)
            throw new Exception("Moving to No takes precedence over confirmation on the same legacy tick.");
        if (!legacy.Advance(ContinueInput.Skip, 0) || legacy.Accepted != false)
            throw new Exception("The legacy action command confirms the selected No.");

        var extended = layout with
        {
            Legacy = false, SeparateGameOver = false, CounterStart = 0, SkipStart = 4,
            Markers = [new(6, new(900, 9)), new(10, new(900, 8))], EndMarker = new(13, new(900, 10)),
            CounterEnd = 17, Fades = layout.Fades with { Leave = layout.Fades.Leave with { Time = 2 } },
        };
        var timer = new ContinuePlayback(extended, 1);
        timer.Advance(ContinueInput.Skip, 0);
        if (timer.CounterTick != 1 || timer.ShowCredits)
            throw new Exception("The initial skip gate must neither jump nor show credits.");
        while (timer.CounterTick < 4) timer.Advance(ContinueInput.None, 0);
        if (timer.Advance(ContinueInput.Skip, 0) || timer.CounterTick != 7 || timer.Cue != new ScreenpackSoundCue(900, 9))
            throw new Exception("The action command jumps to and emits the next authored marker.");
        if (!timer.Advance(ContinueInput.Done, 0) || timer.Credits != 0 || timer.ShowCounter)
            throw new Exception("Start accepts, consumes one credit and hides the counter.");

        var exhausted = new ContinuePlayback(extended, 0);
        while (exhausted.CounterTick < 13) exhausted.Advance(ContinueInput.Done, 0);
        if (!exhausted.Advance(ContinueInput.Done, 0) || exhausted.Accepted != false ||
            !exhausted.EndMusic || !exhausted.ShowCounter || exhausted.Cue != new ScreenpackSoundCue(900, 10))
            throw new Exception("Exhaustion reaches the authored end marker and integrated counter tail.");
        for (int tick = 14; tick <= 19; tick++) exhausted.Advance(ContinueInput.None, 0);
        if (!exhausted.Complete || exhausted.CounterTick != 19) throw new Exception("The end tail is followed by the authored outgoing fade.");
    }

    private static void CheckOnlineSurvivalResults(string root, DesktopGameModes<DesktopStartupPlan> modes)
    {
        File.WriteAllText(Path.Combine(root, "online-results.def"), """
            [Win Screen]
            results.netplaysurvivalcoop = Survival Results Screen
            [Survival Results Screen]
            enabled = 1
            roundstowin = 2
            winstext.text = Survival: %i won, %i lost
            p1.state = 175
            p1.win.state = 180
            p3.win.state = 181
            p5.win.state =
            """);
        var plan = modes.Open(root, ["-config", "boot.ini", "-r", "online-results.def", "-stats", "online-stats.json"],
            persist: false);
        var run = new CampaignRunStatistics(plan, "netplaysurvivalcoop", defaultRanking: "win");
        run.RecordMatch(1, 240, 0, 900);
        run.RecordMatch(2, 180, 1, 900);
        var result = ScreenpackMatchResults.LoadOnlineSurvival(plan, run, matchNumber: 2, lost: true, out bool cleared);
        if (!cleared || result is not { Background: "Survivalresultsbg", Caption.Text: "Survival: 1 won, 1 lost",
                Player1States: [180], FirstPartnerStates: [[181], [], [180]] })
            throw new Exception("The ranked result must apply authored, disabled and inherited partner states in order.");
        var beforeThreshold = ScreenpackMatchResults.LoadOnlineSurvival(plan, run, matchNumber: 1, lost: true, out bool clearedEarly);
        if (clearedEarly || beforeThreshold is not { Player1States: [175], FirstPartnerStates: [[175], [175], [175]] })
            throw new Exception("The ordinary result must inherit the ordinary leader state for each partner.");
        var placement = run.Finish(cleared, ["chars/leader/leader.def", "chars/partner/partner.def"], TeamMode.Simul, 5);
        if (placement.Ranking is not [{ Win: 1, Lose: 1, Time: 7, Consecutive: 0 }])
            throw new Exception("Online Survival ranking must use both encounters and the confirmed outcomes.");
        Console.WriteLine("PASS online Survival applies the authored clear threshold and ranks the completed campaign");
    }

    private static void CheckStoryBank(string root, DesktopStartupPlan plan, byte[] bytes)
    {
        const string key = "bank/control.sff";
        string path = Path.Combine(root, key);
        Directory.CreateDirectory(Path.Combine(root, "bank"));
        File.WriteAllText(Path.Combine(root, "bank/story.def"), "[SceneDef]\nspr = control.sff\n[Scene 0]\nend.time = 5");
        File.WriteAllBytes(path, bytes);
        var assets = new ScreenpackAssets(plan);
        var title = assets.ReadResolvedSpriteArchive(key);
        ScreenpackStoryboard Read(DesktopStartupPlan owner) => ScreenpackStoryboard.Load(owner, "bank/story.def")!;
        if (!ReferenceEquals(Read(plan).Sprites, title) || ReferenceEquals(Read(plan with { }).Sprites, title))
            throw new Exception("Reusing the title sprites must be limited to that startup instance.");
        var alternate = (byte[])bytes.Clone();
        alternate[^2] = 0;
        File.WriteAllBytes(path, alternate);
        var changed = Read(plan).Sprites!;
        if (ReferenceEquals(changed, title) || changed.Find(10, 20)!.Indices.Span[0] != 0 ||
            title.Find(10, 20)!.Indices.Span[0] != 1)
            throw new Exception("Changing the same path must re-decode without touching the live title's pixels.");
        File.WriteAllBytes(path, [0]);
        if (Read(plan) is not { Sprites: null, SpriteWarning: not null })
            throw new Exception("A replaced invalid SFF still has to diagnose that file.");
        File.Delete(path);
        if (Read(plan) is not { Sprites: null, SpriteWarning: not null })
            throw new Exception("A deleted SFF must not be replaced by a cached archive.");
        GC.KeepAlive(assets);
    }

    private static void CheckStoryboard(string root, DesktopStartupPlan plan)
    {
        File.WriteAllText(Path.Combine(root, "opening.def"), """
            [SceneDef]
            startscene = 1
            key.skip = s
            key.cancel = b
            disablecancel = 1
            [Scene 0]
            clearcolor = 70,10,40
            layerall.pos = 90,110
            end.time = 1
            [Scene 1]
            layer0.anim = 1
            layer0.offset = 5,-3
            layer0.starttime = 2
            fadeout.time = 4
            end.time = 2
            [Scene 2]
            end.time = 3
            [Begin Action 1]
            0,0,0,0,-1
            """);
        var story = ScreenpackStoryboard.Load(plan, "opening.def") ?? throw new Exception("Missing storyboard.");
        var playback = new StoryboardPlayback(story);
        var layer = playback.Scene.Layers.Single();
        if (playback.SceneIndex != 1 || playback.Scene.Clear != new StoryboardColor(70, 10, 40) ||
            layer.Start != 2 || layer.Art.Sprite.Offset != new Vector2(95, 107))
            throw new Exception("The starting scene and its inherited clear color and layer origin must come from the DEF.");

        playback.Advance(StoryboardCommand.Cancel);
        for (int tick = 1; tick < 4; tick++) playback.Advance(StoryboardCommand.None);
        if (playback.SceneIndex != 1 || playback.Time != 4 || playback.Fade().Alpha != 255)
            throw new Exception("A configured four-tick fade spans the complete fade even with a shorter scene.");
        playback.Advance(StoryboardCommand.None);
        if (playback.SceneIndex != 2 || playback.Time != 0)
            throw new Exception("The following scene starts immediately after a completed outgoing fade.");
        if (playback.FinishesOnNextAdvance)
            throw new Exception("An early skip must belong to the storyboard.");
        playback.Advance(StoryboardCommand.SkipScene);
        if (playback.Active) throw new Exception("Skipping the last image scene must end the storyboard.");

        var natural = new StoryboardPlayback(story);
        for (int tick = 0; tick < 6; tick++)
        {
            if (natural.FinishesOnNextAdvance)
                throw new Exception("The storyboard still owns each refresh before its terminal step.");
            natural.Advance(StoryboardCommand.None);
        }
        natural.Advance(StoryboardCommand.None);
        if (!natural.FinishesOnNextAdvance)
            throw new Exception("The last storyboard step releases its refresh to the next screen.");
        natural.Advance(StoryboardCommand.None);
        if (natural.Active || natural.FinishesOnNextAdvance)
            throw new Exception("The terminal storyboard step finished more than once.");

        CheckStoryboardArtTimeline(root, plan);
        CheckStoryboardArtMotion(root, plan);
        CheckStoryboardLocalizedOrigins(root, plan);
        CheckStoryboardSpriteFallback(root, plan);
        CheckLoadingStoryboard(root, plan);
    }

    private static void CheckLoadingStoryboard(string root, DesktopStartupPlan plan)
    {
        const string path = "wait.def";
        File.WriteAllText(Path.Combine(root, path), """
            [SceneDef]
            waitforloading = 1
            [Scene 0]
            clearcolor = 216,32,32
            end.time = 24
            fadeout.time = 4
            [Scene 1]
            clearcolor = 32,216,32
            end.time = 12
            """);
        var definition = ScreenpackStoryboard.Load(plan, path) ?? throw new Exception("Missing loading storyboard.");
        var ready = new StoryboardPlayback(definition);
        for (int tick = 1; tick <= 4; tick++)
        {
            ready.Advance(StoryboardCommand.SkipScene);
            if (!ready.Active || ready.SceneIndex != 0 || ready.Fade().Alpha != 255 * tick / 4)
                throw new Exception("Ready loading must start the current scene's fade and ignore Skip.");
        }
        ready.Advance(StoryboardCommand.None);
        if (ready.Active) throw new Exception("Ready loading must leave after four displayed ticks without entering scene 1.");

        var pending = new StoryboardPlayback(definition);
        for (int tick = 0; tick < 60; tick++) pending.Advance(StoryboardCommand.SkipScene, loadingReady: false);
        if (!pending.Active || pending.SceneIndex != 1 || pending.Time <= pending.Scene.Duration)
            throw new Exception("Pending loading must run earlier scenes and hold the final scene past its timer.");
        pending.Advance(StoryboardCommand.None);
        if (pending.Active) throw new Exception("The final scene has no fade and must finish as soon as loading is ready.");

        var canceled = new StoryboardPlayback(definition);
        canceled.Advance(StoryboardCommand.Cancel, loadingReady: false);
        if (canceled.Active) throw new Exception("Cancel must be available while waiting for loading.");
        const string independentPath = "not-wait.def";
        File.WriteAllText(Path.Combine(root, independentPath), File.ReadAllText(Path.Combine(root, path))
            .Replace("waitforloading = 1", "waitforloading = 0", StringComparison.Ordinal));
        var independent = ScreenpackStoryboard.Load(plan, independentPath)
            ?? throw new Exception("Missing non-waiting control storyboard.");
        var notWaiting = new StoryboardPlayback(independent);
        notWaiting.Advance(StoryboardCommand.None, loadingReady: true);
        if (!notWaiting.Active || notWaiting.SceneIndex != 0 || notWaiting.Fade().Alpha != 0)
            throw new Exception("Readiness must not start a fade in a non-waiting storyboard.");
        for (int tick = 0; tick < 60; tick++) notWaiting.Advance(StoryboardCommand.None, loadingReady: false);
        if (notWaiting.Active)
            throw new Exception("A non-waiting storyboard must finish on its own timeline even when loading is pending.");
        Console.WriteLine("PASS loading storyboard fades from readiness, holds the final scene while pending, ignores skip, and accepts cancel");
    }

    private static void CheckStoryboardLocalizedOrigins(string root, DesktopStartupPlan plan)
    {
        File.WriteAllText(Path.Combine(root, "localized-origins.def"), """
            [Scene 0]
            layerall.pos = 30,40
            layer0.spr = 10,20
            layer0.offset = 4,6
            [Scene 1]
            layer0.spr = 10,20
            layer0.offset = 4,6
            layer1.text = Cue
            layer1.offset = 2,5
            [Scene 2]
            layerall.pos = 60,70
            layer0.spr = 10,20
            layer0.offset = 4,6
            [Scene 3]
            layer0.spr = 10,20
            layer0.offset = 4,6
            [Scene 4]
            layerall.pos = 80
            layer0.spr = 10,20
            layer0.offset = 4,6
            [Scene 5]
            layerall.pos = 90,95
            layer0.spr = 10,20
            layer0.offset = 4,6
            [Scene 6]
            layer0.spr = 10,20
            layer0.offset = 4,6
            [fr.Scene 0]
            layerall.pos = 100,120
            [FR.Scene 2]
            end.time = 11
            [de.Scene 3]
            layerall.pos = 200,220
            [fr.Scene 5]
            layerall.pos =
            [fr.Scene 6]
            end.time = 11
            """);
        var storyboard = ScreenpackStoryboard.Load(plan, "localized-origins.def")
            ?? throw new Exception("Missing localized storyboard.");
        Vector2[] expected = [new(104, 126), new(34, 46), new(104, 126), new(64, 76),
            new(84, 6), new(4, 6), new(94, 101)];
        var actual = storyboard.Scenes.Select(scene => scene.Layers[0].Art.Sprite.Offset).ToArray();
        if (!actual.SequenceEqual(expected))
            throw new Exception($"Storyboard origins must inherit within each language pass. Expected {string.Join(", ", expected)}, got {string.Join(", ", actual)}.");
        if (storyboard.Scenes[1].Layers[1].Text?.Style.Offset != new Vector2(32, 45))
            throw new Exception("Storyboard text must use the same inherited base origin as sprite layers.");
    }

    private static void CheckStoryboardArtMotion(string root, DesktopStartupPlan plan)
    {
        File.WriteAllBytes(Path.Combine(root, "moving.sff"), Archive());
        File.WriteAllText(Path.Combine(root, "moving.def"), """
            [SceneDef]
            spr = moving.sff
            [Scene 0]
            end.time = 5
            layer0.anim = 210
            layer0.velocity = 4,2
            layer0.accel = 2,-2
            layer0.friction = 0.5,1
            layer1.anim = 210
            layer1.localcoord = 800,480
            layer1.velocity = -3,8
            layer1.accel = 1,0
            layer1.friction = 1,0.5
            layer2.spr = 10,20
            layer2.localcoord = 640,480
            layer2.velocity = 0.3,0.2
            layer2.friction = 0.5,0.5
            layer3.anim = 999
            layer3.spr = 10,21
            layer3.velocity = 2,0
            layer3.starttime = 3
            layer3.endtime = 4
            [Scene 1]
            end.time = 3
            jump = 0
            layer0.anim = 210
            layer0.velocity = 10,1
            [Begin Action 210]
            10,20,0,0,-1
            """);
        var definition = ScreenpackStoryboard.Load(plan, "moving.def") ?? throw new Exception("Missing moving actors storyboard.");
        var playback = new StoryboardPlayback(definition);
        var sprites = new ScreenpackSprites(definition.Sprites!, definition.Actions);

        var stopped = new Vector2(.15f, .1f);
        Observe(0, 0, [new(4, 2), new(-1.5f, 4), stopped, null]);
        Advance();
        Observe(0, 1, [new(4, 2), new(-1.5f, 4), stopped, null]);
        Advance();
        Observe(0, 2, [new(8, 2), new(-2.5f, 6), stopped, null]);
        Advance();
        Observe(0, 3, [new(12, 0), new(-3, 7), stopped, new(2, 0)]);
        var fallback = playback.Scene.Layers[3];
        if (playback.ArtAt(fallback) is not { } art || sprites.Sample(fallback.Art.Sprite, art.SampleTick)?.Sprite?.Number != 21)
            throw new Exception("The delayed actor must move its fallback sprite when the AIR action is unavailable.");
        Advance();
        Observe(0, 4, [new(16, -4), new(-3, 7.5f), stopped, null]);
        Advance();
        Observe(1, 0, [new(10, 1)]);
        Advance();
        Observe(1, 1, [new(20, 2)]);
        Advance(2);
        Observe(0, 0, [new(20, -10), new(-2.5f, 7.75f), stopped, null]);
        Advance(3);
        Observe(0, 3, [new(32, -40), new(2, 7.875f), stopped, new(4, 0)]);
        Console.WriteLine("PASS storyboard actor movement integrates per layer, honors local coordinates and resumes after jumps");

        void Advance(int count = 1)
        {
            for (int i = 0; i < count; i++) playback.Advance(StoryboardCommand.None);
        }

        void Observe(int scene, int tick, Vector2?[] expected)
        {
            var actual = playback.Scene.Layers.Select(layer => playback.ArtAt(layer)?.Displacement).ToArray();
            if (playback.SceneIndex != scene || playback.Time != tick || !actual.SequenceEqual(expected))
                throw new Exception($"Storyboard actor movement in scene {playback.SceneIndex}, tick {playback.Time}: " +
                    $"expected scene {scene}, tick {tick} and [{string.Join(", ", expected)}], got [{string.Join(", ", actual)}].");
        }
    }

    private static void CheckStoryboardArtTimeline(string root, DesktopStartupPlan plan)
    {
        File.WriteAllBytes(Path.Combine(root, "actors.sff"), Archive());
        File.WriteAllText(Path.Combine(root, "actors.def"), """
            [SceneDef]
            spr = actors.sff
            [Scene 0]
            end.time = 30
            layer0.anim = 210
            layer1.anim = 210
            layer2.anim = 211
            layer2.starttime = 3
            layer3.text = Hello, actors.
            layer3.starttime = 6
            layer4.anim = 212
            layer4.endtime = 2
            [Scene 1]
            end.time = 30
            jump = 0
            layer0.anim = 210
            [Begin Action 210]
            10,20,0,0,1
            LoopStart
            10,21,0,0,2
            10,20,0,0,0
            -1,0,0,0,1
            [Begin Action 211]
            10,20,0,0,3
            10,20,0,0,0
            10,21,0,0,-1
            [Begin Action 212]
            10,20,0,0,1
            10,21,0,0,1
            10,20,0,0,-1
            """);
        var definition = ScreenpackStoryboard.Load(plan, "actors.def") ?? throw new Exception("Missing actors storyboard.");
        var playback = new StoryboardPlayback(definition);
        var sprites = new ScreenpackSprites(definition.Sprites!, definition.Actions);

        Observe(0, 0, [20, 20, null, null, 20]);
        playback.Advance(StoryboardCommand.None);
        Observe(0, 1, [20, 20, null, null, 20]);
        playback.Advance(StoryboardCommand.None);
        Observe(0, 2, [21, 21, null, null, null]);
        // Step exactly at layer4.endtime. Its last sample should still be 21
        // when the jump back makes this layer visible again.
        playback.Advance(StoryboardCommand.None);
        Observe(0, 3, [21, 21, 20, null, null]);
        playback.Advance(StoryboardCommand.SkipScene);
        Observe(0, 6, [null, null, 20, null, null]);
        playback.Advance(StoryboardCommand.None);
        Observe(0, 7, [21, 21, 20, null, null]);
        playback.Advance(StoryboardCommand.SkipScene);
        Observe(0, 8, [21, 21, 21, null, null]);
        playback.Advance(StoryboardCommand.SkipScene);
        Observe(1, 0, [null]);
        playback.Advance(StoryboardCommand.SkipScene);
        Observe(0, 0, [21, 21, null, null, 21]);
        playback.Advance(StoryboardCommand.None);
        playback.Advance(StoryboardCommand.None);
        playback.Advance(StoryboardCommand.None);
        Observe(0, 3, [21, 21, 21, null, null]);
        Console.WriteLine("PASS storyboard actors sample once per UI tick, share AIR actions, and retain them across skips and jumps");

        void Observe(int scene, int tick, int?[] expected)
        {
            var actual = playback.Scene.Layers.Select(layer =>
                playback.ArtTick(layer) is { } sampleTick ? sprites.Sample(layer.Art.Sprite, sampleTick)?.Sprite?.Number : null);
            if (playback.SceneIndex != scene || playback.Time != tick || !actual.SequenceEqual(expected))
                throw new Exception($"Storyboard actor art in scene {playback.SceneIndex}, tick {playback.Time}: " +
                    $"expected scene {scene}, tick {tick} and [{string.Join(",", expected)}], got [{string.Join(",", actual)}].");
        }
    }

    private static void CheckStoryboardSpriteFallback(string root, DesktopStartupPlan plan)
    {
        const string story = "story-sff/intro.def";
        string directory = Path.Combine(root, "story-sff");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(root, story), """
            [SceneDef]
            spr = base.sff
            snd = cue.snd
            [fr.SceneDef]
            spr = localized.sff
            [Scene 0]
            end.time = 4
            layer0.text = BASE
            sound0.value = 0,0
            sound0.starttime = 1
            [fr.Scene 0]
            layer0.text = LOCALISE
            """);
        File.WriteAllBytes(Path.Combine(directory, "base.sff"), Archive());
        File.WriteAllBytes(Path.Combine(root, "localized.sff"), Archive());
        string near = Path.Combine(directory, "localized.sff");
        File.WriteAllBytes(near, Archive());

        // Use an actual PCM entry with an embedded WAVE of the original loader's minimum size.
        const int sampleCount = 84;
        using (var cueFile = new BinaryWriter(File.Create(Path.Combine(directory, "cue.snd"))))
        {
            cueFile.Write("ElecbyteSnd\0"u8);
            foreach (int field in new[] { 0, 1, 24, 0, 44 + sampleCount, 0, 0 })
                cueFile.Write(field);
            cueFile.Write("RIFF"u8);
            cueFile.Write(36 + sampleCount);
            cueFile.Write("WAVEfmt "u8);
            cueFile.Write(16);
            cueFile.Write((ushort)1);
            cueFile.Write((ushort)1);
            cueFile.Write(8000);
            cueFile.Write(8000);
            cueFile.Write((ushort)1);
            cueFile.Write((ushort)8);
            cueFile.Write("data"u8);
            cueFile.Write(sampleCount);
            cueFile.Write(new byte[sampleCount]);
        }
        Check("en", "story-sff/base.sff", "BASE");
        Check("fr", "story-sff/localized.sff", "LOCALISE");
        File.WriteAllBytes(near, "not an SFF"u8.ToArray());
        Check("fr", null, "LOCALISE", "[SceneDef] spr 'story-sff/localized.sff' could not be loaded");
        File.Delete(near);
        Check("fr", "localized.sff", "LOCALISE");

        File.Delete(Path.Combine(root, "localized.sff"));
        Check("fr", null, "LOCALISE", "[SceneDef] spr 'localized.sff' was not found");
        File.WriteAllText(Path.Combine(root, story), File.ReadAllText(Path.Combine(root, story))
            .Replace("spr = localized.sff", "spr = ; explicitly disabled", StringComparison.Ordinal));
        Check("fr", null, "LOCALISE");

        void Check(string language, string? source, string text, string? diagnostic = null)
        {
            var authored = ScreenpackStoryboard.Load(plan with { Language = language }, story)!;
            var playback = new StoryboardPlayback(authored);
            if (authored.Sprites?.Source != source
                || (diagnostic is null ? authored.SpriteWarning is not null
                    : authored.SpriteWarning?.Contains(diagnostic, StringComparison.Ordinal) != true)
                || (source is not null && authored.Sprites!.Find(10, 20) is null)
                || playback.Scene.Layers.Single().Text?.Content != text || playback.Scene.Duration != 4)
                throw new Exception("Storyboard must retain the chosen sprite source, diagnostic, caption and timing.");
            playback.Advance(StoryboardCommand.None);
            if (playback.StartedSounds.Count != 0) throw new Exception("Storyboard sound began too early.");
            playback.Advance(StoryboardCommand.None);
            var cue = playback.StartedSounds.Single().Sample;
            if (cue.Group != 0 || cue.Number != 0 || cue.Samples != sampleCount)
                throw new Exception("A storyboard sprite failure must not suppress an independent sound cue.");
        }
    }

    internal static void CheckStoryboardSoundTimeline(string root)
    {
        var plan = DesktopStartup.Load(root, [], persist: false, systemLocale: "en");
        var definition = ScreenpackStoryboard.Load(plan, "reference/sound-story.def")
            ?? throw new Exception("The sound test storyboard failed to load.");
        var timeline = new StoryboardPlayback(definition);
        var started = new List<(int Tick, int Number, float Gain, int Offset)>();
        for (int tick = 0; timeline.Active && tick < 100; tick++)
        {
            timeline.Advance(StoryboardCommand.None);
            foreach (var sound in timeline.StartedSounds)
                started.Add((tick, sound.Sample.Number, sound.Gain, sound.StartSample));
        }
        if (timeline.Active || !started.SequenceEqual([(0, 0, 1f, 0), (23, 1, .5f, 5760), (61, 2, 1f, 0)]))
            throw new Exception($"Unexpected storyboard cues: {string.Join(", ", started)}.");

        var skipped = new StoryboardPlayback(definition);
        skipped.Advance(StoryboardCommand.SkipScene);
        if (skipped.SceneIndex != 1 || skipped.StartedSounds.Single().Sample.Number != 0)
            throw new Exception("A skip still emits the cue at the current tick before changing scenes.");
        skipped.Advance(StoryboardCommand.None);
        if (skipped.StartedSounds.Count != 0)
            throw new Exception("The preceding scene's sound cue must not be replayed.");
        Console.WriteLine("PASS exact storyboard sound starts at ticks 0/23/61 and a skip preserves the current cue");
    }

    private static void CheckStages(string root, DesktopStartupPlan plan)
    {
        Directory.CreateDirectory(Path.Combine(root, "stages"));
        foreach (string stage in new[] { "first", "second", "hidden" })
            File.WriteAllText(Path.Combine(root, "stages", stage + ".def"), $"[Info]\nname = {stage}\n");
        File.WriteAllText(Path.Combine(root, "data", "select.def"), """
            [ExtraStages]
            stages/first.def
            stages/second.def
            stages/hidden.def, unlock = false
            """);
        var roster = SelectRoster.Load(plan);
        var defaultChooser = new ScreenpackStageSelection(plan, roster, 1);
        if (defaultChooser.Current is not null || !defaultChooser.Move(1) || defaultChooser.Current?.Name != "first" ||
            !defaultChooser.Move(-1) || defaultChooser.Number != 0 || !defaultChooser.Move(-1) ||
            defaultChooser.Current?.Name != "second" || defaultChooser.Confirm(new Random(1))?.Path != "stages/second.def")
            throw new Exception("The default stage cursor must walk Random, first, Random, last, excluding locked stages.");
        var noRandom = new ScreenpackStageSelection(plan, roster, 0);
        if (noRandom.Current?.Name != "first" || !noRandom.Move(-1) || noRandom.Current?.Name != "second")
            throw new Exception("The disabled Random mode must wrap between the first and last real stages.");
        var randomLast = new ScreenpackStageSelection(plan, roster, 2);
        if (randomLast.Current?.Name != "first" || !randomLast.Move(-10) || randomLast.Number != 0 ||
            !randomLast.Move(-1) || randomLast.Current?.Name != "second")
            throw new Exception("The alternate Random mode must start at the first stage and wrap ten-step navigation.");
    }

    private static void Frame(ScreenpackSprites art, ScreenpackSpriteStyle style, int tick, int? number,
        Vector2 offset, Vector2 scale)
    {
        var sample = art.Sample(style, tick);
        if (sample is not { } frame || frame.Sprite?.Number != number || frame.Offset != offset || frame.Scale != scale)
            throw new Exception($"Unexpected sprite geometry at action {style.Animation} tick {tick}: {sample}.");
    }

    private static void Put(ZipArchive zip, string name, byte[] bytes)
    {
        using var entry = zip.CreateEntry(name).Open();
        entry.Write(bytes);
    }

    private static byte[] Archive()
    {
        const int spriteTable = 512, paletteTable = spriteTable + 2 * 28;
        const int local = paletteTable + 2 * 16, paletteBytes = 256 * 4;
        var data = new byte[local + 2 * paletteBytes + 2];
        "ElecbyteSpr\0"u8.CopyTo(data);
        data[13] = 1;
        data[15] = 2;
        Int(36, spriteTable);
        Int(40, 2);
        Int(44, paletteTable);
        Int(48, 2);
        Int(52, local);
        Int(56, 2 * paletteBytes + 2);
        WriteSprite(spriteTable, 20, 2, -3, 2 * paletteBytes);
        WriteSprite(spriteTable + 28, 21, -1, 4, 2 * paletteBytes + 1);
        Short(paletteTable + 2, 1);
        Short(paletteTable + 4, 256);
        Int(paletteTable + 12, paletteBytes);
        data[local + 4] = 255;
        data[local + 7] = 255;
        Short(paletteTable + 16, 1);
        Short(paletteTable + 20, 256);
        Int(paletteTable + 24, paletteBytes);
        Int(paletteTable + 28, paletteBytes);
        data[local + paletteBytes + 6] = 255;
        data[local + paletteBytes + 7] = 255;
        data[^2] = 1;
        data[^1] = 1;
        return data;

        void WriteSprite(int start, int number, int axisX, int axisY, int offset)
        {
            Short(start, 10);
            Short(start + 2, number);
            Short(start + 4, 1);
            Short(start + 6, 1);
            Short(start + 8, axisX);
            Short(start + 10, axisY);
            data[start + 15] = 8;
            Int(start + 16, offset);
            Int(start + 20, 1);
        }

        void Int(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), value);
        void Short(int offset, int value) => BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(offset), unchecked((ushort)value));
    }

    private sealed class FixtureDirectory : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("screenpack-select-art-");
        public string Path => directory.FullName;
        public void Dispose() => directory.Delete(recursive: true);
    }
}
