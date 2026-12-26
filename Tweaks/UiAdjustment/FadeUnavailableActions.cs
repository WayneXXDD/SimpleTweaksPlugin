// Adapted from MidoriKami's Fade Unavailable Actions in SimpleTweaks and VanillaPlus
// (VanillaPlus 95bd310, AGPL-3.0). Updated 2026-12-26 for WayneSimpleTweaks.
using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Graphics;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Arrays.Common;
using FFXIVClientStructs.FFXIV.Component.GUI;
using SimpleTweaksPlugin.Events;
using SimpleTweaksPlugin.TweakSystem;
using SimpleTweaksPlugin.Utility;
using Action = Lumina.Excel.Sheets.Action;
using CraftAction = Lumina.Excel.Sheets.CraftAction;
using SlotType = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarUIIntermediate.SlotType;

namespace SimpleTweaksPlugin.Tweaks.UiAdjustment;

[TweakName("Fade Unavailable Actions")]
[TweakDescription("可各自設定技能淡化、超距標紅及原生 × 大小。請勿同時啟用其他插件的相同效果。")]
[TweakAuthor("MidoriKami")]
[TweakAutoConfig]
[TweakReleaseVersion("1.8.3.1")]
[TweakVersion(3)]
[Changelog("1.8.3.2", "Tweak now only applies to the icon image itself and not the entire button")]
[Changelog("1.8.3.2", "Add option to apply transparency to the slot frame of the icon")]
[Changelog("1.8.3.2", "Add option to apply to sync'd skills only")]
[Changelog("1.8.4.0", "Tweak now only applies to combat actions")]
[Changelog("1.8.4.0", "Properly resets hotbar state on unload/disable")]
[Changelog("1.9.2.0", "Added option to make skills that are out of range red")]
[Changelog("1.15.0.13", "Restored with independent fade and range controls, live preview and per-node cleanup.")]
[Changelog("1.15.0.14", "Added independent size, weight and color settings for the native out-of-range cross.")]
[Changelog("1.15.0.15", "Added a button to reset only the out-of-range cross color.")]
public unsafe partial class FadeUnavailableActions : UiAdjustments.SubTweak {
    public sealed class Config : TweakConfig {
        public bool FadeEnabled = true;
        [TweakConfigOption("淡化程度", IntMin = 0, IntMax = 90, ConditionalDisplay = true)]
        public int FadePercentage = 70;
        public bool ApplyToFrame = true;
        [TweakConfigOption("標紅程度", IntMin = 5, IntMax = 100, ConditionalDisplay = true)]
        public int ReddenPercentage = 50;
        public bool ReddenOutOfRange = true;
        public bool ApplyToSyncActions;
        public bool EnlargeRangeMark = true;
        [TweakConfigOption("超距提示大小", IntMin = 100, IntMax = 300, ConditionalDisplay = true)]
        public int RangeMarkSize = 150;
        public float RangeMarkThickness = 1.5f;
        private const uint DefaultRangeMarkColor = 0xFF4444FFu;
        public uint RangeMarkColor = DefaultRangeMarkColor;
        internal float MarkScale => Math.Clamp(RangeMarkSize, 100, 300) / 100f;
        internal int MarkWeight => RangeMarkThickness >= 2f ? 2 : RangeMarkThickness >= 1.5f ? 1 : 0;

        internal bool ResetRangeMarkColor() {
            if (RangeMarkColor == DefaultRangeMarkColor) return false;
            RangeMarkColor = DefaultRangeMarkColor;
            return true;
        }

        // Keep the command parser's range metadata. The nested UI provides the sliders.
        public bool ShouldShowFadePercentage() => false;
        public bool ShouldShowReddenPercentage() => false;
        public bool ShouldShowRangeMarkSize() => false;

        internal Tone Select(bool usable, bool aboveLevel, bool inRange) {
            var fade = FadeEnabled && (ApplyToSyncActions ? aboveLevel : !usable);
            var alpha = fade ? Intensity(Math.Clamp(FadePercentage, 0, 90)) : byte.MaxValue;
            var gb = ReddenOutOfRange && !inRange ? Intensity(Math.Clamp(ReddenPercentage, 5, 100)) : byte.MaxValue;
            return new Tone(alpha, ApplyToFrame ? alpha : byte.MaxValue, gb, usable, aboveLevel, inRange);
        }

