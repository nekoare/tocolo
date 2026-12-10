using System.Collections.Generic;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 用意したセット（ツールに入っている配色）。並びは選ぶ窓に出す順。
    /// 1 組の色は「広い面 → 次に広い面 → 小物 → 差し色」の順に並べる（選ぶ窓で先頭の色を広く描くため。当てるときの割り当ては明るさの順で、並び順は使わない）。
    /// 色を足す・直すときの決まり: 土台になる色（無彩色に近い色か暗い色）を 1 つ入れる／明るい色と暗い色の両方を入れる／
    /// 強い色は 2 つまでで、広い面の 2 色を両方強い色にしない／真っ白と真っ黒は使わない（塗ったときに陰影が見えなくなる）
    /// </summary>
    internal static class BuiltinColorSets
    {
        private static readonly List<ColorSet> s_all = new List<ColorSet>
        {
            Set("ichigomilk", "F4C6CF", "FAF0E8", "7A5246", "D9475C"),
            Set("sakuramochi", "F3CFDA", "F7F3EE", "8FA77E", "7A3E48"),
            Set("ribbon", "F2BFCB", "F6F2F2", "2A2628", "D46A8C"),
            Set("cottoncandy", "CDBDF0", "F5F1FA", "4F4476", "9FE0D0"),
            Set("chocomint", "A9DCC9", "4E342E", "F3E9D8", "C8414B"),
            Set("blackcat", "232024", "E58FB0", "F1EDEE", "B0305C"),
            Set("glass", "2E3036", "D4D6D8", "F4F4F2", "3657A8"),
            Set("harbor", "26334F", "F3F0EA", "C19A6B", "B8323A"),
            Set("rose", "1F1B1E", "6E1F2E", "B9B6B8", "C2283B"),
            Set("snow", "EDF2F6", "B5C7D8", "6C86A1", "2D3B4F"),

            Set("cafe", "6B4A35", "C6A07C", "EFE3D0", "2F4858"),
            Set("linen", "EDE4D3", "C9B79C", "6F5E4B", "B8674A"),
            Set("moss", "34483A", "6E7B4F", "E6DDC6", "C9A13B"),
            Set("denim", "3B5378", "8FA9C4", "F2EFE9", "9A6A45"),
            Set("milktea", "D8C0A5", "F6F0E7", "6A4B3F", "D8A0A0"),
            Set("matcha", "8A9A5B", "EFE6D0", "6B2D3A", "E8B4BC"),
            Set("torii", "F4F1EC", "C73E2E", "26211F", "3F5B45"),
            Set("indigo", "26405E", "6FA8B5", "EFEDE6", "D9782F"),
            Set("library", "5E2230", "EADFCC", "3B2A26", "B8924A"),
            Set("soiree", "3A2A52", "A893C8", "EDE6DA", "C4A24E"),

            Set("neon", "221A36", "3A3550", "FF4F8B", "2ED9E0"),
            Set("lemonade", "F7DE6A", "F8F4E3", "2F4A6B", "F08475"),
            Set("ramune", "8FD3E8", "EEF5F8", "2C4C7C", "F4D35E"),
            Set("underpass", "2B2D31", "8C9096", "EFEFEC", "F2792B"),
            Set("toybox", "F5F3EE", "2B4C86", "D9403A", "F2C230"),
            Set("sunset", "26335A", "7B4B7A", "EE7B62", "F4B860"),
            Set("autumn", "5A3524", "EBDDC3", "4B5B3C", "C8492B"),
            Set("cove", "BFE1DE", "F2EADA", "2C6E86", "F08A7B"),
            Set("dusk", "1D2A4A", "4A5F8E", "A9BBDD", "F0C49A"),
            Set("wisteria", "B9A2D8", "EDE7F3", "6E5BA0", "5E7F5A"),
        };

        /// <summary>選ぶ窓に並べる順</summary>
        internal static IReadOnlyList<ColorSet> All => s_all;

        /// <summary>最初に選ばれているセット</summary>
        internal static ColorSet Default => s_all[0];

        /// <summary>id のセット。無ければ null</summary>
        internal static ColorSet Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var set in s_all)
            {
                if (set.id == id) return set;
            }
            return null;
        }

        private static ColorSet Set(string name, params string[] hexes)
        {
            var colors = new List<Color>(hexes.Length);
            foreach (var hex in hexes)
            {
                // 表の書き間違いは黙って色を落とさず、読み込みの時点で分かるようにする
                if (!ColorUtility.TryParseHtmlString("#" + hex, out var color))
                    throw new System.ArgumentException("用意したセットの色が読めません: " + name + " " + hex);
                colors.Add(new Color(color.r, color.g, color.b, 1f));
            }
            return new ColorSet("builtin." + name, ColorSetKind.Builtin, colors);
        }
    }
}
