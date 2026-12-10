using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>アバターの色（同じ 16 進の枠）をまとめて別の色へ変える</summary>
    internal static class ColorSwap
    {
        internal const string BulkUndoName = "Tocolo: 色をまとめて変更";

        /// <summary>
        /// 16 進が fromHex の枠を、色 1・色 2・途中の色のどこにあっても to に変える（取り消しは 1 回）。変えたら true。
        /// その色の枠が無い・同じ色へ変えるときは何もせず false（取り消しも積まない）
        /// </summary>
        internal static bool ReplaceColor(ClickRecolor component, string fromHex, Color to, DarkEndCarry carry)
        {
            if (component == null || string.IsNullOrEmpty(fromHex) || AvatarColors.Hex(to) == fromHex) return false;
            var slots = ColorSlots.Collect(component).Where(s => AvatarColors.Hex(s.color) == fromHex).ToList();
            if (slots.Count == 0) return false;

            Undo.RecordObject(component, BulkUndoName);
            foreach (var slot in slots) ColorSlots.Write(component, slot, to, carry);
            EditorUtility.SetDirty(component);
            return true;
        }
    }
}