        private static byte Intensity(int percent) => (byte)(255 * (100 - percent) / 100);
    }

    public Config? TweakConfig { get; private set; }
    internal readonly record struct Tone(byte Alpha, byte FrameAlpha, byte GreenBlue, bool Usable, bool AboveLevel, bool InRange);
    private readonly Dictionary<(SlotType Type, uint Id), int> levels = new();
    private readonly Dictionary<nint, BarState> painted = new();
    private bool reportedError;
    private bool reportedMarkError;

    // The base class binds this field before enabling the hook, and owns its disposal.
    [TweakHook(typeof(AddonActionBarBase), nameof(AddonActionBarBase.UpdateHotbarSlot), nameof(OnSlotUpdate))]
    private HookWrapper<AddonActionBarBase.Delegates.UpdateHotbarSlot> slotUpdate;

    private void OnSlotUpdate(AddonActionBarBase* bar, ActionBarSlot* slot, NumberArrayData* numbers,
        StringArrayData* strings, int numberIndex, int stringIndex) {
        try {
            if (!Unloading && TweakConfig is { } config && bar != null && slot != null)
                UpdateAppearance(bar, slot, ReadSlot(numbers, numberIndex), config);
        } catch (Exception ex) {
            if (!reportedError) {
                reportedError = true;
                SimpleLog.Error(ex, "Could not update Fade Unavailable Actions.");
            }
        }
        slotUpdate.Original(bar, slot, numbers, strings, numberIndex, stringIndex);
        // Only the game knows whether it chose the cross or a cost/count for this slot.
        try {
            if (!Unloading && TweakConfig is { } cfg && bar != null && slot != null)
                UpdateRangeMark(bar, slot, ReadSlot(numbers, numberIndex), cfg);
        } catch (Exception ex) {
            if (!reportedMarkError) {
                reportedMarkError = true;
                SimpleLog.Error(ex, "Could not update the hotbar range mark.");
            }
        }
    }

    internal static ActionBarSlotNumberArray* ReadSlot(NumberArrayData* numbers, int index) {
        var width = sizeof(ActionBarSlotNumberArray) / sizeof(int);
        if (numbers == null || numbers->IntArray == null || index < 0 ||
            numbers->Size < width || index > numbers->Size - width) return null;
        return (ActionBarSlotNumberArray*)(numbers->IntArray + index);
    }

    private void UpdateAppearance(AddonActionBarBase* bar, ActionBarSlot* slot, ActionBarSlotNumberArray* data, Config config) {
        var component = Component(slot);
        if (component == null) return;
        var key = (nint)bar;
        painted.TryGetValue(key, out var state);
        if (data == null || data->ActionId == 0 || data->Type is not (SlotType.Action or SlotType.CraftAction) ||
            (!config.FadeEnabled && !config.ReddenOutOfRange) || Service.Objects.LocalPlayer is not { } player) {
            state?.ClearSlot(component);
            return;
        }

        var identity = new SlotIdentity(data->Type, data->ActionId, data->IconId);
        if (player.IsCasting) {
            // Ignore temporary lockout flags, but never carry one action's tint to another page.
            state?.DuringCast(component, identity, config);
            return;
        }

        var above = config.FadeEnabled && config.ApplyToSyncActions &&
            AboveLevel(data->Type, data->ActionId, player.Level);
        var tone = config.Select(data->Executable && data->Executable2, above, data->InRange);
        if (tone.Alpha == 255 && tone.GreenBlue == 255) {
            state?.ClearSlot(component);
            return;
        }
        if (state == null) {
            state = new BarState(bar->NameString);
            painted.Add(key, state);
        }
        state.Apply(component, identity, tone);
    }

    private bool AboveLevel(SlotType type, uint id, int playerLevel) {
        if (playerLevel <= 0) return false;
        if (type == SlotType.Action) {
            var manager = ActionManager.Instance();
            if (manager == null) return false;
            id = manager->GetAdjustedActionId(id);
        }
        if (!levels.TryGetValue((type, id), out var level)) {
            if (type == SlotType.CraftAction) {
                level = Service.Data.GetExcelSheet<CraftAction>().TryGetRow(id, out var craft) ? craft.ClassJobLevel : 0;
            } else {
                level = Service.Data.GetExcelSheet<Action>().TryGetRow(id, out var action) && !action.IsRoleAction
                    ? action.ClassJobLevel : 0;
            }
            levels[(type, id)] = level;
        }
        return level > playerLevel;
    }

