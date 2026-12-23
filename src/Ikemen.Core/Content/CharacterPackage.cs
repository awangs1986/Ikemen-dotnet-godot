using System;
using System.Collections.Generic;
using Ikemen.Core.States;

namespace Ikemen.Core.Content;

public enum CharacterResourceKind
{
    CommonConstants, Constants, Sprites, Animation, CommonAnimation, Sound,
    Commands, CommonCommands, States, CommandStates, CommonStates, Palette, SpriteShader, MoveList, Font
}

// Source and Path are relative to the game root, with '/' separators. Line numbers start at 1.
public sealed record CharacterDependency(CharacterResourceKind Kind, string Key, string Source,
    int SourceLine, string Reference, string Path, string Sha256);

public sealed record CharacterDiagnostic(string Character, string Source, int SourceLine,
    string Key, string Reference, string Message);

public sealed record CharacterPackage(string Definition, string DefinitionSha256, string Name,
    string DisplayName, string Author, IReadOnlyList<int> LocalCoordinate,
    IReadOnlyList<CharacterDependency> SelectionReads, IReadOnlyList<CharacterDependency> Dependencies,
    IReadOnlyList<CharacterDiagnostic> Warnings)
{
    internal IReadOnlyDictionary<int, (string Path, int Height)> Fonts { get; init; } =
        new Dictionary<int, (string, int)>();
    internal IReadOnlyList<IniValue> FightEffectFiles { get; init; } = [];
    internal string RollbackNameBytes { get; init; } = "";
    internal IReadOnlyDictionary<string, string> MapDefaults { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
    internal string LifebarName { get; init; } = DisplayName;
    internal float PortraitScale { get; init; } = 1;
    internal string Language { get; init; } = "en";
    internal IReadOnlyDictionary<string, string>? ConfigurationHashes { get; init; }
    internal CharacterScriptOptions ScriptOptions { get; init; } = new();
}

internal sealed record CharacterScriptOptions(float ControllerStickSensitivity = 0.5f,
    float TurnsRecoveryBase = 0, float TurnsRecoveryBonus = 27.5f, bool TeamLifeShare = false,
    int ClipboardRows = 2, bool DizzyEnabled = false, bool GuardBreakEnabled = false, bool AutoGuardEnabled = false,
    bool RedLifeEnabled = false)
{
    internal ScriptGameOptions GameOptions { get; init; } = ScriptGameOptions.Embedded;
}

public sealed class CharacterImportException : Exception
{
    public CharacterDiagnostic Diagnostic { get; }

    internal CharacterImportException(CharacterDiagnostic diagnostic) : base(
        $"{diagnostic.Source}:{diagnostic.SourceLine}: {diagnostic.Key} '{diagnostic.Reference}': {diagnostic.Message}")
        => Diagnostic = diagnostic;
}
