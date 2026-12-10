using System.Collections.Generic;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Preset
{
    /// <summary>
    /// UV の島（1 枚の布）ごとに、陰影の色を布の色の枠へまとめるための計算。描画 API には触らない。
    /// 種は布の中のわずかな色味の違いでも分かれるので、島の中で「基準の種を明るく・暗くしただけの種」を基準の枠へ寄せる
    /// </summary>
    internal static class PresetIslands
    {
        /// <summary>明るさ違いとみなす色味の差の上限（陰影の座標の y・z）</summary>
        internal const float ShadeChroma = 0.08f;
        /// <summary>明るさ違いとみなす明るさの差の下限（陰影の座標の x）。これより近い 2 色は明るさで説明できないので別の色</summary>
        internal const float ShadeLightness = 0.03f;
        /// <summary>島の基準を明るい方へ譲るときの、明るい方の画素の割合の下限</summary>
        internal const float LitShare = 0.15f;
        /// <summary>島のもう一方の端にする種の、島の画素の割合の下限（小さな飾りや縁の色で島全体をつながない）</summary>
        internal const float EndShare = 0.1f;

        /// <summary>[g, c] = 種 g は種 c の明るさ違い（対称。g == c は true）</summary>
        internal static bool[,] ShadeLinks(IReadOnlyList<Vector3> seeds, float referenceLightness)
        {
            int count = seeds?.Count ?? 0;
            var links = new bool[count, count];
            var embedded = new Vector3[count];
            for (int i = 0; i < count; i++) embedded[i] = PresetSplit.Embed(seeds[i], referenceLightness);
            for (int g = 0; g < count; g++)
            {
                links[g, g] = true;
                for (int c = g + 1; c < count; c++)
                {
                    var d = embedded[g] - embedded[c];
                    bool linked = new Vector2(d.y, d.z).magnitude <= ShadeChroma && Mathf.Abs(d.x) >= ShadeLightness;
                    links[g, c] = linked;
                    links[c, g] = linked;
                }
            }
            return links;
        }

        /// <summary>
        /// 島の中の種ごとの画素数 counts から基準の種。画素が無ければ -1。
        /// いちばん多い種を基準にするが、それと明るさ違いの関係にあってより明るい種が島の LitShare 以上あれば、そのうちいちばん多い種にする
        /// （影の側が広い部品でも、光の当たった布の色を基準にするため）
        /// </summary>
        internal static int ChooseAnchor(IReadOnlyList<int> counts, IReadOnlyList<Vector3> seeds, bool[,] links, float referenceLightness)
        {
            int total = 0, top = -1;
            for (int i = 0; i < counts.Count; i++)
            {
                total += counts[i];
                if (counts[i] > 0 && (top < 0 || counts[i] > counts[top])) top = i;
            }
            if (top < 0) return -1;

            float topLightness = PresetSplit.Embed(seeds[top], referenceLightness).x;
            int anchor = top;
            for (int c = 0; c < counts.Count; c++)
            {
                if (c == top || !links[top, c] || counts[c] < LitShare * total) continue;
                if (PresetSplit.Embed(seeds[c], referenceLightness).x <= topLightness) continue;
                if (anchor == top || counts[c] > counts[anchor]) anchor = c;
            }
            return anchor;
        }

        /// <summary>
        /// 島のもう一方の端の種。基準の明るさ違い（陰）でなく、基準と別の枠に入り、島の EndShare 以上ある種のうち、基準から明るさのいちばん離れた物
        /// （明るい側でも暗い側でもよい）。無ければ -1。島の中を、端の枠から基準の枠へ明るさでつなぐのに使う（1 つの布のグラデーションを 2 色のグラデーションとして残す）。
        /// 暗い側だけに限らないのは、基準はいちばん広い色なので、暗い色が広い布（濃い色から明るい色へのグラデーション）では明るい側が端になるため
        /// </summary>
        internal static int ChooseFarEnd(IReadOnlyList<int> counts, IReadOnlyList<Vector3> seeds, bool[,] links, int anchor,
            IReadOnlyList<int> seedSlots, float referenceLightness)
        {
            if (anchor < 0 || anchor >= counts.Count || anchor >= seedSlots.Count) return -1;
            int total = 0;
            for (int i = 0; i < counts.Count; i++) total += counts[i];
            float anchorLightness = PresetSplit.Embed(seeds[anchor], referenceLightness).x;
            int farEnd = -1;
            float farthest = 0f;
            for (int c = 0; c < counts.Count && c < seedSlots.Count; c++)
            {
                if (c == anchor || links[c, anchor] || seedSlots[c] == seedSlots[anchor] || counts[c] < EndShare * total) continue;
                float gap = Mathf.Abs(PresetSplit.Embed(seeds[c], referenceLightness).x - anchorLightness);
                if (gap <= farthest) continue;
                farthest = gap;
                farEnd = c;
            }
            return farEnd;
        }

        /// <summary>
        /// 島ごとの種の画素数 [島][種]。種の地図 seedMap（width×height、y = 0 が下、値は種の番号・seedCount 以上は数えない）の画素のうち、
        /// 画素中心がその島の三角形（uv × uvScale + uvOffset、0〜1 の外は折り返さない）の中にある物を数える。
        /// 同じ島の三角形の辺の上の画素は 2 回数えることがある（基準を決めるには影響しないほど少ない）
        /// </summary>
        internal static int[][] CountSeedsPerChart(byte[] seedMap, int width, int height, Vector2[] uv, int[] triangles,
            int[] chartOfTriangle, int chartCount, Vector2 uvScale, Vector2 uvOffset, int seedCount)
        {
            var counts = new int[chartCount][];
            for (int c = 0; c < chartCount; c++) counts[c] = new int[seedCount];
            int triangleCount = Mathf.Min(chartOfTriangle.Length, triangles.Length / 3);
            for (int t = 0; t < triangleCount; t++)
            {
                var count = counts[chartOfTriangle[t]];
                var a = Texel(uv[triangles[t * 3]], width, height, uvScale, uvOffset);
                var b = Texel(uv[triangles[t * 3 + 1]], width, height, uvScale, uvOffset);
                var c = Texel(uv[triangles[t * 3 + 2]], width, height, uvScale, uvOffset);
                float area = Edge(a, b, c);
                if (Mathf.Abs(area) < 1e-12f) continue;
                int xMin = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
                int xMax = Mathf.Min(width - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
                int yMin = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
                int yMax = Mathf.Min(height - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
                for (int y = yMin; y <= yMax; y++)
                {
                    for (int x = xMin; x <= xMax; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        float w0 = Edge(b, c, p), w1 = Edge(c, a, p), w2 = Edge(a, b, p);
                        // 向き（表裏）によらず、3 辺すべての同じ側にあれば中
                        bool inside = area > 0f ? w0 >= 0f && w1 >= 0f && w2 >= 0f : w0 <= 0f && w1 <= 0f && w2 <= 0f;
                        if (!inside) continue;
                        int seed = seedMap[y * width + x];
                        if (seed < seedCount) count[seed]++;
                    }
                }
            }
            return counts;
        }

        private static Vector2 Texel(Vector2 uv, int width, int height, Vector2 uvScale, Vector2 uvOffset)
        {
            var t = Vector2.Scale(uv, uvScale) + uvOffset;
            return new Vector2(t.x * width, t.y * height);
        }

        private static float Edge(Vector2 a, Vector2 b, Vector2 p) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

        /// <summary>
        /// 画素の色を決めている種（SlotOf と同じ規則）。画素の種 pixelSeed が島の基準 anchor の明るさ違いなら anchor、そうでなければ pixelSeed。
        /// 画素がどの種でもなければ anchor、基準が無ければ pixelSeed（どちらも無ければ -1）
        /// </summary>
        internal static int DecidingSeed(int pixelSeed, int anchor, bool[,] links)
        {
            if (pixelSeed < 0) return anchor;
            if (anchor < 0 || links == null || pixelSeed >= links.GetLength(0) || anchor >= links.GetLength(1)) return pixelSeed;
            return links[pixelSeed, anchor] ? anchor : pixelSeed;
        }

        /// <summary>
        /// 種 seed の画素が入る枠。anchor（島の基準）の明るさ違いなら anchor の枠、そうでなければ seed の枠。seed が負なら -1。
        /// 実際に枠を決めるのは PresetLabel.compute の SlotOf で、これはその規則をテストで押さえるための写し（変えるときは両方そろえる）
        /// </summary>
        internal static int SlotOf(int seed, int anchor, bool[,] links, IReadOnlyList<int> seedSlots)
        {
            if (seed < 0 || seed >= seedSlots.Count) return -1;
            if (anchor >= 0 && anchor < seedSlots.Count && links[seed, anchor]) return seedSlots[anchor];
            return seedSlots[seed];
        }
    }
}