    private static AtkComponentIcon* Component(ActionBarSlot* slot) =>
        slot->Icon != null ? (AtkComponentIcon*)slot->Icon->Component : null;

    internal readonly record struct SlotIdentity(SlotType Type, uint Id, uint Icon);

    // Addresses are keys only. Restore using fresh live nodes, never cached pointers.
    internal sealed partial class BarState(string name) {
        internal readonly string Name = name;
        private readonly Dictionary<nint, Paint> nodes = new(32);
        private readonly record struct Paint(SlotIdentity Slot, Tone Tone, ByteColor Before, ByteColor After);

        internal void DuringCast(AtkComponentIcon* icon, SlotIdentity slot, Config config) {
            if (nodes.Count == 0) return;
            if (icon->IconImage == null || !nodes.TryGetValue((nint)icon->IconImage, out var last) || last.Slot != slot) {
                ClearSlot(icon);
                return;
            }
            var old = last.Tone;
            var tone = config.Select(old.Usable, old.AboveLevel, old.InRange);
            if (tone != old) Apply(icon, slot, tone);
        }

        internal void ClearSlot(AtkComponentIcon* icon) {
            if (nodes.Count == 0) return;
            Restore((AtkResNode*)icon->IconImage);
            Restore(icon->Frame);
        }

        internal void Apply(AtkComponentIcon* icon, SlotIdentity slot, Tone tone) {
            ColorNode((AtkResNode*)icon->IconImage, slot, tone, tone.Alpha, tone.GreenBlue);
            ColorNode(icon->Frame, slot, tone, tone.FrameAlpha, 255);
        }

        private void Restore(AtkResNode* node) {
            if (node == null || !nodes.Remove((nint)node, out var paint)) return;
            RestoreChannels(ref node->Color, paint);
        }

        private static void RestoreChannels(ref ByteColor current, Paint paint) {
            if (current.A == paint.After.A) current.A = paint.Before.A;
            if (current.G == paint.After.G) current.G = paint.Before.G;
            if (current.B == paint.After.B) current.B = paint.Before.B;
        }

        private void ColorNode(AtkResNode* node, SlotIdentity slot, Tone tone, byte alpha, byte gb) {
            if (node == null) return;
            if (alpha == 255 && gb == 255) {
                Restore(node);
                return;
            }
            var key = (nint)node;
            var before = node->Color;
            if (nodes.TryGetValue(key, out var old)) {
                if (old.Slot == slot && old.Tone == tone && old.After.RGBA == before.RGBA) return;
                RestoreChannels(ref before, old);
            }
            var next = before;
            next.A = (byte)(before.A * alpha / 255);
            next.G = (byte)(before.G * gb / 255);
            next.B = (byte)(before.B * gb / 255);
            nodes[key] = new Paint(slot, tone, before, next);
            if (node->Color.RGBA != next.RGBA) node->Color = next;
        }
    }

    [AddonFinalize("_ActionBar", "_ActionBar01", "_ActionBar02", "_ActionBar03", "_ActionBar04",
        "_ActionBar05", "_ActionBar06", "_ActionBar07", "_ActionBar08", "_ActionBar09",
        "_ActionCross", "_ActionDoubleCrossL", "_ActionDoubleCrossR", "_ActionBarEx")]
    private void OnBarFinalize(AtkUnitBase* addon) => painted.Remove((nint)addon);

    private void RestoreBars(bool marksOnly) {
        foreach (var (address, state) in painted) {
            if (marksOnly && !state.HasMarks) continue;
            var bar = Common.GetUnitBase<AddonActionBarBase>(state.Name);
            if (bar == null || (nint)bar != address || bar->ActionBarSlotVector.First == null) continue;
            foreach (var slot in bar->ActionBarSlotVector) {
                var copy = slot;
                var icon = Component(&copy);
                if (icon == null) continue;
                if (!marksOnly) state.ClearSlot(icon);
                state.ClearMark(icon);
            }
        }
    }

    protected override void Disable() {
        RestoreBars(false);
        painted.Clear();
        levels.Clear();
        reportedError = false;
        reportedMarkError = false;
    }
}
