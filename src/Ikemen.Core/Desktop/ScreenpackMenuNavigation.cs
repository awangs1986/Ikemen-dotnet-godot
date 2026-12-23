// Menu movement and scroll timing from Ikemen GO v1.0.0 external/script/main.lua.
// See THIRD-PARTY-NOTICES.txt for the upstream copyright and MIT license.
using System;
using System.Linq;

namespace Ikemen.Core;

/// <summary>Menu window capacity, vertical placement and scroll interpolation from the screenpack.</summary>
public sealed record ScreenpackMenuMotion(int VisibleItems, float RowSpacing, float TweenFactor = 0, bool SnapOnWrap = false);

public readonly record struct ScreenpackMenuStep(bool SelectionChanged, bool Wrapped, bool PlayMoveSound);

/// <summary>Zero-based focus and scrolling for one page. Call Step once per menu logic tick.</summary>
public sealed class ScreenpackMenuNavigation
{
    private readonly ScreenpackMenuItem[] items;
    private readonly ScreenpackMenuMotion motion;
    private readonly int leadingSpacers;
    private readonly int visible;
    private double slideOffset;
    private bool snapOnNextStep = true;

    public int SelectedIndex { get; private set; }
    public ScreenpackMenuItem? SelectedItem => SelectedIndex >= 0 && !items[SelectedIndex].IsSpacer
        ? items[SelectedIndex] : null;
    public int CursorRow { get; private set; }
    public int VisibleItemCount => Math.Min(items.Length, visible);
    public int FirstVisibleIndex { get; private set; }
    public bool HasItemsAbove => items.Length > visible && SelectedIndex > CursorRow;
    public bool HasItemsBelow => items.Length > visible && SelectedIndex >= CursorRow
        && SelectedIndex + visible - CursorRow < items.Length;
    public double ScrollOffset { get; private set; }
    public double TargetScrollOffset { get; private set; }

    public ScreenpackMenuNavigation(ScreenpackMenu menu, ScreenpackMenuMotion motion)
        : this(menu, motion, null)
    { }

    public ScreenpackMenuNavigation(ScreenpackMenu menu, ScreenpackMenuMotion motion, ScreenpackMenuNavigation? previous)
    {
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(motion);
        if (!float.IsFinite(motion.RowSpacing) || !float.IsFinite(motion.TweenFactor))
            throw new ArgumentOutOfRangeException(nameof(motion), "Menu spacing and tween factor must be finite.");

        this.motion = motion;
        items = menu.Items.ToArray();
        leadingSpacers = items.TakeWhile(item => item.IsSpacer).Count();
        visible = motion.VisibleItems > 0 ? motion.VisibleItems : items.Length;
        SelectedIndex = items.Length == 0 ? -1 : 0;
        if (previous is null || SelectedIndex < 0) return;
        SelectedIndex = Math.Clamp(previous.SelectedIndex, 0, items.Length - 1);
        CursorRow = Math.Clamp(previous.CursorRow, 0, Math.Min(SelectedIndex, visible - 1));
        ScrollOffset = previous.ScrollOffset;
        snapOnNextStep = false;
    }

    public ScreenpackMenuStep Step(bool next = false, bool previous = false, int? forcedDirection = null)
    {
        if (items.Length == 0) return default;
        int before = SelectedIndex;
        int direction = forcedDirection ?? (next ? 1 : previous ? -1 : 0);

        if (direction == 1)
        {
            do
            {
                SelectedIndex++;
                if (CursorRow < visible - 1) CursorRow++;
            }
            while (SelectedIndex < items.Length && items[SelectedIndex].IsSpacer);
        }
        else if (direction == -1)
        {
            do
            {
                SelectedIndex--;
                if (CursorRow > leadingSpacers) CursorRow--;
            }
            while (SelectedIndex >= 0 && items[SelectedIndex].IsSpacer);
        }

        bool wrapped = true;
        if (SelectedIndex >= items.Length || (SelectedIndex == 0 && items[0].IsSpacer))
        {
            SelectedIndex = Math.Min(leadingSpacers, items.Length - 1);
            CursorRow = SelectedIndex;
        }
        else if (SelectedIndex < 0)
        {
            int last = items.Length - 1;
            while (last > 0 && items[last].IsSpacer) last--;
            SelectedIndex = last;
            CursorRow = Math.Min(last, visible - 1);
        }
        else
        {
            wrapped = false;
        }

        UpdateScroll(snapOnNextStep || (wrapped && motion.SnapOnWrap));
        snapOnNextStep = false;
        return new(before != SelectedIndex, wrapped, forcedDirection is null && direction != 0);
    }

    /// <summary>Focuses an actual row directly, keeping it visible. Input controls can use this for pointer focus.</summary>
    public bool TryFocus(int index)
    {
        if ((uint)index >= (uint)items.Length || items[index].IsSpacer) return false;
        if (index == SelectedIndex) return true;

        int first = FirstVisibleIndex;
        if (index < first)
            first = index;
        else if (index - first >= visible)
            first = index - visible + 1;

        SelectedIndex = index;
        CursorRow = index - first;
        UpdateScroll(snap: true);
        return true;
    }

    private void UpdateScroll(bool snap)
    {
        FirstVisibleIndex = Math.Clamp(SelectedIndex - CursorRow, 0, Math.Max(0, items.Length - visible));
        double target = FirstVisibleIndex * (double)motion.RowSpacing;
        if (target != TargetScrollOffset)
        {
            TargetScrollOffset = target;
            slideOffset = ScrollOffset - target;
        }

        if (snap || motion.TweenFactor <= 0)
            slideOffset = 0;
        else
        {
            slideOffset += -slideOffset * Math.Min(motion.TweenFactor, 1f);
            if (Math.Abs(slideOffset) < 1) slideOffset = 0;
        }

        ScrollOffset = TargetScrollOffset + slideOffset;
    }
}
