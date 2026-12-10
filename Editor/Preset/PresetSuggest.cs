using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.Colors;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Preset
{
    /// <summary>おすすめの 1 件。gap は衣装の明るさの差との食い違い（衣装が無ければ 0）</summary>
    internal readonly struct PresetSuggestion
    {
        internal readonly string templateId;
        internal readonly List<Color> colors;
        internal readonly float gap;

        internal PresetSuggestion(string templateId, List<Color> colors, float gap)
        {
            this.templateId = templateId;
            this.colors = colors;
            this.gap = gap;
        }
    }

    /// <summary>
    /// 決めた色（鍵の付いた色）から残りの色をおすすめする。手本の組の 1 色を決めた色に置き換え、ほかの色も同じ角度だけ色相を回す。
    /// 色を 1 つずつ自由に選ばず手本ごと回すのは、色どうしのまとまり（組としての釣り合い）を手本から受け継ぐため。
    /// 無作為に組んで明るさだけで選ぶと、明るさの差はよく合うが組としてまとまらなかった
    /// </summary>
    internal static class PresetSuggest
    {
        /// <summary>回す角度の上限。上限を付けないと、茶色や黄土色がオリーブ色・緑に回って不自然な組になる</summary>
        internal const float MaxRotationDegrees = 45f;
        /// <summary>この彩度より弱い色（土台・茶色・灰色）は回さない</summary>
        internal const float RotateChroma = 0.06f;
        /// <summary>
        /// 決めた色に置き換えられる手本の色の彩度の下限。回す下限（RotateChroma）より低くする:
        /// 水色や薄い桃色のような淡い色は彩度が 0.06 に届かず、同じ下限だと淡い色を決めたときに近い色の手本が選ばれない
        /// </summary>
        internal const float PickChroma = 0.03f;
        internal const int MaxSuggestions = 8;

        // 組むときの決まり（用意したセットの決まりを数にした物。30 組がどれも合うことをテストで押さえている）
        private const float NeutralChroma = 0.04f;
        private const float DarkLightness = 0.35f;
        private const float MinLightnessRange = 0.4f;
        private const float StrongChroma = 0.12f;
        private const int MaxStrong = 2;
        private const float MinLightness = 0.12f;
        private const float MaxLightness = 0.97f;

        /// <summary>
        /// 組むときの決まりに合うか（土台の色がある・明るさの幅・強い色の数と場所・真っ白と真っ黒が無い）。
        /// 真っ白・真っ黒の決まりは locked の色には掛けない: 白い服に合わせて残りを決めたいときに、決めた色そのもので候補が全部外れる
        /// </summary>
        internal static bool FollowsRules(IReadOnlyList<Color> colors, IReadOnlyList<bool> locked = null)
        {
            if (colors == null || colors.Count == 0) return false;
            var lch = colors.Select(OklabConverter.SRGBToOklch).ToList();
            if (!lch.Any(c => c.y < NeutralChroma || c.x < DarkLightness)) return false;
            if (lch.Max(c => c.x) - lch.Min(c => c.x) < MinLightnessRange) return false;
            if (lch.Count(c => c.y > StrongChroma) > MaxStrong) return false;
            if (lch.Count >= 2 && lch[0].y > StrongChroma && lch[1].y > StrongChroma) return false;
            for (int i = 0; i < lch.Count; i++)
            {
                if (locked != null && i < locked.Count && locked[i]) continue;
                if (lch[i].x <= MinLightness || lch[i].x >= MaxLightness) return false;
            }
            return true;
        }

        /// <summary>
        /// 明るさの差の食い違い。双方の先頭（広い順）から少ない方の数だけ取り、それぞれ明るさの順に並べて、2 色ずつの明るさの差の違いを足す。
        /// 明るさそのものでなく差で比べるのは、当てたあとに［明るさ］で全体をずらせるため（差は後から変えにくい）
        /// </summary>
        internal static float ContrastGap(IReadOnlyList<float> paletteLightness, IReadOnlyList<float> costumeLightness)
        {
            int n = Mathf.Min(paletteLightness.Count, costumeLightness.Count);
            var p = paletteLightness.Take(n).OrderBy(l => l).ToList();
            var c = costumeLightness.Take(n).OrderBy(l => l).ToList();
            float gap = 0f;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    gap += Mathf.Abs((p[j] - p[i]) - (c[j] - c[i]));
            return gap;
        }

        /// <summary>
        /// おすすめを作る。基準は鍵の付いた最初の色。鍵が無い・全部に鍵があるときは空。
        /// 手本ごとに 1 件（衣装があれば食い違いがいちばん小さい物、無ければ決めた色にいちばん近い色と入れ替えた物）。
        /// 衣装があれば食い違いの小さい順、無ければ手本の順に並べ、max で切る
        /// </summary>
        internal static List<PresetSuggestion> Suggest(IReadOnlyList<Color> current, IReadOnlyList<bool> locked,
            IReadOnlyList<(string id, IReadOnlyList<Color> colors)> templates, IReadOnlyList<float> costumeLightness,
            int max = MaxSuggestions)
        {
            var result = new List<PresetSuggestion>();
            if (current == null || locked == null || templates == null || current.Count != locked.Count) return result;
            int baseIndex = Enumerable.Range(0, locked.Count).FirstOrDefault(i => locked[i]);
            if (!locked.Any(l => l) || locked.All(l => l)) return result;
            bool hasCostume = costumeLightness != null && costumeLightness.Count >= 2;
            var baseLch = OklabConverter.SRGBToOklch(current[baseIndex]);
            // 色味の無い色（白・黒・灰色）は色相が誤差で決まるので、色相で手本の色を選ばない。
            // 手本の色味の弱い色と入れ替え、ほかの色は回さない
            bool neutralBase = baseLch.y < PickChroma;

            foreach (var (id, colors) in templates)
            {
                if (colors == null) continue;
                var source = colors.Select(OklabConverter.SRGBToOklch).ToList();
                PresetSuggestion? best = null;
                float bestKey = float.MaxValue;
                for (int i = 0; i < source.Count; i++)
                {
                    float turn = 0f;
                    if (neutralBase)
                    {
                        if (source[i].y >= RotateChroma) continue;
                    }
                    else
                    {
                        if (source[i].y < PickChroma) continue;
                        turn = Mathf.DeltaAngle(source[i].z * Mathf.Rad2Deg, baseLch.z * Mathf.Rad2Deg);
                        if (Mathf.Abs(turn) > MaxRotationDegrees) continue;
                    }
                    var palette = Fill(current, locked, baseIndex, Rotate(source, i, turn * Mathf.Deg2Rad));
                    if (!FollowsRules(palette, locked)) continue;
                    float gap = hasCostume ? ContrastGap(palette.Select(c => OklabConverter.SRGBToOklch(c).x).ToList(), costumeLightness) : 0f;
                    // 衣装が無いときは、決めた色にいちばん近い手本の色と入れ替えた物を選ぶ（色味のある色は回す角度、無い色は明るさの差）
                    float key = hasCostume ? gap : neutralBase ? Mathf.Abs(source[i].x - baseLch.x) : Mathf.Abs(turn);
                    if (key >= bestKey) continue;
                    bestKey = key;
                    best = new PresetSuggestion(id, palette, gap);
                }
                if (best.HasValue) result.Add(best.Value);
            }

            if (hasCostume) result = result.OrderBy(r => r.gap).ToList();
            return result.Take(max).ToList();
        }

        /// <summary>手本の色（Oklch）を、basePick を除いて turn だけ回した色の並び（sRGB）。basePick の色は外す（基準の色が入るため）</summary>
        private static List<Color> Rotate(List<Vector3> source, int basePick, float turn)
        {
            var colors = new List<Color>();
            for (int i = 0; i < source.Count; i++)
            {
                if (i == basePick) continue;
                var c = source[i];
                colors.Add(FitToSRGB(c.y >= RotateChroma ? new Vector3(c.x, c.y, c.z + turn) : c));
            }
            return colors;
        }

        /// <summary>
        /// 鍵の色はその場所に残し、手本の残りの色を鍵の無い場所へ順に入れる。2 つ目以降の鍵の色は、手本の色のうちいちばん近い色の代わりにする
        /// （同じような色が 2 つ並ばないように）。手本の色が足りない場所は今の色のまま
        /// </summary>
        private static List<Color> Fill(IReadOnlyList<Color> current, IReadOnlyList<bool> locked, int baseIndex, List<Color> rest)
        {
            var pool = new List<Color>(rest);
            for (int i = 0; i < current.Count; i++)
            {
                if (!locked[i] || i == baseIndex || pool.Count == 0) continue;
                var lab = Lab(current[i]);
                int nearest = 0;
                for (int k = 1; k < pool.Count; k++)
                    if ((Lab(pool[k]) - lab).sqrMagnitude < (Lab(pool[nearest]) - lab).sqrMagnitude) nearest = k;
                pool.RemoveAt(nearest);
            }
            var palette = new List<Color>(current.Count);
            int next = 0;
            for (int i = 0; i < current.Count; i++)
            {
                if (locked[i] || next >= pool.Count) palette.Add(Opaque(current[i]));
                else palette.Add(pool[next++]);
            }
            return palette;
        }

        /// <summary>
        /// Oklch を sRGB に。表せない色は色相と明るさを保ったまま彩度を下げて収める
        /// （チャンネルごとに切り詰めると色相がずれ、回した意味が無くなるため）
        /// </summary>
        internal static Color FitToSRGB(Vector3 lch)
        {
            Vector3 linear = Vector3.zero;
            for (int step = 0; step < 40; step++)
            {
                linear = OklabConverter.OklabToLinearRGB(OklabConverter.OklchToOklab(lch));
                if (InGamut(linear)) break;
                lch.y *= 0.93f;
            }
            return OklabConverter.LinearToSRGB(new Vector3(Mathf.Clamp01(linear.x), Mathf.Clamp01(linear.y), Mathf.Clamp01(linear.z)));
        }

        private static bool InGamut(Vector3 v) =>
            v.x >= -1e-4f && v.x <= 1f + 1e-4f && v.y >= -1e-4f && v.y <= 1f + 1e-4f && v.z >= -1e-4f && v.z <= 1f + 1e-4f;

        private static Vector3 Lab(Color c) => OklabConverter.LinearRGBToOklab(OklabConverter.SRGBToLinear(c));

        private static Color Opaque(Color c) => new Color(c.r, c.g, c.b, 1f);
    }
}
