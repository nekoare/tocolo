using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    internal enum ColorSlotKind { Color1, Mid, Color2 }

    /// <summary>色の枠 1 つ（どの編集の、色 1・途中の色・色 2 のどれか）。連結は先頭の編集で指す</summary>
    internal readonly struct ColorSlot
    {
        internal readonly RecolorEdit head;
        internal readonly ColorSlotKind kind;
        /// <summary>途中の色なら gradientMidStops の番号（位置の順ではない）。それ以外は -1</summary>
        internal readonly int midIndex;
        /// <summary>今入っている色（アルファは 1）</summary>
        internal readonly Color color;

        internal ColorSlot(RecolorEdit head, ColorSlotKind kind, int midIndex, Color color)
        {
            this.head = head;
            this.kind = kind;
            this.midIndex = midIndex;
            this.color = color;
        }
    }

    /// <summary>同じ 16 進の色の枠をまとめたもの</summary>
    internal readonly struct ColorSlotGroup
    {
        internal readonly string hex;
        /// <summary>最初に出てきた枠の色（アルファは 1）</summary>
        internal readonly Color color;
        internal readonly IReadOnlyList<ColorSlot> slots;
        /// <summary>この色が塗っている広さ。広さを渡さなかったときと、測れていない編集の分は 0</summary>
        internal readonly float area;

        internal ColorSlotGroup(string hex, Color color, IReadOnlyList<ColorSlot> slots, float area)
        {
            this.hex = hex;
            this.color = color;
            this.slots = slots;
            this.area = area;
        }
    }

    /// <summary>
    /// アバターの色の枠の並びと書き込み。バーの色見本・まとめて変える・広さの計測が同じ枠を見るように、ここ 1 か所で並べる
    /// （別々に並べると、色見本に出ているのに入れ替わらない枠ができる）
    /// </summary>
    internal static class ColorSlots
    {
        /// <summary>
        /// 編集一覧の順。1 つの編集の中は 色 1 → 途中の色（位置の順）→ 色 2。
        /// 無効・色を決めていない・お手本に合わせる編集は拾わない。連結は先頭のメンバーだけを見る
        /// （色を決めていない枠はメンバーごとに違う元の色が入っているので、全員を見ると決めていない色が並ぶ）
        /// </summary>
        internal static List<ColorSlot> Collect(ClickRecolor component)
        {
            var result = new List<ColorSlot>();
            if (component == null || component.edits == null) return result;
            foreach (var edit in component.edits)
            {
                if (edit == null || !edit.enabled || !edit.hasTarget || edit.matchEnabled) continue;
                if (!EditGroups.IsHead(component, edit)) continue;
                string seedHex = AvatarColors.Hex(edit.seedColor);
                foreach (var slot in SlotsOf(edit))
                {
                    // 元の色のままの枠は、色を決めていない枠
                    if (AvatarColors.Hex(slot.color) != seedHex) result.Add(slot);
                }
            }
            return result;
        }

        private static IEnumerable<ColorSlot> SlotsOf(RecolorEdit edit)
        {
            yield return new ColorSlot(edit, ColorSlotKind.Color1, -1, Opaque(edit.targetColor));
            if (!edit.gradientEnabled) yield break;
            if (edit.gradientMidStops != null)
            {
                // OrderBy は同じ位置の並びを保つ（List.Sort は保たない）
                var ordered = edit.gradientMidStops.Select((stop, index) => (stop, index)).OrderBy(s => s.stop.position);
                foreach (var (stop, index) in ordered) yield return new ColorSlot(edit, ColorSlotKind.Mid, index, Opaque(stop.color));
            }
            yield return new ColorSlot(edit, ColorSlotKind.Color2, -1, Opaque(edit.gradientColor));
        }

        /// <summary>
        /// 同じ 16 進の枠をまとめる。areaOfHead（先頭の編集 → 広さ。測れていなければ null）を渡すと広い順、
        /// 渡さなければ最初に出てきた順。同じ広さは最初に出てきた順のまま。
        /// 編集の広さは、その編集の並んでいる枠の数で等分する（グラデーションのどの色がどれだけ塗っているかは測らない）
        /// </summary>
        internal static List<ColorSlotGroup> GroupByHex(ClickRecolor component, Func<RecolorEdit, float?> areaOfHead = null)
        {
            var slots = Collect(component);
            var slotCountByHead = new Dictionary<RecolorEdit, int>();
            foreach (var slot in slots)
            {
                slotCountByHead.TryGetValue(slot.head, out int count);
                slotCountByHead[slot.head] = count + 1;
            }
            var areaByHead = new Dictionary<RecolorEdit, float>();

            var order = new List<string>();
            var slotsByHex = new Dictionary<string, List<ColorSlot>>();
            var areaByHex = new Dictionary<string, float>();
            foreach (var slot in slots)
            {
                string hex = AvatarColors.Hex(slot.color);
                if (!slotsByHex.TryGetValue(hex, out var list))
                {
                    list = new List<ColorSlot>();
                    slotsByHex[hex] = list;
                    areaByHex[hex] = 0f;
                    order.Add(hex);
                }
                list.Add(slot);
                if (areaOfHead == null) continue;
                if (!areaByHead.TryGetValue(slot.head, out float headArea))
                {
                    headArea = areaOfHead(slot.head) ?? 0f;
                    areaByHead[slot.head] = headArea;
                }
                areaByHex[hex] += headArea / slotCountByHead[slot.head];
            }

            var groups = order.Select(hex => new ColorSlotGroup(hex, slotsByHex[hex][0].color, slotsByHex[hex], areaByHex[hex]));
            // OrderByDescending は同じ広さの並びを保つ
            return (areaOfHead == null ? groups : groups.OrderByDescending(g => g.area)).ToList();
        }

        /// <summary>
        /// 枠に色を書く（連結なら全メンバーの同じ枠へ）。色 1・色 2 は陰影の暗さも自動の値の差だけずらす。
        /// 途中の色は位置を変えず、その番号を持たないメンバーは飛ばす。
        /// Undo.RecordObject と EditorUtility.SetDirty は呼び出し側の責任（1 操作で 1 回にまとめるため）
        /// </summary>
        internal static void Write(ClickRecolor component, ColorSlot slot, Color color, DarkEndCarry carry)
        {
            if (slot.head == null) return;
            color = Opaque(color);
            foreach (var member in EditGroups.Members(component, slot.head))
            {
                switch (slot.kind)
                {
                    case ColorSlotKind.Color1:
                        member.darkEndRatio = carry.Shift(member.id, false, member.darkEndRatio, member.targetColor, color);
                        member.targetColor = color;
                        break;
                    case ColorSlotKind.Color2:
                        member.gradientDarkEndRatio = carry.Shift(member.id, true, member.gradientDarkEndRatio, member.gradientColor, color);
                        member.gradientColor = color;
                        break;
                    default:
                        var stops = member.gradientMidStops;
                        if (stops == null || slot.midIndex < 0 || slot.midIndex >= stops.Count) break;
                        var stop = stops[slot.midIndex];
                        stop.color = color;
                        stops[slot.midIndex] = stop;
                        break;
                }
            }
        }

        private static Color Opaque(Color color) => new Color(color.r, color.g, color.b, 1f);
    }
}
