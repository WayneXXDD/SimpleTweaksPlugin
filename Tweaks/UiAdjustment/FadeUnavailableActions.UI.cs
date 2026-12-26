using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Action = Lumina.Excel.Sheets.Action;

namespace SimpleTweaksPlugin.Tweaks.UiAdjustment;

public unsafe partial class FadeUnavailableActions {
    protected void DrawConfig(ref bool changed) {
        if (TweakConfig is not { } cfg) return;
        var width = Math.Min(150f * ImGui.GetIO().FontGlobalScale, ImGui.GetContentRegionAvail().X * 0.5f);
        changed |= ImGui.Checkbox("淡化無法使用的技能", ref cfg.FadeEnabled);
        if (cfg.FadeEnabled) {
            ImGui.Indent();
            ImGui.SetNextItemWidth(width);
            changed |= ImGui.SliderInt("淡化程度", ref cfg.FadePercentage, 0, 90, "%d%%", ImGuiSliderFlags.AlwaysClamp);
            changed |= ImGui.Checkbox("外框一起淡化", ref cfg.ApplyToFrame);
            changed |= ImGui.Checkbox("只淡化等級不足的技能（不含職能技）", ref cfg.ApplyToSyncActions);
            ImGui.Unindent();
        }
        changed |= ImGui.Checkbox("超出射程時標紅", ref cfg.ReddenOutOfRange);
        if (cfg.ReddenOutOfRange) {
            ImGui.Indent();
            ImGui.SetNextItemWidth(width);
            changed |= ImGui.SliderInt("標紅程度", ref cfg.ReddenPercentage, 5, 100, "%d%%", ImGuiSliderFlags.AlwaysClamp);
            ImGui.Unindent();
        }
        if (ImGui.Checkbox("放大原生超距提示 ×", ref cfg.EnlargeRangeMark)) {
            changed = true;
            if (!cfg.EnlargeRangeMark) RestoreBars(true);
        }
        if (cfg.EnlargeRangeMark) {
            ImGui.Indent();
            ImGui.SetNextItemWidth(width);
            changed |= ImGui.SliderInt("× 大小", ref cfg.RangeMarkSize, 100, 300, "%d%%", ImGuiSliderFlags.AlwaysClamp);
            var weight = cfg.MarkWeight;
            ImGui.SetNextItemWidth(width);
            if (ImGui.SliderInt("× 粗細", ref weight, 0, 2, weight switch { 0 => "原生", 1 => "粗體", _ => "粗體＋描邊" },
                ImGuiSliderFlags.NoInput | ImGuiSliderFlags.AlwaysClamp)) {
                cfg.RangeMarkThickness = 1f + weight * .5f;
                changed = true;
            }
            var tint = ImGui.ColorConvertU32ToFloat4(cfg.RangeMarkColor);
            var rgb = new Vector3(tint.X, tint.Y, tint.Z);
            if (ImGui.ColorEdit3("× 顏色", ref rgb, ImGuiColorEditFlags.NoInputs)) {
                cfg.RangeMarkColor = ImGui.ColorConvertFloat4ToU32(new Vector4(rgb, 1));
                changed = true;
            }
            const string reset = "還原預設色";
            var style = ImGui.GetStyle();
            var buttonWidth = ImGui.CalcTextSize(reset).X + 2 * style.FramePadding.X;
            if (ImGui.GetContentRegionAvail().X >= ImGui.GetItemRectSize().X + style.ItemSpacing.X + buttonWidth)
                ImGui.SameLine();
            if (ImGui.Button(reset)) changed |= cfg.ResetRangeMarkColor();
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("只將 × 顏色還原為 #FF4444，保留大小與粗細。");
            ImGui.Unindent();
        }
        DrawPreview(cfg);
    }

    private static void DrawPreview(Config cfg) {
        if (!Service.Data.GetExcelSheet<Action>().TryGetRow(9, out var sample)) return;
        var image = Service.TextureProvider.GetFromGameIcon(new GameIconLookup(sample.Icon)).GetWrapOrDefault();
        if (image == null) return;

        var origin = ImGui.GetCursorScreenPos();
        var unit = ImGui.GetTextLineHeight();
        var width = Math.Min(22 * unit, ImGui.GetContentRegionAvail().X);
        if (width < 5 * unit) return;
        var columns = width >= 19 * unit ? 4 : width >= 10 * unit ? 2 : 1;
        var size = new Vector2(width, (4 / columns * 4.5f + .4f) * unit);
        ImGui.Dummy(size);
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(origin, origin + size, 0xB51A1512, 5);
        draw.AddRect(origin, origin + size, 0x80746655, 5);
        var iconSize = new Vector2(2.65f * unit);
        for (var i = 0; i < 4; i++) {
            var label = i switch { 0 => "一般", 1 => "暫不可用", 2 => "等級不足", _ => "超出射程" };
            var tone = cfg.Select(i is 0 or 3, i == 2, i != 3);
            var x = origin.X + (i % columns + .5f) * width / columns;
            var y = origin.Y + (.4f + i / columns * 4.5f) * unit;
            var pos = new Vector2(x - iconSize.X / 2, y);
            var tint = (uint)tone.Alpha << 24 | (uint)tone.GreenBlue * 0x10100u | 0xFFu;
            draw.AddRectFilled(pos, pos + iconSize, 0xFF443A30, 4);
            draw.AddImage(image.Handle, pos, pos + iconSize, Vector2.Zero, Vector2.One, tint);
            draw.AddRect(pos, pos + iconSize, (uint)tone.FrameAlpha << 24 | 0x0091C4E9, 4);
            if (i == 3) {
                var scale = cfg.EnlargeRangeMark ? cfg.MarkScale : 1f;
                var color = cfg.EnlargeRangeMark ? cfg.RangeMarkColor | 0xFF000000u : 0xFF3535CDu;
                var weight = cfg.EnlargeRangeMark ? cfg.MarkWeight : 0;
                var side = iconSize.X * .15f * scale;
                var stroke = Math.Max(1f, side * (.13f + .055f * weight));
                var start = pos + new Vector2(iconSize.X * .07f, iconSize.Y * .96f);
                var end = start + new Vector2(side, -side);
                var a = new Vector2(start.X, end.Y);
                var b = new Vector2(end.X, start.Y);
                draw.AddLine(start, end, 0xD0000000, stroke + 1.6f);
                draw.AddLine(a, b, 0xD0000000, stroke + 1.6f);
                draw.AddLine(start, end, color, stroke);
                draw.AddLine(a, b, color, stroke);
            }
            draw.AddText(new Vector2(x - ImGui.CalcTextSize(label).X / 2, y + 2.9f * unit), 0xFFEFF1F4, label);
        }
    }
}
