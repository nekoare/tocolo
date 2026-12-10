using System.Collections.Generic;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 配色を作る窓で、最近使った色・お気に入りの色を、末尾に足す・枠に入れる。
    /// 入れる色は不透明にする（配色の色は不透明で保存する。半透明のまま入れると見本と保存後の色が違って見える）
    /// </summary>
    internal static class PresetMakerColors
    {
        /// <summary>
        /// 末尾に足せるか。上限の数まであるとき、同じカラーコードの色がもうあるときは足せない
        /// （同じ色が 2 つあると保存のときに断られるので、足す時点で止める）
        /// </summary>
        internal static bool CanAppend(IReadOnlyList<Color> colors, Color color)
        {
            if (colors == null || colors.Count >= UserColorSets.MaxColors) return false;
            string hex = AvatarColors.Hex(color);
            foreach (var c in colors)
            {
                if (AvatarColors.Hex(c) == hex) return false;
            }
            return true;
        }

        /// <summary>末尾に固定なしで足す。足したら true</summary>
        internal static bool Append(List<Color> colors, List<bool> locked, Color color)
        {
            if (!CanAppend(colors, color)) return false;
            colors.Add(Opaque(color));
            locked.Add(false);
            return true;
        }

        /// <summary>
        /// index の枠の色を置き換える（固定はそのまま）。置き換えたら true。
        /// 同じ色がほかの枠にあっても断らない: 色の欄で選び直したときと同じく、保存のときに知らせる（並べ替えのつもりで一時的に重なることがある）
        /// </summary>
        internal static bool Replace(List<Color> colors, int index, Color color)
        {
            if (colors == null || index < 0 || index >= colors.Count) return false;
            colors[index] = Opaque(color);
            return true;
        }

        private static Color Opaque(Color color) => new Color(color.r, color.g, color.b, 1f);
    }
}
