using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>色の 16 進の書き方（同じ色かどうかを比べる鍵）</summary>
    internal static class AvatarColors
    {
        /// <summary>"RRGGBB"（sRGB を 8bit に丸める。アルファは見ない）。同じ色かどうかはこの文字列で比べる</summary>
        internal static string Hex(Color color) => ColorUtility.ToHtmlStringRGB(color);
    }
}
