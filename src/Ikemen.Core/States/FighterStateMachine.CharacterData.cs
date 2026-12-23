// Ikemen GO v1.0.0 bytecode.go saveFile.Run and loadFile.Run.
// Character state remains deterministic for synchronized-input sessions: the
// desktop filesystem is not a synchronized input or a rollback side effect.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

// Models the observable shape of Go's workBe. Only SaveFile/LoadFile retain aliases
// to previously visited argument groups, so no bytecode or caller expressions are retained.
internal struct ScriptArgumentScratch
{
    internal int Length { get; private set; }
    internal int Capacity { get; private set; }

    internal bool Visit(int width)
    {
        bool reused = width <= Capacity;
        if (!reused) Capacity = width;
        Length = width;
        return reused;
    }

    internal void CompactForCheckpoint() => Capacity = Length;
}

public sealed partial class FighterStateMachine
{
    internal Func<bool>? PermitCharacterFileIo { private get; set; }
    internal Func<int, bool>? VisitSharedScriptArgumentGroup { private get; set; }
    private ScriptArgumentScratch standaloneScriptArguments;

    private bool VisitScriptArgumentGroup(int width) =>
        VisitSharedScriptArgumentGroup?.Invoke(width) ?? standaloneScriptArguments.Visit(width);

    private void RunCharacterData(StateController controller, bool save)
    {
        string verb = save ? "SaveFile" : "LoadFile";
        if (controller.CharacterData is not { } script) return;
        var exactMaps = script.ExactMaps;
        var includes = script.MapSubstrings;
        bool redirected = controller.Parameters.ContainsKey("redirectid");
        // With no redirect, getRedirectedChar scans all groups before the actual run.
        if (redirected) VisitScriptArgumentGroup(1);
        else VisitFileGroups();
        if (ResolveControllerTarget(controller.Parameters, verb) is not { } target) return;
        bool includeReusedBuffer = VisitFileGroups();
        if (script is not { Kind: { } kind, Path.Length: > 0 }) return;
        if (PermitCharacterFileIo?.Invoke() == false)
        {
            target.Warn($"{verb}: filesystem access is disabled for synchronized sessions");
            return;
        }
        bool filtered = exactMaps.Length > 0 || includes.Length > 0;
        if (kind == CharacterDataKind.Map && exactMaps.Length > 0 && includeReusedBuffer)
        {
            // The following include group overwrites the exact group's backing array only when it
            // reuses workBe. Copy the observable keys, leaving compiled controller data immutable.
            exactMaps = (string[])exactMaps.Clone();
            Array.Copy(includes, exactMaps, Math.Min(includes.Length, exactMaps.Length));
        }
        try
        {
            string path = CharacterDataPath(program.CharacterContentRoot, program.DefinitionPath, script.Path);
            if (save) Save(path);
            else Load(path);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            target.Warn($"{verb}: {error.Message}");
        }

        bool VisitFileGroups()
        {
            // Go's saveLoadFileSub emits redirect, path, savedata, maps, then maps.include.
            if (redirected) VisitScriptArgumentGroup(1);
            VisitScriptArgumentGroup(1);
            if (script.Kind is not null) VisitScriptArgumentGroup(1);
            if (exactMaps.Length > 0) VisitScriptArgumentGroup(exactMaps.Length);
            return includes.Length > 0 && VisitScriptArgumentGroup(includes.Length);
        }

        bool Include(string key) => includes.Any(part => key.Contains(part, StringComparison.Ordinal));
        CnsVariableBank Bank() => kind == CharacterDataKind.Var ? CnsVariableBank.Var : CnsVariableBank.FVar;

        void Save(string path)
        {
            Dictionary<string, float>? maps = null;
            if (kind == CharacterDataKind.Map)
            {
                maps = new(StringComparer.Ordinal);
                if (filtered)
                {
                    foreach (string key in exactMaps) maps[key] = target.characterMap.GetValueOrDefault(key);
                    foreach (var pair in target.characterMap)
                        if (Include(pair.Key)) maps[pair.Key] = pair.Value;
                    if (maps.Count == 0) target.Warn("SaveFile: no maps matched filters");
                }
                else maps = target.characterMap;
            }
            // Do not let a downloaded character overwrite other project files.
            bool replaceExisting = File.Exists(path);
            if (replaceExisting)
            {
                var existing = new CharacterDataGob.Reader(ReadBytes(path));
                var existingKind = CharacterDataGob.DecodeKind(ref existing);
                CharacterDataGob.DecodeValues(ref existing, existingKind);
            }
            byte[] payload = CharacterDataGob.Encode(kind, maps, kind == CharacterDataKind.Map
                ? null : target.Variables.ReadBank(Bank()));
            string sibling = Path.Combine(Path.GetDirectoryName(path)!, $".ikemen-{Guid.NewGuid():N}.tmp");
            bool ownsTemporary = false;
            try
            {
                using (var stream = new FileStream(sibling, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownsTemporary = true;
                    stream.Write(payload);
                }
                File.Move(sibling, path, overwrite: replaceExisting);
                ownsTemporary = false;
            }
            finally
            {
                if (ownsTemporary) File.Delete(sibling);
            }
        }

        void Load(string path)
        {
            byte[] bytes = ReadBytes(path);
            var reader = new CharacterDataGob.Reader(bytes);
            CharacterDataKind type;
            try { type = CharacterDataGob.DecodeKind(ref reader); }
            catch (InvalidDataException) { target.Warn("LoadFile: cannot read savedata type"); return; }
            if (type != kind) { target.Warn("LoadFile: savedata type does not match"); return; }
            (Dictionary<string, float>? maps, Dictionary<int, CnsValue>? variables) decoded;
            try { decoded = CharacterDataGob.DecodeValues(ref reader, type); }
            catch (InvalidDataException)
            {
                target.Warn($"LoadFile: cannot read {kind.ToString().ToLowerInvariant()} data");
                return;
            }

            // Decode completely before changing the receiving fighter.
            if (kind != CharacterDataKind.Map) target.Variables.ReplaceBank(Bank(), decoded.variables!);
            else if (!filtered) target.characterMap = decoded.maps!;
            else
            {
                int matched = 0;
                foreach (var (key, value) in decoded.maps!)
                {
                    if (!exactMaps.Contains(key, StringComparer.Ordinal) && !Include(key)) continue;
                    target.characterMap[key] = value;
                    matched++;
                }
                if (matched == 0) target.Warn("LoadFile: no maps matched filters");
            }
        }
    }

    private static byte[] ReadBytes(string path)
    {
        using var input = File.OpenRead(path);
        if (input.Length > CharacterDataGob.MaxBytes) throw new InvalidDataException("Character save exceeds the size limit.");
        byte[] buffer = new byte[(int)input.Length];
        input.ReadExactly(buffer);
        return buffer;
    }

    private static string CharacterDataPath(string? root, string definition, string name)
    {
        if (root is null || definition.Length == 0 ||
            DesktopMotifFile.ArchiveSeparator(DesktopStartup.Slash(definition)) >= 0)
            throw new IOException("Character data needs a writable, unpacked character directory.");
        name = name.Replace('\\', '/');
        if (Path.IsPathRooted(name) || name.Contains(':'))
            throw new IOException("Character data path must be relative.");
        string characterDirectory = Path.GetDirectoryName(Path.GetFullPath(definition, root))!;
        string full = Path.GetFullPath(name, characterDirectory);
        string relative = Path.GetRelativePath(root, full);
        string[] components = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (Path.IsPathRooted(relative) || components.Any(part => part is ".." or "." or ""))
            throw new IOException("Character data path leaves the game directory.");

        string current = root;
        for (int i = 0; i < components.Length; i++)
        {
            string component = components[i];
            if (OperatingSystem.IsWindows() && (component.EndsWith(' ') || component.EndsWith('.')
                || IsWindowsDevice(component.Split('.', 2)[0])))
                throw new IOException("Invalid character data filename.");
            current = Path.Combine(current, component);
            if (i == components.Length - 1 && !File.Exists(current) && !Directory.Exists(current))
            {
                if (new FileInfo(current).LinkTarget is not null) throw new IOException("Symbolic links are not permitted for character data.");
                continue;
            }
            FileAttributes attributes = File.GetAttributes(current);
            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0 ||
                attributes.HasFlag(FileAttributes.Directory) == (i == components.Length - 1))
                throw new IOException("Invalid character data path.");
        }
        return full;

        static bool IsWindowsDevice(string name) => name.ToUpperInvariant() switch
        {
            "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" => true,
            { Length: 4 } value when value[..3] is "COM" or "LPT" => value[3] is >= '0' and <= '9' or '¹' or '²' or '³',
            _ => false,
        };
    }
}
