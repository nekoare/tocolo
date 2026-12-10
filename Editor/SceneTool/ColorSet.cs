using System.Collections.Generic;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    internal enum ColorSetKind { Builtin, Favorites, User }

    /// <summary>
    /// 配色セット（画面では「プリセット」）。色の並びだけを持つ。
    /// 名前は持たない: 画面では色の帯で見分けるので、id は選んでいるセットと、当てた編集のもとのセットを覚えるのに使う。
    /// 作ったあとは変えない（描画の控えに参照のまま持てるように）
    /// </summary>
    internal sealed class ColorSet
    {
        internal readonly string id;
        internal readonly ColorSetKind kind;
        internal readonly IReadOnlyList<Color> colors;

        internal ColorSet(string id, ColorSetKind kind, IReadOnlyList<Color> colors)
        {
            this.id = id;
            this.kind = kind;
            this.colors = colors;
        }

        /// <summary>色を消せるか（用意したセットは変えられない）</summary>
        internal bool CanEdit => kind != ColorSetKind.Builtin;
    }
}
