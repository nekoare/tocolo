using System.Collections.Generic;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Preset
{
    /// <summary>
    /// 島の上書き 1 つ分の変え方（シェーダーの島の基準の経路に渡す値）。
    /// map = (陰影の座標で明るさに足す量, 色味に掛ける複素数 y, z, 未使用)、bias = (色味に足す量 x, y, 目標の Oklab の明るさ, 種の Oklab の明るさ)。
    /// hasEnd なら島の中を、端の変え方から基準の変え方へ、種の明るさでつなぐ（CSPresetOffset の端の経路と同じ）
    /// </summary>
    internal struct IslandOverride
    {
        public Vector4 anchorMap;
        public Vector4 anchorBias;
        public Vector4 endMap;
        public Vector4 endBias;
        public bool hasEnd;
    }

    /// <summary>
    /// 「同じ色にする」の島の上書き。1 つ目の島の種を、2 つ目の島の種の今の見え方へ移す変え方を作る（描画 API には触らない）
    /// </summary>
    internal static class PresetIslandJoins
    {
        /// <summary>
        /// 種 seed（Oklab）を、枠の変え方 (map, bias)（PresetSplit.SlotMap の値）で変えた色（Oklab）。
        /// CSPresetOffset の頭打ちと陰影の暗さは掛けない: どちらも種そのものの明るさでは効かない（種の所で 0・元のまま）
        /// </summary>
        internal static Vector3 Shown(Vector3 seed, Vector4 map, Vector4 bias, float referenceLightness)
        {
            var e = PresetSplit.Embed(seed, referenceLightness);
            float y = map.y * e.y - map.z * e.z + bias.x;
            float z = map.y * e.z + map.z * e.y + bias.y;
            return Unembed(new Vector3(e.x + map.x, y, z), referenceLightness);
        }

        /// <summary>
        /// 島の基準 anchor の明るさ違いの種 seed を、基準の枠の変え方で描いた色（CSPresetOffset の陰影の暗さ・黒ずみを抑えるを掛ける）。
        /// 頭打ちは掛けない: 基準より暗い種では、頭打ちの境（基準の移る先）より下なので効かない
        /// </summary>
        internal static Vector3 ShownUnder(Vector3 seed, Vector3 anchor, Vector4 map, Vector4 bias, float referenceLightness, float shadowDepth, float smudgeSuppression)
        {
            var e = PresetSplit.Embed(seed, referenceLightness);
            float reference = PresetSplit.Embed(anchor, referenceLightness).x;
            float ease = Mathf.Lerp(1f, Mathf.Min(Mathf.Exp(-map.x / PresetSplit.ShadeSigma), 1f), smudgeSuppression);
            float deeper = Mathf.Min(e.x - reference, 0f) * (shadowDepth * ease - 1f);
            float y = map.y * e.y - map.z * e.z + bias.x;
            float z = map.y * e.z + map.z * e.y + bias.y;
            return Unembed(new Vector3(e.x + map.x + deeper, y, z), referenceLightness);
        }

        /// <summary>PresetSplit.Embed の逆（PresetLabel.compute の Unembed と同じ式）</summary>
        internal static Vector3 Unembed(Vector3 embedded, float referenceLightness)
        {
            float l = Mathf.Max(Mathf.Exp(embedded.x / PresetSplit.ShadeSigma) - 0.05f, 0f);
            float k = Mathf.Max(l, PresetSplit.ShadeFloor) / referenceLightness;
            return new Vector3(l, embedded.y * k, embedded.z * k);
        }

        /// <summary>
        /// 1 つ目の島のもう一方の端の種。基準の明るさ違いでなく、島の EndShare 以上ある種のうち、基準から明るさのいちばん離れた物。無ければ -1。
        /// PresetIslands.ChooseFarEnd と違って「基準と別の枠」を条件にしない: 上書きでは枠の変え方を使わず、島の 2 段の明暗そのものを 2 色に合わせるため
        /// </summary>
        internal static int ChooseOwnEnd(IReadOnlyList<int> counts, IReadOnlyList<Vector3> seeds, bool[,] links, int anchor, float referenceLightness)
        {
            if (anchor < 0 || anchor >= counts.Count) return -1;
            int total = 0;
            for (int i = 0; i < counts.Count; i++) total += counts[i];
            float anchorLightness = PresetSplit.Embed(seeds[anchor], referenceLightness).x;
            int end = -1;
            float farthest = 0f;
            for (int c = 0; c < counts.Count && c < seeds.Count; c++)
            {
                if (c == anchor || links[c, anchor] || counts[c] < PresetIslands.EndShare * total) continue;
                float gap = Mathf.Abs(PresetSplit.Embed(seeds[c], referenceLightness).x - anchorLightness);
                if (gap <= farthest) continue;
                farthest = gap;
                end = c;
            }
            return end;
        }

        /// <summary>
        /// 1 つ目の島（基準 fromAnchor・端 fromEnd）を、2 つ目の島（基準 toAnchor・端 toEnd の種と、その今の見え方 *Shown）にそろえる変え方。
        /// 2 つ目に端が無ければ、1 つ目の島全体を「fromAnchor → toAnchorShown」1 つで変える（1 つ目の端はつながない。明暗の差は変え方で残る）。
        /// 2 つ目に端があれば、明るい方どうし・暗い方どうしを組にして 2 つの変え方を作る。1 つ目に端が無ければ、
        /// 基準の明るさに 2 つ目の明るさの差（toEnd − toAnchor）を足した仮の端を使う。
        /// chromaFloor は 1 つ目の島の色の開きで決めた色味の床（PresetSplit.ChromaFloorFor）。1 つ目の島には基準と色相の違う色も混ざるので、
        /// いつもの床で作ると、その違いが基準から 2 つ目の色への色相の差だけ回って、2 つ目と別の色相になる
        /// </summary>
        internal static IslandOverride Build(Vector3 fromAnchor, Vector3? fromEnd, Vector3 toAnchor, Vector3 toAnchorShown,
            Vector3? toEnd, Vector3? toEndShown, float referenceLightness, float chromaFloor = PresetSplit.ChromaFloor)
        {
            var result = new IslandOverride();
            if (!toEnd.HasValue || !toEndShown.HasValue)
            {
                (result.anchorMap, result.anchorBias) = Side(fromAnchor, toAnchorShown, referenceLightness, chromaFloor);
                return result;
            }

            var end = fromEnd ?? new Vector3(fromAnchor.x + (toEnd.Value.x - toAnchor.x), fromAnchor.y, fromAnchor.z);
            bool anchorIsLighter = fromAnchor.x >= end.x;
            bool toAnchorIsLighter = toAnchor.x >= toEnd.Value.x;
            var anchorTarget = anchorIsLighter == toAnchorIsLighter ? toAnchorShown : toEndShown.Value;
            var endTarget = anchorIsLighter == toAnchorIsLighter ? toEndShown.Value : toAnchorShown;
            (result.anchorMap, result.anchorBias) = Side(fromAnchor, anchorTarget, referenceLightness, chromaFloor);
            (result.endMap, result.endBias) = Side(end, endTarget, referenceLightness, chromaFloor);
            result.hasEnd = true;
            return result;
        }

        /// <summary>
        /// 島の上書き join の覚えた色を、今の種（seeds）のいちばん近い物へ付け直して変え方を作る（PresetJoins.Resolve と同じ測り方・PresetSplit.NearDistance 以内）。
        /// 2 つ目の島の種の「今の見え方」は、その種の枠の変え方（slotMaps・slotBiases、PresetLabels.SetSlotMaps の値）で変えた色。
        /// 1 つ目・2 つ目の基準に近い種が無い・2 つ目の基準が枠に入っていなければ null（効かない）。端は付け直せなければ無いものとする
        /// </summary>
        internal static IslandOverride? Resolve(RecolorPresetIslandJoin join, IReadOnlyList<Vector3> seeds, IReadOnlyList<int> seedSlots,
            IReadOnlyList<Vector4> slotMaps, IReadOnlyList<Vector4> slotBiases, float lightnessWeight, float chromaWeight, float referenceLightness,
            float shadowDepth = 1f, float smudgeSuppression = 0f)
        {
            if (seeds == null || seedSlots == null || slotMaps == null || slotBiases == null) return null;
            int Near(Vector3 color) => PresetSplit.Nearest(color, seeds, lightnessWeight, chromaWeight, PresetSplit.NearDistance);
            bool TryShown(int seed, out Vector3 shown, int via = -1)
            {
                int slotSeed = via >= 0 ? via : seed;
                int slot = slotSeed < seedSlots.Count ? seedSlots[slotSeed] : -1;
                bool ok = slot >= 0 && slot < slotMaps.Count && slot < slotBiases.Count;
                if (!ok) shown = default;
                else if (via >= 0 && via != seed) shown = ShownUnder(seeds[seed], seeds[via], slotMaps[slot], slotBiases[slot], referenceLightness, shadowDepth, smudgeSuppression);
                else shown = Shown(seeds[seed], slotMaps[slot], slotBiases[slot], referenceLightness);
                return ok;
            }

            int fromAnchor = Near(join.fromAnchor);
            int toAnchor = Near(join.toAnchor);
            int toVia = join.hasToVia ? Near(join.toVia) : -1;
            if (fromAnchor < 0 || toAnchor < 0 || !TryShown(toAnchor, out var toAnchorShown, toVia)) return null;

            Vector3? fromEnd = null;
            int fromEndSeed = join.hasFromEnd ? Near(join.fromEnd) : -1;
            if (fromEndSeed >= 0 && fromEndSeed != fromAnchor) fromEnd = seeds[fromEndSeed];

            Vector3? toEnd = null, toEndShown = null;
            int toEndSeed = join.hasToEnd ? Near(join.toEnd) : -1;
            if (toEndSeed >= 0 && toEndSeed != toAnchor && TryShown(toEndSeed, out var endShown))
            {
                toEnd = seeds[toEndSeed];
                toEndShown = endShown;
            }
            return Build(seeds[fromAnchor], fromEnd, seeds[toAnchor], toAnchorShown, toEnd, toEndShown, referenceLightness, join.chromaFloor);
        }

        private static (Vector4 map, Vector4 bias) Side(Vector3 seed, Vector3 target, float referenceLightness, float chromaFloor)
        {
            var (map, bias) = PresetSplit.SlotMap(seed, target, referenceLightness, chromaFloor);
            bias.z = target.x;
            bias.w = seed.x;
            return (map, bias);
        }
    }
}
