using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;

internal static class ArchiveContentChecks
{
    internal static void Run(string game, string looseFighter)
    {
        const string looseStage = "stages/robot-duel.def", config = "reference/config.ini", fight = "reference/fight.def";
        const string zipFighter = "chars/archive-fighter.zip", zipStage = "stages/archive-stage.zip";
        string fighterRoot = Path.Combine(game, "chars/hit-confirm");
        using (var zip = ZipFile.Open(Path.Combine(game, zipFighter), ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(Path.Combine(game, looseFighter), "archive-fighter/Archive-Fighter.DEF");
            foreach (var file in Directory.EnumerateFiles(fighterRoot))
            {
                // Reference spellings remain unchanged in the DEF; uppercase members exercise case-insensitive lookup.
                if (!file.EndsWith(".def", StringComparison.OrdinalIgnoreCase))
                    zip.CreateEntryFromFile(file, "archive-fighter/" + Path.GetFileName(file).ToUpperInvariant());
            }
        }
        using (var zip = ZipFile.Open(Path.Combine(game, zipStage), ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(Path.Combine(game, looseStage), "Archive-Stage.DEF");
            // The equally named nested DEF is legal only when the root-level one is missing.
            using var shadow = new StreamWriter(zip.CreateEntry("archive-stage/archive-stage.def").Open());
            shadow.Write(File.ReadAllText(Path.Combine(game, looseStage)).Replace("p1startx = -52", "p1startx = -10"));
        }

        var baseline = new CharacterPackageImporter(game, looseFighter, config).Reload();
        var packed = new CharacterPackageImporter(game, zipFighter, config).Reload();
        var required = new[] { CharacterResourceKind.Commands, CharacterResourceKind.States,
            CharacterResourceKind.Animation, CharacterResourceKind.Sprites, CharacterResourceKind.Sound };
        if (baseline.DefinitionSha256 != packed.DefinitionSha256 || baseline.Name != packed.Name ||
            !required.All(kind => packed.Dependencies.Any(dep => dep.Kind == kind &&
                dep.Path.StartsWith(zipFighter + "/", StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("ZIP did not import all five character resources as archive members.");
        foreach (var dependency in packed.Dependencies.Where(dep => required.Contains(dep.Kind)))
            if (!baseline.Dependencies.Any(dep => dep.Kind == dependency.Kind && dep.Key == dependency.Key &&
                dep.Sha256 == dependency.Sha256))
                throw new InvalidOperationException($"Wrong bytes for {dependency.Key}: {dependency.Path}.");

        var standard = MatchDefinition.Load(game, looseFighter, looseFighter, looseStage, fight, config, matchWins: 2);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("reference/match.lua", startup => startup);
        var plan = modes.Open(game,
            ["-config", config, "-p1", "archive-fighter.ZIP", "-p2", zipFighter, "-s", "archive-stage.ZIP", "-rounds", "2"],
            persist: false);
        var archive = QuickVersusMatch.Load(plan, plan.CommandLine).Definition;
        if (!archive.GetFighterSource(1).DefinitionPath.StartsWith(zipFighter + "/", StringComparison.OrdinalIgnoreCase)
            || !archive.GetFighterSource(2).DefinitionPath.StartsWith(zipFighter + "/", StringComparison.OrdinalIgnoreCase)
            || !archive.Setup.Stage.Equals(zipStage + "/archive-stage.def", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Quick VS didn't select both archive fighters and archive stage ({archive.Setup.Stage}).");

        var tape = CombatInputTape.Read(Path.Combine(AppContext.BaseDirectory, "keyboard.json"));
        var originalMatch = standard.Start(tape.Seed);
        var archiveMatch = archive.Start(tape.Seed);
        var plainFrames = tape.Frames.Select(originalMatch.Step).ToArray();
        var archivedFrames = tape.Frames.Select(archiveMatch.Step).ToArray();
        string first = Path.Combine(game, "unpacked-trace.json"), second = Path.Combine(game, "archive-trace.json");
        CombatTrace.Write(first, tape.Seed, plainFrames);
        CombatTrace.Write(second, tape.Seed, archivedFrames);
        if (!File.ReadAllBytes(first).SequenceEqual(File.ReadAllBytes(second)) ||
            !archivedFrames.Any(frame => frame.Player2.Life < frame.Player2.MaximumLife))
            throw new InvalidOperationException("ZIP/loose combat differed or the input did not exercise a hit.");
        Console.WriteLine($"PASS {archivedFrames.Length} Quick VS frames loaded from ZIP fighters and stage match unpacked files");

        CheckLocalizedMoveList(game, looseFighter, looseStage, config, fight);
        CheckSearchOrder(game, looseFighter, config);
        CheckStageAttachmentSearch(game, looseFighter, config, fight);
        CheckStateSuffixSearch(game, looseFighter, config, fight);
        if (!OperatingSystem.IsWindows()) CheckAbsoluteSearchFallback(game, looseFighter, config, plan);

        // Missing both allowed DEF paths must name the archive and must not accept an unrelated member.
        const string missing = "chars/no-matching-def.zip";
        using (var zip = ZipFile.Open(Path.Combine(game, missing), ZipArchiveMode.Create))
            zip.CreateEntryFromFile(Path.Combine(game, looseFighter), "other.def");
        try
        {
            _ = new CharacterPackageImporter(game, missing, config).Reload();
            throw new InvalidOperationException("An archive with no named DEF was accepted.");
        }
        catch (CharacterImportException error) when (error.Message.Contains("no-matching-def", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("PASS archive without a matching DEF returns a targeted diagnostic");
        }
    }

    private static void CheckSearchOrder(string game, string fighter, string config)
    {
        const string archive = "chars/precedence.zip";
        string scriptRoot = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("sound = trainingdummy.snd", "sound = trainingdummy.snd\nmovelist = dual.txt\nmovelist1 = ../only-in-zip-root.txt");
        File.WriteAllText(Path.Combine(game, "dual.txt"), "loose game root");
        Directory.CreateDirectory(Path.Combine(game, "data"));
        File.WriteAllText(Path.Combine(game, "data/dual.txt"), "loose data fallback");
        File.WriteAllText(Path.Combine(game, "only-in-zip-root.txt"), "loose path decoy");
        using (var zip = ZipFile.Open(Path.Combine(game, archive), ZipArchiveMode.Create))
        {
            Append("precedence/precedence.def", definition);
            Append("precedence/dual.txt", "winning member beside DEF");
            Append("dual.txt", "losing member in archive root");
            Append("only-in-zip-root.txt", "archive parent member");
            foreach (string path in Directory.EnumerateFiles(scriptRoot))
                if (!path.EndsWith(".def", StringComparison.OrdinalIgnoreCase))
                    zip.CreateEntryFromFile(path, "precedence/" + Path.GetFileName(path));

            void Append(string name, string content)
            {
                using var member = new StreamWriter(zip.CreateEntry(name).Open());
                member.Write(content);
            }
        }

        var loader = new CharacterPackageImporter(game, archive, config);
        AssertPaths(archive + "/precedence/dual.txt", archive + "/only-in-zip-root.txt");
        using (var zip = ZipFile.Open(Path.Combine(game, archive), ZipArchiveMode.Update))
            zip.GetEntry("precedence/dual.txt")!.Delete();
        AssertPaths("dual.txt", archive + "/only-in-zip-root.txt");
        File.Delete(Path.Combine(game, "dual.txt"));
        AssertPaths("data/dual.txt", archive + "/only-in-zip-root.txt");
        Console.WriteLine("PASS nested ZIP paths and the loose root/data fallbacks use the pinned search order");

        void AssertPaths(string primary, string secondary)
        {
            var actual = loader.Reload().Dependencies.Where(dep => dep.Kind == CharacterResourceKind.MoveList)
                .ToDictionary(dep => dep.Key, dep => dep.Path);
            if (actual.Count != 2 || actual.GetValueOrDefault("movelist") != primary ||
                actual.GetValueOrDefault("movelist1") != secondary)
                throw new InvalidOperationException($"Wrong move-list search order: {string.Join(", ", actual)}.");
        }
    }

    private static void CheckStateSuffixSearch(string game, string fighter, string config, string fight)
    {
        const string archive = "chars/state-suffix.zip";
        const string nested = "state-suffix/state-suffix.def";
        const string target = "extension-probe.cns";
        const string altEntry = "state-suffix/extension-probe.cns.zss";
        const string altScript = """
            [StateDef -4]
            DisplayToClipboard { text: "archive-zss"; }
            """;
        const string directScript = """
            [StateDef -4]
            [State -4, direct]
            type = DisplayToClipboard
            trigger1 = 1
            text = "root-cns"
            """;
        string scriptRoot = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", $"st4 = round.cns\nst5 = '{target}'");
        string fullArchive = Path.Combine(game, archive);
        using (var zip = ZipFile.Open(fullArchive, ZipArchiveMode.Create))
        {
            foreach (string path in Directory.EnumerateFiles(scriptRoot))
                if (!path.EndsWith(".def", StringComparison.OrdinalIgnoreCase))
                    zip.CreateEntryFromFile(path, "state-suffix/" + Path.GetFileName(path));
            Write(zip, nested, definition);
            Write(zip, altEntry, altScript);
        }

        string directPath = Path.Combine(game, target);
        File.WriteAllText(directPath, directScript);
        Expect(target, "root-cns");
        File.WriteAllText(directPath, directScript.Replace("DisplayToClipboard", "NoSuchStateController"));
        try
        {
            Start();
            throw new InvalidOperationException("Compiler failure in a present CNS incorrectly used the .zss alternative.");
        }
        catch (Ikemen.Core.States.StateCompileException error) when (
            error.Diagnostic.Source == target && error.Diagnostic.SourceLine > 0 &&
            error.Message.Contains("NoSuchStateController", StringComparison.OrdinalIgnoreCase))
        { }

        File.Delete(directPath);
        Expect(archive + "/" + altEntry, "archive-zss");
        using (var zip = ZipFile.Open(fullArchive, ZipArchiveMode.Update)) zip.GetEntry(altEntry)!.Delete();
        try
        {
            Start();
            throw new InvalidOperationException("Missing original state and .zss alternative lacked a diagnostic.");
        }
        catch (CharacterImportException error) when (
            error.Diagnostic.Key == "st5" && error.Diagnostic.SourceLine > 0 &&
            error.Diagnostic.Source == archive + "/" + nested && error.Diagnostic.Reference == $"'{target}'")
        { }
        Console.WriteLine("PASS archive state suffix fallback follows full direct search and preserves compile/missing diagnostics");

        void Expect(string path, string message)
        {
            var package = new CharacterPackageImporter(game, archive, config).Reload();
            var dependency = package.Dependencies.Single(d => d.Kind == CharacterResourceKind.States && d.Key == "st5");
            if (dependency.Path != path)
                throw new InvalidOperationException($"State reference selected {dependency.Path}, expected {path}.");
            var frame = Start().Step(new(0, default, default));
            if (frame.Player1.DebugClipboard is not [var value] || value != message)
                throw new InvalidOperationException($"Loaded state from {path} did not execute '{message}'.");
        }

        FightingMatch Start() =>
            MatchDefinition.Load(game, archive, fighter, "stages/robot-duel.def", fight, config).Start(783);

        static void Write(ZipArchive zip, string name, string contents)
        {
            using var member = new StreamWriter(zip.CreateEntry(name).Open());
            member.Write(contents);
        }
    }

    private static void CheckStageAttachmentSearch(string game, string fighter, string config, string fight)
    {
        const string stage = "stages/attachment-matrix/nested.def", archive = "stages/attachment-matrix.zip";
        const string direct = "stages/attachment-matrix/guest.def", siblingDefault = "stages/attachment-matrix/stages/guest.def";
        const string rootDirect = "guest.def", rootDefault = "stages/guest.def";
        const string dataDirect = "data/guest.def", dataDefault = "data/stages/guest.def";
        const string archiveEntry = "attachment-matrix/stages/guest.def";
        const string stageText = "[Info]\nname = Attachment Order\nattachedchar = 'guest.def'\n[StageInfo]\nlocalcoord = 320,240\n";
        // The six definitions are independently locatable but share the test character's assets.
        string sourceDir = Path.GetDirectoryName(fighter)!.Replace('\\', '/');
        string guest = Regex.Replace(File.ReadAllText(Path.Combine(game, fighter)),
            @"(?m)^(cmd|cns|st[0-9]*|stcommon|anim|sprite|sound)\s*=\s*([^\r\n]+)$",
            file => $"{file.Groups[1]} = {sourceDir}/{file.Groups[2].Value.Trim()}");
        Write(stage, stageText);
        foreach (string entry in new[] { direct, siblingDefault, rootDirect, rootDefault, dataDirect, dataDefault })
            Write(entry, guest);
        using (var zip = ZipFile.Open(Path.Combine(game, archive), ZipArchiveMode.Create))
        {
            Add("attachment-matrix/attachment-matrix.def", stageText);
            Add(archiveEntry, guest);
            void Add(string member, string text)
            {
                using var writer = new StreamWriter(zip.CreateEntry(member).Open());
                writer.Write(text);
            }
        }

        Check(archive + "/attachment-matrix/attachment-matrix.def", archive + "/" + archiveEntry);
        foreach (string entry in new[] { direct, siblingDefault, rootDirect, rootDefault, dataDirect, dataDefault })
        {
            Check(stage, entry);
            File.Delete(Path.Combine(game, entry));
        }
        Check(stage, null);
        Console.WriteLine("PASS stage attachment resolution checks the stages fallback under each root, including ZIP and no attachment");
        Write(direct, guest);
        foreach (var (suffix, expected) in new (string, bool)[]
        {
            ("", true), ("01", true), ("+1", true), ("-1", true),
            ("2147483648", true), ("9223372036854775807", true), ("-9223372036854775808", true),
            ("9223372036854775808", false), ("-9223372036854775809", false),
            (" 1", true), ("+", false), ("1x", false), ("١", false), ("1\0", false)
        })
        {
            Write(stage, stageText.Replace("attachedchar =", $"attachedchar{suffix} =", StringComparison.Ordinal));
            Check(stage, expected ? direct : null);
        }
        Console.WriteLine("PASS stage attachment suffixes follow signed 64-bit parsing after the original INI key split");


        void Check(string stagePath, string? expected)
        {
            var definition = MatchDefinition.Load(game, fighter, fighter, stagePath, fight, config);
            var actual = definition.StageAttachments.SingleOrDefault();
            if (actual?.Source.DefinitionPath != expected)
                throw new InvalidOperationException($"Stage {stagePath} loaded '{actual?.Source.DefinitionPath}', expected '{expected}'.");
            var frame = definition.Start(783).Step(new(0, default, default));
            if ((frame.FindPlayer(9) is not null) != (expected is not null))
                throw new InvalidOperationException("The selected attachment did not agree with the live slot.");
        }

        void Write(string path, string text)
        {
            string absolute = Path.Combine(game, path);
            Directory.CreateDirectory(Path.GetDirectoryName(absolute)!);
            File.WriteAllText(absolute, text);
        }
    }

    private static void CheckAbsoluteSearchFallback(string game, string fighter, string config, DesktopStartupPlan plan)
    {
        // An exact absolute path wins. A missing POSIX root path is then joined to each
        // SearchFile context, rather than replacing that context as Path.Combine does.
        string reference = Path.Combine(game, "rooted-probe", "moves.txt");
        string relative = reference.TrimStart('/');
        string directory = Path.GetDirectoryName(fighter)!;
        string fallback = Path.Combine(directory, relative);
        string lateFallback = Path.Combine("data", relative);
        string def = Path.Combine(directory, "rooted-reference.def");
        string text = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("sound = trainingdummy.snd", $"sound = trainingdummy.snd\nmovelist = '{reference}'");
        File.WriteAllText(Path.Combine(game, def), text);
        Write(fallback, "definition-relative");
        Write(lateFallback, "data-relative");
        Write(Path.GetRelativePath(game, reference), "exact absolute");

        var loader = new CharacterPackageImporter(game, def, config);
        AssertMoveList(Path.GetRelativePath(game, reference));
        File.Delete(reference);
        AssertMoveList(fallback);
        File.Delete(Path.Combine(game, fallback));
        AssertMoveList(lateFallback);
        File.Delete(Path.Combine(game, lateFallback));
        var missing = loader.Reload();
        if (missing.Dependencies.Any(dep => dep.Kind == CharacterResourceKind.MoveList) ||
            !missing.Warnings.Any(w => w.Reference == $"'{reference}'" && w.SourceLine > 0))
            throw new InvalidOperationException("Missing exact and fallback paths did not produce a scoped warning.");
        var screenpack = new ScreenpackAssets(plan);
        string motifFallback = Path.Combine(Path.GetDirectoryName(plan.MotifPath)!, relative);
        Write(motifFallback, "motif-relative");
        if (screenpack.Resolve(reference) != motifFallback)
            throw new InvalidOperationException($"Screenpack did not join the missing absolute reference to {plan.MotifPath}.");
        Console.WriteLine("PASS absolute POSIX references check direct, definition-relative, data-relative, and missing paths");

        void AssertMoveList(string expected)
        {
            var actual = loader.Reload().Dependencies.SingleOrDefault(dep => dep.Kind == CharacterResourceKind.MoveList);
            if (actual?.Path != expected)
                throw new InvalidOperationException($"Wrong rooted reference lookup: expected {expected}, loaded {actual?.Path ?? "(missing)"}.");
        }

        void Write(string path, string content)
        {
            string file = Path.Combine(game, path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);
        }
    }

    private static void CheckLocalizedMoveList(string game, string fighter, string stage, string config, string fight)
    {
        const string archive = "chars/locale-probe.zip", japaneseConfig = "reference/config-ja.ini";
        const string japanesePath = "技表.txt", japaneseMoves = "技表: 強攻撃";
        string cnsFolder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("sound = trainingdummy.snd", "sound = trainingdummy.snd\nmovelist = en.txt");
        string localSection = $"\n[ja.Files]\ncns = body.cns\nsprite = robot.sff\nanim = robot.air\n"
            + $"sound = trainingdummy.snd\nmovelist = missing-ja.txt\nmovelist0 = {japanesePath}\n";
        using (var zip = ZipFile.Open(Path.Combine(game, archive), ZipArchiveMode.Create))
        {
            var sjis = CodePagesEncodingProvider.Instance.GetEncoding(932)!;
            using (var output = zip.CreateEntry("locale-probe.def").Open())
                output.Write(sjis.GetBytes(definition + localSection));
            foreach (string path in Directory.EnumerateFiles(cnsFolder))
                if (!path.EndsWith(".def", StringComparison.OrdinalIgnoreCase))
                    zip.CreateEntryFromFile(path, Path.GetFileName(path));
            using (var english = new StreamWriter(zip.CreateEntry("en.txt").Open()))
                english.Write("Original moves");
            using var japanese = zip.CreateEntry(japanesePath).Open();
            japanese.Write(Encoding.UTF8.GetPreamble());
            japanese.Write(Encoding.UTF8.GetBytes(japaneseMoves));
        }
        File.WriteAllText(Path.Combine(game, japaneseConfig),
            File.ReadAllText(Path.Combine(game, config)).Replace("Language = en", "Language = ja"));
        var localized = new CharacterPackageImporter(game, archive, japaneseConfig).Reload();
        var list = localized.Dependencies.Single(dep => dep.Kind == CharacterResourceKind.MoveList);
        if (list.Key != "movelist0" || !list.Path.EndsWith("/" + japanesePath, StringComparison.Ordinal)
            || !localized.Warnings.Any(w => w.Reference == "missing-ja.txt" && w.SourceLine > 0)
            || !localized.Dependencies.Any(dep => dep.Kind == CharacterResourceKind.Commands && dep.Key == "cmd"))
            throw new InvalidOperationException("The localized archive did not retain the base CMD and use the numbered move-list fallback.");
        var japaneseMatch = MatchDefinition.Load(game, archive, archive, stage, fight, japaneseConfig).Start(783);
        var englishMatch = MatchDefinition.Load(game, archive, archive, stage, fight, config).Start(783);
        if (!japaneseMatch.CommandLists().Select(list => list.Text).SequenceEqual([japaneseMoves, japaneseMoves])
            || !englishMatch.CommandLists().Select(list => list.Text).SequenceEqual(["Original moves", "Original moves"]))
            throw new InvalidOperationException("The command-list reader did not load the chosen text or strip its BOM.");
        Console.WriteLine("PASS ZIP localized move lists resolve a Shift-JIS member reference, strip a UTF-8 BOM, and retain base CMD");
    }

}
