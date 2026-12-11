using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.SceneTool;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Preset
{
    /// <summary>
    /// プリセットを当てる適用先の色を、種（代表の色）と枠に分ける計算。描画 API には触らない
    /// </summary>
    internal static class PresetSplit
    {
        /// <summary>種を選ぶとき、種の仲間として取り除く近さ</summary>
        internal const float PickDistance = 0.047f;
        /// <summary>種に「近い」とみなす上限（PickDistance の 3 倍）。「同じ色にする」で覚えた色を種に付け直すときに使う</summary>
        internal const float NearDistance = 0.141f;
        internal const float StopRemaining = 0.02f;

        private const float BoxLightness = 0.03f;
        private const float BoxChroma = 0.015f;

        /// <summary>画素が無いときの明るさの基準</summary>
        internal const float DefaultReferenceLightness = 0.6f;
        /// <summary>陰影の座標の明るさの軸の倍率</summary>
        internal const float ShadeSigma = 0.25f;
        /// <summary>陰影の座標で色味を割る明るさの下限（暗い所で色味の差を広げすぎない）</summary>
        internal const float ShadeFloor = 0.15f;
        /// <summary>種を枠にまとめるとき、色相の角度（ラジアン）に足す明るさの差の倍率。明るさの差 0.2 が色相の約 34° にあたる</summary>
        internal const float SlotLightnessScale = 3f;
        /// <summary>枠の色へ色味を移すとき、比で変える部分と足す部分の境目の色味（陰影の座標）</summary>
        internal const float ChromaFloor = 0.03f;
        private const float MinReferenceLightness = 0.2f;
        private const float MaxReferenceLightness = 0.95f;

        /// <summary>
        /// 陰影の座標: 明るさは ShadeSigma·log(L + 0.05)、色味は (a, b) × referenceLightness / max(L, ShadeFloor)。
        /// 同じ色の明るい側と暗い側（色味が明るさに比例する）が同じ色味になる。
        /// 種を選ぶ近さには使わない: 種の選び方までこの座標にすると、色味の差が明るさで割られて縮み、
        /// 白とうすい水色や、別の部品の色どうしまで 1 つの種にまとまる。明るさ違いの判定（PresetIslands）と、
        /// 枠の色へのずれ（PresetLabels.ApplyOffset。PresetLabel.compute の Embed と同じ式）に使う
        /// </summary>
        internal static Vector3 Embed(Vector3 oklab, float referenceLightness)
        {
            float l = Mathf.Max(oklab.x, 0f);
            float k = referenceLightness / Mathf.Max(l, ShadeFloor);
            return new Vector3(ShadeSigma * Mathf.Log(l + 0.05f), oklab.y * k, oklab.z * k);
        }

        /// <summary>
        /// 陰影の座標で seed を target へ移す変え方（PresetLabel.compute の CSPresetOffset が使う）。
        /// map.x は明るさに足す量。色味は複素数とみて (map.y, map.z) を掛けて (bias.x, bias.y) を足す（seed の色味はちょうど target の色味になる）。
        /// 掛ける数は target·conj(seed) / (|seed|² + ChromaFloor²): 色相を回して彩度を比で変える。
        /// ChromaFloor を足すのは、ほぼ無彩色の種で比が大きくなりすぎないようにするため（そのぶん bias で target の色味を足す）
        /// </summary>
        internal static (Vector4 map, Vector4 bias) SlotMap(Vector3 seed, Vector3 target, float referenceLightness) =>
            SlotMap(seed, target, referenceLightness, ChromaFloor);

        /// <summary>
        /// SlotMap の、色味の床 chromaFloor を指定する形。床を大きくするほど掛ける数が小さく足す量が大きくなり、
        /// 種と色味の違う所も target の色味に寄る（seed がちょうど target になるのは床によらない）
        /// </summary>
        internal static (Vector4 map, Vector4 bias) SlotMap(Vector3 seed, Vector3 target, float referenceLightness, float chromaFloor)
        {
            var s = Embed(seed, referenceLightness);
            var t = Embed(target, referenceLightness);
            float floorSquared = Mathf.Max(chromaFloor, ChromaFloor) * Mathf.Max(chromaFloor, ChromaFloor);
            float denominator = s.y * s.y + s.z * s.z + floorSquared;
            var map = new Vector4(t.x - s.x, (t.y * s.y + t.z * s.z) / denominator, (t.z * s.y - t.y * s.z) / denominator, 0f);
            float floor = floorSquared / denominator;
            return (map, new Vector4(t.y * floor, t.z * floor, 0f, 0f));
        }

        /// <summary>
        /// 枠の変え方の色味の床（SlotMap の chromaFloor）。種が 1 つの枠は ChromaFloor。
        /// 種が 2 つ以上の枠（近い色をまとめた枠）は、枠のいちばん前の種からの陰影の座標の色味の離れ方の最大の MergedChromaSpread 倍。
        /// 色味は比で変えるので、床が小さいままだと、色の薄い種（白・灰色）は掛けても色味が付かず元の色のまま残る
        /// </summary>
        internal static float SlotChromaFloor(IReadOnlyList<Vector3> seeds, IReadOnlyList<int> seedSlots, int slot, float referenceLightness)
        {
            int count = Mathf.Min(seeds.Count, seedSlots.Count, RecolorPresetEdit.MaxSeeds);
            var members = Enumerable.Range(0, count).Where(i => seedSlots[i] == slot).Select(i => seeds[i]).ToList();
            return members.Count == 0 ? ChromaFloor : ChromaFloorFor(members[0], members.Skip(1), referenceLightness);
        }

        /// <summary>
        /// 近い色をまとめた枠の色味の床を、種どうしの色味の離れ方の何倍にするか。3 倍で、いちばん前の種と離れ方いっぱいに色味の違う種も
        /// 枠の色の色味の 9 割まで寄る（離れ方を d、床を 3d とすると、足す量が 9d² / (d² + 9d²)）
        /// </summary>
        internal const float MergedChromaSpread = 3f;

        /// <summary>
        /// 種 first を基準に、ほかの種 others と一緒に 1 つの変え方で変えるときの色味の床。others が first から陰影の座標の色味でいちばん離れた距離の
        /// MergedChromaSpread 倍（ChromaFloor より小さければ ChromaFloor）。色味は比で変えるので、床が小さいと first と色相の違う所は、その違いごと回って別の色相になる
        /// </summary>
        internal static float ChromaFloorFor(Vector3 first, IEnumerable<Vector3> others, float referenceLightness)
        {
            var a = Embed(first, referenceLightness);
            float spread = 0f;
            foreach (var other in others)
            {
                var b = Embed(other, referenceLightness);
                spread = Mathf.Max(spread, new Vector2(a.y - b.y, a.z - b.z).magnitude);
            }
            return Mathf.Max(ChromaFloor, MergedChromaSpread * spread);
        }

        /// <summary>画素の明るさ L の中央値を 0.2〜0.95 に収めた値。画素が無ければ DefaultReferenceLightness</summary>
        internal static float ReferenceLightness(IReadOnlyList<Vector3> pixels)
        {
            if (pixels == null || pixels.Count == 0) return DefaultReferenceLightness;
            var lightness = pixels.Select(p => p.x).OrderBy(l => l).ToList();
            return Mathf.Clamp(lightness[lightness.Count / 2], MinReferenceLightness, MaxReferenceLightness);
        }

        internal static float Distance(Vector3 a, Vector3 b, float lightnessWeight, float chromaWeight)
        {
            var d = a - b;
            return new Vector3(d.x * lightnessWeight, d.y * chromaWeight, d.z * chromaWeight).magnitude;
        }

        /// <summary>
        /// 画素（Oklab）の並びから種を多い順に見つける。箱（L 0.03・a/b 0.015）でいちばん多い箱の平均を種にし、
        /// 種から PickDistance 以内の画素（とその箱の画素）を取り除く。maxSeeds 個か、残りが全体の StopRemaining 以下になるまで
        /// </summary>
        internal static List<Vector3> FindSeeds(IReadOnlyList<Vector3> pixels, float lightnessWeight, float chromaWeight, int maxSeeds)
        {
            var seeds = new List<Vector3>();
            var taken = new bool[pixels.Count];
            int remaining = pixels.Count;
            while (seeds.Count < maxSeeds && remaining > pixels.Count * StopRemaining)
            {
                var boxes = new Dictionary<(int, int, int), (int count, Vector3 sum)>();
                for (int i = 0; i < pixels.Count; i++)
                {
                    if (taken[i]) continue;
                    var key = BoxOf(pixels[i]);
                    boxes.TryGetValue(key, out var box);
                    boxes[key] = (box.count + 1, box.sum + pixels[i]);
                }
                if (boxes.Count == 0) break;

                var bestKey = default((int, int, int));
                int bestCount = 0;
                foreach (var pair in boxes)
                {
                    if (pair.Value.count <= bestCount) continue;
                    bestCount = pair.Value.count;
                    bestKey = pair.Key;
                }
                var seed = boxes[bestKey].sum / bestCount;

                // 箱が PickDistance より大きいと種の箱の画素が距離で外れて取り除けず、同じ箱を選び続けて止まらなくなるので、箱の画素は必ず取り除く
                for (int i = 0; i < pixels.Count; i++)
                {
                    if (taken[i]) continue;
                    if (Distance(pixels[i], seed, lightnessWeight, chromaWeight) > PickDistance && BoxOf(pixels[i]) != bestKey) continue;
                    taken[i] = true;
                    remaining--;
                }
                seeds.Add(seed);
            }
            return seeds;
        }

        private static (int, int, int) BoxOf(Vector3 lab) => (
            Mathf.FloorToInt(lab.x / BoxLightness),
            Mathf.FloorToInt(lab.y / BoxChroma),
            Mathf.FloorToInt(lab.z / BoxChroma));

        /// <summary>いちばん近い種の番号。どれも maxDistance より遠ければ -1</summary>
        internal static int Nearest(Vector3 pixel, IReadOnlyList<Vector3> seeds, float lightnessWeight, float chromaWeight, float maxDistance)
        {
            int best = -1;
            float bestDistance = float.MaxValue;
            for (int s = 0; s < seeds.Count; s++)
            {
                float d = Distance(pixel, seeds[s], lightnessWeight, chromaWeight);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = s;
                }
            }
            return bestDistance <= maxDistance ? best : -1;
        }

        /// <summary>種ごとの画素数（Nearest で数える）</summary>
        internal static float[] Areas(IReadOnlyList<Vector3> pixels, IReadOnlyList<Vector3> seeds, float lightnessWeight, float chromaWeight, float maxDistance)
        {
            var areas = new float[seeds.Count];
            foreach (var pixel in pixels)
            {
                int s = Nearest(pixel, seeds, lightnessWeight, chromaWeight, maxDistance);
                if (s >= 0) areas[s]++;
            }
            return areas;
        }

        /// <summary>
        /// 種を slotCount 個までの枠に入れる。ColorGrouping.Group（色相の近い色を 1 組・mergeDistance 以内は最初から 1 組）を使い、
        /// 組を広さの合計の広い順に枠 0, 1, 2… にする。返すのは seeds と同じ並びの枠の番号。
        /// 色相の近さに明るさの差（× SlotLightnessScale）を足して組にする
        /// </summary>
        internal static int[] AssignSlots(IReadOnlyList<Vector3> seeds, IReadOnlyList<float> areas, int slotCount, float mergeDistance,
            IReadOnlyList<(int from, int to)> together = null)
        {
            var slots = new int[seeds.Count];
            if (seeds.Count == 0) return slots;

            // Group は colors が広い順に並んでいる前提で「先頭の色＝いちばん広い色」と数える。並べ替えて渡し、結果を元の番号へ戻す。
            // OrderByDescending は安定なので、同じ広さは元の並びの順になる
            var order = Enumerable.Range(0, seeds.Count).OrderByDescending(i => i < areas.Count ? areas[i] : 0f).ToList();
            var colors = order.Select(i => OklabConverter.LinearToSRGB(OklabConverter.OklabToLinearRGB(seeds[i]))).Select(Clamp01).ToList();
            var sortedAreas = order.Select(i => i < areas.Count ? areas[i] : 0f).ToList();

            // 色相だけでまとめない: 1 色の服（色相がほぼ同じで明るさだけ違う種が並ぶ）では、色相のわずかな揺れで組が決まり、
            // 明るさのかけ離れた種が同じ枠に入って、明るい所と暗い所に同じ変え方が掛かる
            var groups = ColorGrouping.Group(colors, sortedAreas, slotCount, mergeDistance, SlotLightnessScale);
            for (int slot = 0; slot < groups.Count; slot++)
            {
                foreach (int sorted in groups[slot]) slots[order[sorted]] = slot;
            }
            return together != null && together.Count > 0 ? MoveTogether(slots, areas, together) : slots;
        }

        /// <summary>
        /// 自動で分けた枠の上で、together の from の種だけを to の種の枠へ移す（順に。前の移動のあとの枠を見る）。
        /// 移したあと、空いた枠を詰め、広さの合計の広い順に番号を振り直す（AssignSlots と同じ並び）。
        /// 組分けの前に 2 つを同じ組にしておく作りにしないのは、「近い色をまとめる」が大きいと、
        /// from と同じ組にいた種（袖と同じ明るさの白など）まで to の組と同じ距離に収まり、まとめて引き込まれるため
        /// </summary>
        private static int[] MoveTogether(int[] slots, IReadOnlyList<float> areas, IReadOnlyList<(int from, int to)> together)
        {
            var moved = (int[])slots.Clone();
            foreach (var (from, to) in together)
            {
                if (from < 0 || to < 0 || from >= moved.Length || to >= moved.Length || from == to) continue;
                moved[from] = moved[to];
            }
            var sums = new Dictionary<int, float>();
            for (int i = 0; i < moved.Length; i++)
            {
                sums.TryGetValue(moved[i], out float sum);
                sums[moved[i]] = sum + (i < areas.Count ? areas[i] : 0f);
            }
            var renumber = sums.Keys.OrderByDescending(s => sums[s]).ThenBy(s => s)
                .Select((slot, index) => (slot, index)).ToDictionary(p => p.slot, p => p.index);
            for (int i = 0; i < moved.Length; i++) moved[i] = renumber[moved[i]];
            return moved;
        }

        /// <summary>
        /// 枠ごとに、colors のどの色を当てるか（colors の番号、枠の番号の並び）。枠の明るさ（種の明るさを広さで重み付けした平均）と
        /// 色の明るさをどちらも暗い順に並べ、順を崩さずに対応させる。色が枠より多いときは、明るさの差×広さの合計がいちばん小さい色を選ぶ。
        /// 色が枠より少ないときは色を順に繰り返す
        /// </summary>
        internal static int[] MatchColorsByLightness(IReadOnlyList<Vector3> seeds, IReadOnlyList<float> areas,
            IReadOnlyList<int> seedSlots, IReadOnlyList<Color> colors)
        {
            int slotCount = seedSlots.Count == 0 ? 0 : seedSlots.Max() + 1;
            var match = new int[slotCount];
            if (colors.Count < slotCount)
            {
                for (int slot = 0; slot < slotCount; slot++) match[slot] = slot % colors.Count;
                return match;
            }

            // 広さの順に当てない: 明るい所に暗い色が当たると、陰影ごと逆さになって黒いかたまりや白い斑点になる
            var lightness = new float[slotCount];
            var weight = new float[slotCount];
            for (int i = 0; i < seeds.Count && i < seedSlots.Count; i++)
            {
                int slot = seedSlots[i];
                if (slot < 0) continue;
                // 広さ 0 の種だけの枠でも明るさが決まるように、わずかな重みを足す
                float w = (i < areas.Count ? areas[i] : 0f) + 1e-6f;
                lightness[slot] += w * seeds[i].x;
                weight[slot] += w;
            }
            for (int slot = 0; slot < slotCount; slot++) lightness[slot] = weight[slot] > 0f ? lightness[slot] / weight[slot] : 0f;

            var slotOrder = Enumerable.Range(0, slotCount).OrderBy(s => lightness[s]).ToList();
            var colorLightness = colors.Select(c => OklabConverter.LinearRGBToOklab(OklabConverter.SRGBToLinear(c)).x).ToList();
            var colorOrder = Enumerable.Range(0, colors.Count).OrderBy(c => colorLightness[c]).ToList();

            // cost[k, j]: 暗い方から k 個の枠に、暗い方から j 個の色の中から順に当てたときの最小の差。choose で選んだ色をたどる
            int n = colors.Count;
            var cost = new float[slotCount + 1, n + 1];
            var choose = new bool[slotCount + 1, n + 1];
            for (int k = 1; k <= slotCount; k++) cost[k, 0] = float.MaxValue;
            for (int k = 1; k <= slotCount; k++)
            {
                int slot = slotOrder[k - 1];
                for (int j = 1; j <= n; j++)
                {
                    float skip = cost[k, j - 1];
                    float take = cost[k - 1, j - 1] == float.MaxValue
                        ? float.MaxValue
                        : cost[k - 1, j - 1] + weight[slot] * Mathf.Abs(lightness[slot] - colorLightness[colorOrder[j - 1]]);
                    choose[k, j] = take <= skip;
                    cost[k, j] = Mathf.Min(take, skip);
                }
            }
            for (int k = slotCount, j = n; k > 0; j--)
            {
                if (!choose[k, j]) continue;
                match[slotOrder[k - 1]] = colorOrder[j - 1];
                k--;
            }
            return match;
        }

        // 色域の外の Oklab は sRGB に直すと 0〜1 を出る。Group は 0〜1 の色を前提に Oklab へ戻して測るので、収めてから渡す
        private static Color Clamp01(Color c) => new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f);
    }
}
