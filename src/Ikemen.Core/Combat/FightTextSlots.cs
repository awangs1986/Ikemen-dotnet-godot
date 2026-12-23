// Ikemen GO v1.0.0 char.go spawnText/removeText and system.go charTextsUpdate/drawCharTexts.
using System;
using System.Collections.Generic;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

internal sealed class FightTextSlots
{
    private readonly record struct ActiveText(int Owner, int Id, FightTextState State);
    private readonly SortedList<int, List<ActiveText>> slots = new();

    internal int Count(int slot) => slots.TryGetValue(slot, out var texts) ? texts.Count : 0;

    internal int CountOwned(int slot, int owner, int id)
    {
        if (!slots.TryGetValue(slot, out var texts)) return 0;
        int count = 0;
        foreach (var text in texts)
            if (text.Owner == owner && (id == -1 || text.Id == id)) count++;
        return count;
    }

    internal void Add(int slot, int owner, int id, FightTextState state)
    {
        if (!slots.TryGetValue(slot, out var texts)) slots.Add(slot, texts = new());
        texts.Add(new(owner, id, state));
    }

    internal void Modify(int slot, int owner, int id, int index, Func<Func<FightTextState, FightTextState>> prepare)
    {
        if (!slots.TryGetValue(slot, out var texts)) return;
        Func<FightTextState, FightTextState>? edit = null;
        int match = 0;
        for (int i = 0; i < texts.Count; i++)
        {
            var text = texts[i];
            if (text.Owner != owner || id != -1 && text.Id != id) continue;
            if (index >= 0 && match++ != index) continue;
            edit ??= prepare();
            texts[i] = text with { State = edit(text.State) };
            if (index >= 0) break;
        }
    }

    internal void Remove(int slot, int owner, int id, int index)
    {
        if (!slots.TryGetValue(slot, out var texts)) return;
        int match = 0;
        bool removed = false;
        for (int i = 0; i < texts.Count; i++)
        {
            var text = texts[i];
            if (text.Owner != owner || id >= 0 && text.Id != id) continue;
            if (index < 0 || index == match)
            {
                texts[i] = text with { State = text.State with { Remaining = 0 } };
                removed = true;
                if (index >= 0) break;
            }
            match++;
        }
        if (!removed) return;
        texts.RemoveAll(text => text.State.Remaining == 0);
        if (texts.Count == 0) slots.Remove(slot);
    }

    internal void Advance()
    {
        for (int slot = slots.Count - 1; slot >= 0; slot--)
        {
            var texts = slots.Values[slot];
            // A text that reaches zero during this update remains visible through the tick.
            texts.RemoveAll(text => text.State.Remaining == 0);
            if (texts.Count == 0)
            {
                slots.RemoveAt(slot);
                continue;
            }
            for (int i = 0; i < texts.Count; i++)
                texts[i] = texts[i] with { State = texts[i].State.Advance() };
        }
    }

    internal IReadOnlyList<FightTextFrame>? Capture(FighterPaletteEffect? globalPalette = null)
    {
        if (slots.Count == 0) return null;
        var frames = new List<FightTextFrame>();
        foreach (var texts in slots.Values)
            foreach (var text in texts)
            {
                var frame = text.State.Capture();
                frames.Add(globalPalette is null ? frame : frame with
                    { PaletteEffect = FighterPaletteEffect.WithAll(frame.PaletteEffect, globalPalette) });
            }
        return frames.AsReadOnly();
    }

    internal void Clear() => slots.Clear();

    internal FightTextSlots Copy()
    {
        var copy = new FightTextSlots();
        foreach (var (slot, texts) in slots) copy.slots.Add(slot, new(texts));
        return copy;
    }
}
