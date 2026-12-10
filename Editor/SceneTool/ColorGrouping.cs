using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.Colors;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 種の色がプリセットの色より多いときに、近い色を組にまとめる計算。
    /// 編集データにも画面にも触らない
    /// </summary>
    internal static class ColorGrouping
    {
        // 色味の強さは Oklab の鮮やかさで見る。HSV の彩度は使わない（暗い色で大きく出るので、ほぼ黒の色が鮮やかな色になる）。
        // 線を 1 本にしないのは、白や黒にうっすら色が乗った色と、くすんでいるだけの色が同じ強さに混ざっていて分けられないため
        /// <summary>これより色味が薄ければ、いつでも白・黒・グレー</summary>
        internal const float NeutralSureChroma = 0.025f;
        /// <summary>これ以上なら、いつでも色味のある色</summary>
        internal const float ColorSureChroma = 0.045f;
        /// <summary>あいだの色は、色相がこの角度以内の「いつでも色味のある色」があればその仲間にする</summary>
        internal const float NearHueDegrees = 30f;

        // 色相の角度の差（最大 π）と明るさの差（最大 1）のどれよりも大きい値
        private const float NeverTogether = 100f;

        /// <summary>colors と同じ並びで、白・黒・グレーとして扱うなら true</summary>
        internal static bool[] Neutrals(IReadOnlyList<Color> colors) => Neutrals(colors.Select(OklabConverter.SRGBToOklch).ToList());

        private static bool[] Neutrals(List<Vector3> lchs)
        {
            float nearHue = NearHueDegrees * Mathf.Deg2Rad;
            var result = new bool[lchs.Count];
            for (int i = 0; i < lchs.Count; i++)
            {
                float chroma = lchs[i].y;
                if (chroma < NeutralSureChroma) result[i] = true;
                else if (chroma >= ColorSureChroma) result[i] = false;
                // あいだの色どうしは根拠にしない（互いを根拠にすると、並びの順で結果が変わる）
                else result[i] = !lchs.Any(other => other.y >= ColorSureChroma && HueDistance(lchs[i], other) <= nearHue);
            }
            return result;
        }

        /// <summary>
        /// 色を groupCount 個までの組に分ける。colors は広い順（同じ広さは先に出てきた順）、areas は同じ並びの広さ。
        /// 返すのは組の並びで、中身は colors の番号。組の中は番号の小さい順（先頭がいちばん広い色）、
        /// 組は広さの合計の広い順（同じなら先頭の番号の小さい順）。
        /// まず、色の差（Oklab）が mergeDistance 以内の色どうしを、色の数が足りていても同じ組にする（0 ならしない）。
        /// それでも多ければ、色相の近い色どうしをまとめる。白・黒・グレーは色相が当てにならないので、明るさの近い色どうしでまとめ、
        /// 色味のある色とは、ほかにまとめる相手が無くなるまでまとめない。
        /// lightnessScale が 0 より大きければ、色味のある色どうしの近さに「明るさの差 × lightnessScale」を足し、
        /// 白・黒・グレーどうしの明るさの差も同じ倍率にする（色相の角度と明るさの差を同じ物差しで比べるため）
        /// </summary>
        internal static List<List<int>> Group(IReadOnlyList<Color> colors, IReadOnlyList<float> areas, int groupCount, float mergeDistance,
            float lightnessScale)
        {
            var groups = new List<List<int>>();
            if (colors == null || groupCount <= 0) return groups;
            for (int i = 0; i < colors.Count; i++) groups.Add(new List<int> { i });

            var lchs = colors.Select(OklabConverter.SRGBToOklch).ToList();
            if (mergeDistance > 0f)
            {
                var labs = lchs.Select(OklabConverter.OklchToOklab).ToList();
                MergeClosest(groups, Distances(colors.Count, (i, j) => Vector3.Distance(labs[i], labs[j])), 1, mergeDistance);
            }
            if (groups.Count > groupCount)
            {
                var neutrals = Neutrals(lchs);
                MergeClosest(groups, Distances(colors.Count, (i, j) => Distance(lchs[i], neutrals[i], lchs[j], neutrals[j], lightnessScale)), groupCount, float.MaxValue);
            }

            return groups.OrderByDescending(g => g.Sum(i => AreaAt(areas, i))).ThenBy(g => g[0]).ToList();
        }

        private static float[,] Distances(int count, System.Func<int, int, float> distance)
        {
            var result = new float[count, count];
            for (int i = 0; i < count; i++)
            {
                for (int j = 0; j < count; j++) result[i, j] = distance(i, j);
            }
            return result;
        }

        /// <summary>
        /// いちばん近い 2 組を 1 つにすることを、組の数が minCount になるか、いちばん近い 2 組が maxDistance より遠くなるまで繰り返す。
        /// 同じ近さなら、番号の小さい色を含む組み合わせが先
        /// </summary>
        private static void MergeClosest(List<List<int>> groups, float[,] distance, int minCount, float maxDistance)
        {
            while (groups.Count > minCount)
            {
                int bestA = 0, bestB = 1;
                float best = float.MaxValue;
                for (int a = 0; a < groups.Count; a++)
                {
                    for (int b = a + 1; b < groups.Count; b++)
                    {
                        // 組どうしの近さは、いちばん遠い 2 色で測る。いちばん近い 2 色で測ると、
                        // 赤→橙→黄→緑のように少しずつ違う色が 1 つの組につながってしまう
                        float farthest = 0f;
                        foreach (int i in groups[a])
                        {
                            foreach (int j in groups[b]) farthest = Mathf.Max(farthest, distance[i, j]);
                        }
                        if (farthest < best)
                        {
                            best = farthest;
                            bestA = a;
                            bestB = b;
                        }
                    }
                }
                if (best > maxDistance) return;
                groups[bestA].AddRange(groups[bestB]);
                groups[bestA].Sort();
                groups.RemoveAt(bestB);
            }
        }

        private static float AreaAt(IReadOnlyList<float> areas, int index) =>
            areas != null && index < areas.Count ? areas[index] : 0f;

        private static float Distance(Vector3 lch1, bool neutral1, Vector3 lch2, bool neutral2, float lightnessScale)
        {
            float lightness = Mathf.Abs(lch1.x - lch2.x);
            if (neutral1 && neutral2) return lightnessScale > 0f ? lightness * lightnessScale : lightness;
            if (neutral1 != neutral2) return NeverTogether;
            return HueDistance(lch1, lch2) + lightness * lightnessScale;
        }

        /// <summary>色相の角度の差（0〜π）</summary>
        private static float HueDistance(Vector3 lch1, Vector3 lch2) => Mathf.Abs(OklabConverter.WrapHueRadians(lch1.z - lch2.z));
    }
}
