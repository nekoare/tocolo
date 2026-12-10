using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Colors;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 色をまとめて書き換えるときに、陰影の暗さを「自動の値の差」だけずらす計算。
    /// 0〜1 に切り詰める前の値を覚えておく。覚えずに今の値から毎回計算すると、切り詰めが入った所で
    /// 色を行って戻しただけなのに陰影の暗さが元に戻らない（まとめて変えるで色を行って戻すと陰影がずれていく）。
    /// 覚えるのはエディタのメモリだけ。保存データに持たせると、手で陰影の暗さを変えたときに合わせ直す処理が要る
    /// </summary>
    internal sealed class DarkEndCarry
    {
        internal static readonly DarkEndCarry Shared = new DarkEndCarry();

        private struct Record
        {
            internal string hex;
            internal float written;
            internal float raw;
        }

        private readonly Dictionary<(string editId, bool color2), Record> _records = new Dictionary<(string, bool), Record>();

        /// <summary>
        /// before から after へ色を変えるときの、新しい陰影の暗さ（0〜1）。current は今の値。
        /// 前にここで書いた色と値のままなら、切り詰める前の値から計算する。
        /// あいだに色か陰影の暗さが変わっていたら（手での変更・取り消しなど）、今の値から計算する
        /// </summary>
        internal float Shift(string editId, bool color2, float current, Color before, Color after)
        {
            var key = (editId ?? "", color2);
            float from = current;
            if (_records.TryGetValue(key, out var record)
                && record.hex == AvatarColors.Hex(before)
                && Mathf.Approximately(record.written, current))
            {
                from = record.raw;
            }
            float raw = from + DarkEndAutoAdjust.Compute(after) - DarkEndAutoAdjust.Compute(before);
            float written = Mathf.Clamp01(raw);
            _records[key] = new Record { hex = AvatarColors.Hex(after), written = written, raw = raw };
            return written;
        }
    }
}
