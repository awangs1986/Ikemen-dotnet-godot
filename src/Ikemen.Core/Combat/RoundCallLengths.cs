// Ikemen GO v1.0.0 fightscreen.go: handleRoundIntro and AnimTextSnd.End.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Linq;
using Ikemen.Core.Animation;
using Ikemen.Core.Content;

namespace Ikemen.Core.Combat;

/// <summary>Tick when the round call can end, measured from its first display tick.</summary>
internal sealed record RoundCallLengths(int Common, int? Single, int? Final, int[] Numbered)
{
    internal static readonly RoundCallLengths Default = new(0, null, null, []);

    public bool Equals(RoundCallLengths? other) => other is not null && Common == other.Common
        && Single == other.Single && Final == other.Final && Numbered.AsSpan().SequenceEqual(other.Numbered);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Common);
        hash.Add(Single);
        hash.Add(Final);
        foreach (int length in Numbered) hash.Add(length);
        return hash.ToHashCode();
    }

    internal int AfterStart(int number, bool decisive, bool maximumDrawsReached)
    {
        int? selected = decisive && number == 1 ? Single : decisive && maximumDrawsReached ? Final : null;
        return Math.Max(Common, selected ?? (number <= Numbered.Length ? Numbered[number - 1] : 0));
    }

    internal static RoundCallLengths Read(CharacterSection? section, AirActionTable actions)
    {
        if (section is null) return Default;
        return new(End("round.default"), Variant("round.single"), Variant("round.final"),
            Enumerable.Range(1, 9).Select(number => End($"round{number}")).ToArray());

        int? Variant(string prefix) => section.Get(prefix + ".snd") is { Text.Length: > 0 } sound
            && CharacterIni.ReadInteger(sound.Text.Split(',', 2)[0]) != -1 ? End(prefix) : null;

        int End(string prefix)
        {
            if (section.Get(prefix + ".displaytime") is { Text.Length: > 0 } display)
            {
                int ticks = CharacterIni.ReadInteger(display.Text);
                if (ticks >= 0) return Math.Max(0, ticks - 1);
            }
            if (section.Get(prefix + ".anim") is not { Text.Length: > 0 } animation ||
                actions.Find(CharacterIni.ReadInteger(animation.Text)) is not { } action) return 0;
            return action.TotalTime < 0 ? action.Elements.Sum(element => Math.Max(0, element.Duration)) : action.TotalTime;
        }
    }
}
