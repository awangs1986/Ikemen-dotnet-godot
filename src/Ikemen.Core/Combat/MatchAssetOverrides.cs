// Ikemen GO bytecode.go matchRestart.Run and system.go Loader.loadChar/loadStage.
using System;
using System.Linq;

namespace Ikemen.Core.Combat;

internal sealed record MatchAssetOverrides(string? Stage, string?[] Fighters, int?[] Palettes)
{
    internal static MatchAssetOverrides Empty { get; } = new(null, new string?[8], new int?[8]);

    internal MatchAssetOverrides Apply(MatchRestartRequest request, string root)
    {
        string?[] fighters = (string?[])Fighters.Clone();
        int?[] palettes = (int?[])Palettes.Clone();
        for (int slot = 0; slot < fighters.Length; slot++)
        {
            if (request.CharacterDefinitions[slot] is { } fighter) fighters[slot] = Resolve(fighter, "chars/");
            if (request.Palettes[slot] is { } palette) palettes[slot] = palette;
        }
        return new(request.StageDefinition is { } stage ? Resolve(stage, "stages/") : Stage, fighters, palettes);

        string Resolve(string name, string fallback)
        {
            name = name.Split(';', 2)[0].Trim().Replace('\\', '/');
            return name.Length == 0 ? "" :
                ScreenpackAssets.Search(root, name, fallback, request.CallerDefinition, "", "data/") ?? name;
        }
    }

    internal MatchSetup Apply(MatchSetup original) => original with
    {
        Stage = string.IsNullOrEmpty(Stage) ? original.Stage : Stage,
        Player1 = Fighter(1, original.Player1),
        Player2 = Fighter(2, original.Player2),
        Player1Palette = Palette(1, original.Player1Palette),
        Player2Palette = Palette(2, original.Player2Palette),
        Player1SimulPartners = original.Player1SimulPartners?.Select((member, index) =>
            member with { Character = Fighter(3 + 2 * index, member.Character), Palette = Palette(3 + 2 * index, member.Palette) }).ToArray(),
        Player2SimulPartners = original.Player2SimulPartners?.Select((member, index) =>
            member with { Character = Fighter(4 + 2 * index, member.Character), Palette = Palette(4 + 2 * index, member.Palette) }).ToArray(),
        Player1TagPartners = original.Player1TagPartners?.Select((member, index) =>
            member with { Character = Fighter(3 + 2 * index, member.Character), Palette = Palette(3 + 2 * index, member.Palette) }).ToArray(),
        Player2TagPartners = original.Player2TagPartners?.Select((member, index) =>
            member with { Character = Fighter(4 + 2 * index, member.Character), Palette = Palette(4 + 2 * index, member.Palette) }).ToArray(),
        Player1TurnsReserves = original.Player1TurnsReserves?.Select((member, index) =>
            member with { Character = Fighter(3 + 2 * index, member.Character), Palette = Palette(1, member.Palette) }).ToArray(),
        Player2TurnsReserves = original.Player2TurnsReserves?.Select((member, index) =>
            member with { Character = Fighter(4 + 2 * index, member.Character), Palette = Palette(2, member.Palette) }).ToArray(),
    };

    private string Fighter(int slot, string fallback) => slot <= Fighters.Length && !string.IsNullOrEmpty(Fighters[slot - 1])
        ? Fighters[slot - 1]! : fallback;

    private int? Palette(int slot, int? fallback) => Palettes[slot - 1] is > 0 ? Palettes[slot - 1] : fallback;
}
