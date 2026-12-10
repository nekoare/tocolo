using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 色バーが Scene の幅に収まらないときに、色見本をいくつ出すかを決める。
    /// プリセットの色見本は減らさない（選んだセットの色が全部見えないと使えない）ので、ここでは数えない
    /// </summary>
    internal static class ColorBarLayout
    {
        internal const int MinRecent = 4;
        internal const int MinAvatar = 4;

        internal readonly struct Counts
        {
            internal readonly int avatar;
            internal readonly int recent;

            internal Counts(int avatar, int recent)
            {
                this.avatar = avatar;
                this.recent = recent;
            }
        }

        /// <summary>
        /// 色見本の枠の数で数える。available はアバターの色と最近使った色に使える枠の数。
        /// 足りなければ最近使った色を先に減らす（古い履歴が見えなくなるだけで済む。アバターの色は一覧なので、欠けると探している色が無いように見える）。
        /// 下限まで減らしても足りないときは下限の数を返す（はみ出すのは許す。0 にすると区画ごと使えなくなる）
        /// </summary>
        internal static Counts Fit(int available, int avatar, int recent)
        {
            int over = avatar + recent - available;
            if (over <= 0) return new Counts(avatar, recent);

            int cutRecent = Mathf.Min(over, Mathf.Max(0, recent - MinRecent));
            over -= cutRecent;
            int cutAvatar = Mathf.Min(over, Mathf.Max(0, avatar - MinAvatar));
            return new Counts(avatar - cutAvatar, recent - cutRecent);
        }

        /// <summary>Scene ビューが低いときに出す、最近使った色の数の上限</summary>
        internal const int SmallViewRecent = 8;

        /// <summary>
        /// 最近使った色を出す数の上限。Scene ビューが低い（オーバーレイを小さく出すのと同じ条件）ときは SmallViewRecent まで、
        /// そうでなければ履歴の上限まで。低い画面では縮めても色バーが Scene を広く覆うので、古い履歴から見せないようにする。
        /// 幅で決めないのは、広い画面でもアバターの色が多いと色バーが長くなり、そのときまで履歴が減ってしまうため
        /// </summary>
        internal static int RecentLimit(float viewHeight)
        {
            bool known = !float.IsNaN(viewHeight) && viewHeight > 0f;
            return known && viewHeight < OverlayScaler.AutoScaleViewHeight ? SmallViewRecent : RecentColors.Capacity;
        }

        /// <summary>幅を測れないときの枠の数（いくらでも入る扱い）。int の端の値にしない: 足し引きで桁あふれして、足りないのに収まると判定される</summary>
        internal const int Unlimited = 1000;

        /// <summary>幅 freeWidth に入る色見本の枠の数（0 〜 Unlimited）。無限大・NaN は測れなかったものとして Unlimited</summary>
        internal static int SlotsIn(float freeWidth, float swatchWidth, float gap)
        {
            if (float.IsNaN(freeWidth) || float.IsPositiveInfinity(freeWidth)) return Unlimited;
            float slots = (freeWidth + gap) / Mathf.Max(swatchWidth + gap, 1f);
            if (slots >= Unlimited) return Unlimited;
            return Mathf.Max(0, Mathf.FloorToInt(slots));
        }

        internal readonly struct Shown
        {
            /// <summary>出すアバターの色の数</summary>
            internal readonly int avatar;
            /// <summary>出していないアバターの色の数（0 より大きければ、枠を 1 つ使って「+N」を出す）</summary>
            internal readonly int avatarMore;
            internal readonly int recent;

            internal Shown(int avatar, int avatarMore, int recent)
            {
                this.avatar = avatar;
                this.avatarMore = avatarMore;
                this.recent = recent;
            }
        }

        /// <summary>
        /// 枠が slots あるときに出す色の数。アバターの色は AvatarColors.MaxShown 色までで、出し切れないときは枠の 1 つを「+N」に使う
        /// </summary>
        internal static Shown Decide(int slots, int avatarColors, int recentColors)
        {
            int full = Mathf.Min(avatarColors, AvatarColors.MaxShown);
            int avatarSlots = full + (avatarColors > full ? 1 : 0);
            var counts = Fit(slots, avatarSlots, recentColors);
            int shown = counts.avatar < avatarSlots ? counts.avatar - 1 : full;
            return new Shown(shown, avatarColors - shown, counts.recent);
        }

        /// <summary>
        /// 窓を出す基準にするボタンの枠。位置は描いているときの座標のまま、大きさだけ画面に見えている大きさにする。
        /// ボタンの枠をそのまま渡さない: 窓を出す側は位置しか画面の座標へ直さないので、バーを拡大していると窓がボタンに重なり、縮小していると離れる
        /// </summary>
        internal static Rect PopupAnchor(Rect button, Vector2 screenMin, Vector2 screenMax)
        {
            return new Rect(button.position, screenMax - screenMin);
        }

        /// <summary>見出しの行に並ぶボタン（プルダウン・適用先・更新・＋）の高さ。行の高さより少し低くして、縦の中央に置く</summary>
        internal const float HeaderButtonHeight = 18f;

        /// <summary>プルダウンの文字の幅に足す余裕。文字の幅ちょうどだと、右端の矢印が文字に詰まって見切れたように見える</summary>
        private const float PullDownSlack = 8f;

        /// <summary>
        /// 見出しの行に置くボタンの枠。ボタンの種類によらず同じ高さにする。
        /// 各スタイルの決まった高さ（fixedHeight）に任せないのは、プルダウン・ボタン・白地の適用先で高さがばらばらになり、並べると段差が出るため
        /// </summary>
        internal static Rect HeaderButton(Rect header, float x, float width)
        {
            return new Rect(x, header.y + (header.height - HeaderButtonHeight) * 0.5f, width, HeaderButtonHeight);
        }

        internal static float PullDownWidth(float textWidth) => textWidth + PullDownSlack;
    }
}
