using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// アバターで今使っている色。編集データから毎回求める。
    /// 保存しておく作りにしないのは、取り消し・やり直しや編集の削除のたびに合わせ直す処理が要るため
    /// </summary>
    internal static class AvatarColors
    {
        /// <summary>バーに並べる数の上限（Collect は切らない。あふれた数を出すのは描く側）</summary>
        internal const int MaxShown = 12;

        internal readonly struct Entry
        {
            /// <summary>最初に出てきた枠の色（アルファは 1）</summary>
            internal readonly Color color;
            /// <summary>この色を使っている色の枠の数（連結 1 つは 1 か所と数える）</summary>
            internal readonly int slotCount;

            internal Entry(Color color, int slotCount)
            {
                this.color = color;
                this.slotCount = slotCount;
            }
        }

        /// <summary>
        /// areaOfHead（先頭の編集 → 広さ）を渡すと広い順、渡さなければ編集一覧で最初に出てきた順に並べる。
        /// どの枠を拾うかは ColorSlots.Collect と同じ
        /// </summary>
        internal static List<Entry> Collect(ClickRecolor component, Func<RecolorEdit, float?> areaOfHead = null) =>
            ColorSlots.GroupByHex(component, areaOfHead).Select(g => new Entry(g.color, g.slots.Count)).ToList();

        /// <summary>"RRGGBB"（sRGB を 8bit に丸める。アルファは見ない）。同じ色かどうかはこの文字列で比べる</summary>
        internal static string Hex(Color color) => ColorUtility.ToHtmlStringRGB(color);
    }
}
