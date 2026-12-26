using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Arrays.Common;
using FFXIVClientStructs.FFXIV.Component.GUI;
using SlotType = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarUIIntermediate.SlotType;

namespace SimpleTweaksPlugin.Tweaks.UiAdjustment;

public unsafe partial class FadeUnavailableActions {
    private void UpdateRangeMark(AddonActionBarBase* bar, ActionBarSlot* slot, ActionBarSlotNumberArray* data, Config cfg) {
        var wanted = cfg.EnlargeRangeMark && data != null && data->Type == SlotType.Action &&
                     data->ActionId != 0 && !data->InRange;
        var key = (nint)bar;
        painted.TryGetValue(key, out var state);
        if (!wanted && state is not { HasMarks: true }) return;

        var icon = Component(slot);
        if (icon == null) return;
        if (!wanted) {
            state?.ClearMark(icon);
            return;
        }
        var label = ResourceLabel(icon);
        if (label == null) return;
        if (label == slot->ControlHintTextNode || !IsRangeCross(label)) {
            state?.ClearMark(icon, label);
            return;
        }
        if (state == null) {
            state = new BarState(bar->NameString);
            painted.Add(key, state);
        }
        state.ApplyMark(icon, label, cfg);
    }

    // In ActionBar and ActionCross the fourth component link is the bottom-left
    // cost label. The next link is the stack count. Do not infer one from the other.
    private static AtkTextNode* ResourceLabel(AtkComponentIcon* icon) {
        var uld = &icon->UldManager;
        if (uld->ComponentData == null || uld->NodeList == null) return null;
        var links = ((AtkUldComponentDataIcon*)uld->ComponentData)->Nodes;
        var cost = links[3];
        if (cost == 0 || cost == links[4]) return null;
        for (var i = 0; i < uld->NodeListCount; i++) {
            var node = uld->NodeList[i];
            if (node != null && node->NodeId == cost && node->Type == NodeType.Text)
                return (AtkTextNode*)node;
        }
        return null;
    }

    private static bool IsRangeCross(AtkTextNode* node) {
        if ((node->NodeFlags & NodeFlags.Visible) == 0 || node->NodeText.BufUsed is < 2 or > 4 ||
            (byte*)node->NodeText.StringPtr == null) return false;
        var s = node->NodeText.AsSpan();
        return s.SequenceEqual("×"u8) || s.SequenceEqual("X"u8) || s.SequenceEqual("x"u8) ||
               s.SequenceEqual("✕"u8) || s.SequenceEqual("✖"u8) || s.SequenceEqual("\uE04C"u8);
    }

    internal sealed partial class BarState {
        private Dictionary<nint, MarkChange>? marks;
        internal bool HasMarks => marks is { Count: > 0 };

        private readonly record struct MarkChange(nint Label, MarkStyle Before, MarkStyle After);

        internal void ApplyMark(AtkComponentIcon* icon, AtkTextNode* label, Config cfg) {
            marks ??= new(12);
            var key = (nint)icon;
            var current = MarkStyle.Read(label);
            var before = current;
            if (marks.TryGetValue(key, out var old) && old.Label == (nint)label)
                before = current.Without(old);
            var after = before.Enlarge(label, cfg);
            var change = new MarkChange((nint)label, before, after);
            if (old != change) marks[key] = change;
            if (after != current) after.Write(label);
        }

        internal void ClearMark(AtkComponentIcon* icon, AtkTextNode* live = null) {
            if (marks == null || !marks.TryGetValue((nint)icon, out var old)) return;
            if (live == null) live = ResourceLabel(icon);
            // A temporarily detached label can return with our transform still on it.
            // Keep only the snapshot while absent. Never access the old address.
            if (live == null) return;
            marks.Remove((nint)icon);
            if (old.Label != (nint)live) return;
            var current = MarkStyle.Read(live);
            var restored = current.Without(old);
            if (current != restored) restored.Write(live);
        }

        private readonly record struct MarkStyle(float X, float Y, float ScaleX, float ScaleY, uint Text, uint Edge, TextFlags Flags) {
            private const uint Rgb = 0x00FFFFFF;
            private const TextFlags Weight = TextFlags.Bold | TextFlags.Edge;

            internal static MarkStyle Read(AtkTextNode* n) =>
                new(n->X, n->Y, n->ScaleX, n->ScaleY, n->TextColor.RGBA & Rgb, n->EdgeColor.RGBA & Rgb, n->TextFlags & Weight);

            internal MarkStyle Enlarge(AtkTextNode* n, Config cfg) {
                // Anchor the bottom left of the glyph, not the center of the 48-wide text field.
                var sx = ScaleX * cfg.MarkScale;
                var sy = ScaleY * cfg.MarkScale;
                var x = X + (sx - ScaleX) * n->OriginX;
                var y = Y + (ScaleY - sy) * (n->Height - n->OriginY);
                var weight = cfg.MarkWeight;
                var color = cfg.RangeMarkColor & Rgb;
                var flags = weight switch { 2 => Weight, 1 => Flags | TextFlags.Bold, _ => Flags };
                return new(x, y, sx, sy, color, weight == 2 ? color : Edge, flags);
            }

            // The game may have already replaced some fields (for example the MP
            // color) by the time the hook returns. Only undo our own changes.
            internal MarkStyle Without(MarkChange change) {
                var b = change.Before;
                var a = change.After;
                var restore = (a.Flags ^ b.Flags) & ~(Flags ^ a.Flags);
                return new(X == a.X ? b.X : X, Y == a.Y ? b.Y : Y,
                    ScaleX == a.ScaleX ? b.ScaleX : ScaleX, ScaleY == a.ScaleY ? b.ScaleY : ScaleY,
                    Text == a.Text ? b.Text : Text, Edge == a.Edge ? b.Edge : Edge, Flags ^ restore);
            }

            internal void Write(AtkTextNode* n) {
                n->X = X;
                n->Y = Y;
                n->ScaleX = ScaleX;
                n->ScaleY = ScaleY;
                n->TextColor.RGBA = (n->TextColor.RGBA & ~Rgb) | Text;
                n->EdgeColor.RGBA = (n->EdgeColor.RGBA & ~Rgb) | Edge;
                n->TextFlags = (n->TextFlags & ~Weight) | Flags;
                n->IsDirty = true;
            }
        }
    }
}
