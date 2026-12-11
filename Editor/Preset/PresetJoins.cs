using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.NDMF;
using Nekoare.ClickRecolor.Editor.Pipeline;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Preset
{
    /// <summary>
    /// プリセットの編集の「同じ色にする」組（RecolorPresetEdit.joins）。覚えた色を今の種に付け直し、足す・外すと枠を分け直す
    /// </summary>
    internal static class PresetJoins
    {
        /// <summary>
        /// joins と同じ並びで、(移す種, 合わせる先の種) の番号。それぞれ覚えた色にいちばん近い種（種を選ぶ測り方で maxDistance 以内。普通は PresetSplit.NearDistance）。
        /// どちらかに近い種が無い・同じ種になる組は (-1, -1)（効かない）
        /// </summary>
        internal static List<(int from, int to)> Resolve(IReadOnlyList<Vector3> seeds, IReadOnlyList<RecolorPresetJoin> joins,
            float lightnessWeight, float chromaWeight, float maxDistance)
        {
            var result = new List<(int, int)>();
            if (joins == null) return result;
            foreach (var join in joins)
            {
                int from = seeds == null ? -1 : PresetSplit.Nearest(join.from, seeds, lightnessWeight, chromaWeight, maxDistance);
                int to = seeds == null ? -1 : PresetSplit.Nearest(join.to, seeds, lightnessWeight, chromaWeight, maxDistance);
                result.Add(from < 0 || to < 0 || from == to ? (-1, -1) : (from, to));
            }
            return result;
        }

        /// <summary>編集の今の種に付け直した組（効かない組は (-1, -1)）</summary>
        internal static List<(int from, int to)> Resolve(RecolorPresetEdit preset) =>
            Resolve(preset?.seeds, preset?.joins, preset?.lightnessWeight ?? 0f, preset?.chromaWeight ?? 0f, PresetSplit.NearDistance);
        // 編集の maxDistance（画素を枠に入れる上限）は使わない: 実質上限なしなので、覚えた色がまるで別の種へ付いてしまう

        /// <summary>
        /// 種 fromSeed を種 toSeed と同じ色にする組を足し、枠を分け直す（取り消し 1 回で戻る）。
        /// 同じ種を移す組がもうあれば置き換える（移し先を変えたときに古い組が残って、どちらへ移すか並び順で決まらないように）。
        /// 番号が種の外・同じ種なら何もせず false
        /// </summary>
        internal static bool Add(ClickRecolor component, RecolorPresetEdit preset, int fromSeed, int toSeed)
        {
            if (component == null || preset?.seeds == null) return false;
            if (fromSeed < 0 || toSeed < 0 || fromSeed >= preset.seeds.Count || toSeed >= preset.seeds.Count || fromSeed == toSeed) return false;

            Undo.RecordObject(component, "Tocolo: 同じ色にそろえる");
            if (preset.joins == null) preset.joins = new List<RecolorPresetJoin>();
            var resolved = Resolve(preset);
            for (int i = preset.joins.Count - 1; i >= 0; i--)
            {
                if (i < resolved.Count && resolved[i].from == fromSeed) preset.joins.RemoveAt(i);
            }
            preset.joins.Add(new RecolorPresetJoin { from = preset.seeds[fromSeed], to = preset.seeds[toSeed] });
            PresetApply.Regroup(component, preset, preset.mergeDistance);
            EditorUtility.SetDirty(component);
            return true;
        }

        /// <summary>
        /// Scene でクリックした所（renderer のサブメッシュ submesh の三角形 triangleIndex、テクスチャ texture の uv）の色を決めている種の番号。
        /// 画素の種と、その島の基準の種（プレビューの地図と同じ ChooseAnchor）から DecidingSeed で決める。
        /// 島の基準はプレビューと違って長辺 CountMapMaxSize の作業 RT で数える（プレビューも数えるときはこの大きさへ縮めるので、ほぼ同じ基準になる）。
        /// renderer が編集の適用先に無い・読めないときは -1
        /// </summary>
        internal static int SeedAt(RecolorPresetEdit preset, Renderer renderer, int submesh, int triangleIndex, Vector2 uv, Texture2D texture)
        {
            if (preset?.seeds == null || preset.seeds.Count == 0 || renderer == null || texture == null) return -1;
            var rangeRenderers = PresetCarriers.RangeRenderers(preset);
            if (!rangeRenderers.Contains(renderer)) return -1;
            var mesh = RendererMeshAccess.GetSharedMesh(renderer);
            if (mesh == null || submesh < 0 || submesh >= mesh.subMeshCount) return -1;
            var rangeUsers = RecolorPreview.CollectUsers(rangeRenderers, texture);
            int userIndex = rangeUsers.FindIndex(u => u.Item1 == mesh && u.Item2 == submesh);
            if (userIndex < 0) return -1;
            var user = rangeUsers[userIndex];

            var map = RecolorPipeline.ReadPresetSeedMap(texture, PresetLabels.CountMapMaxSize, rangeUsers, preset, out int width, out int height);
            if (map == null || width == 0 || height == 0) return -1;
            int seedCount = Mathf.Min(preset.seeds.Count, RecolorPresetEdit.MaxSeeds);
            var seeds = preset.seeds.GetRange(0, seedCount);
            var links = PresetIslands.ShadeLinks(seeds, preset.referenceLightness);

            int pixelSeed = PixelSeed(map, width, height, uv, seedCount);

            int anchor = -1;
            var table = UvChartDetector.GetOrBuild(mesh, submesh);
            var triangles = mesh.GetTriangles(submesh);
            if (table != null && triangleIndex >= 0 && triangleIndex < table.chartOfTriangle.Length && mesh.uv != null && mesh.uv.Length > 0)
            {
                var perChart = PresetIslands.CountSeedsPerChart(map, width, height, mesh.uv, triangles, table.chartOfTriangle, table.chartCount,
                    user.Item3, user.Item4, seedCount);
                anchor = PresetIslands.ChooseAnchor(perChart[table.chartOfTriangle[triangleIndex]], seeds, links, preset.referenceLightness);
            }
            return PresetIslands.DecidingSeed(pixelSeed, anchor, links);
        }

        /// <summary>種の地図 map（width×height）の uv の画素の種。種が無い所は -1</summary>
        private static int PixelSeed(byte[] map, int width, int height, Vector2 uv, int seedCount)
        {
            int x = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(uv.x, 1f) * width), 0, width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(uv.y, 1f) * height), 0, height - 1);
            int seed = map[y * width + x];
            return seed < seedCount ? seed : -1;
        }

        /// <summary>
        /// Scene でクリックした所の UV の島。chart は UvChartDetector の島の番号、anchor・farEnd は描くときと同じ基準と端、ownEnd は島の上書きで使う端（PresetIslandJoins.ChooseOwnEnd）。
        /// clicked はクリックした所の色を決めている種（SeedAt と同じ決め方。陰の画素はその元の色の種）。
        /// picked はクリックした所の画素そのものの種（変更する島の基準。島に画素の無い種なら anchor）
        /// </summary>
        internal struct IslandInfo
        {
            public Renderer renderer;
            public Mesh mesh;
            public int submesh;
            public int triangle;
            public int chart;
            public int anchor;
            public int farEnd;
            public int ownEnd;
            public int clicked;
            public int picked;
            public float chromaFloor;
        }

        /// <summary>
        /// renderer のサブメッシュ submesh の三角形 triangleIndex（サブメッシュの中の番号）を含む島。種の数え方は SeedAt と同じ（長辺 CountMapMaxSize の作業 RT）。
        /// renderer が編集の適用先に無い・読めない・島に種が無いときは false
        /// </summary>
        internal static bool TryGetIsland(RecolorPresetEdit preset, Renderer renderer, int submesh, int triangleIndex, Vector2 uv, Texture2D texture, out IslandInfo island)
        {
            island = default;
            if (preset?.seeds == null || preset.seeds.Count == 0 || renderer == null || texture == null) return false;
            var rangeRenderers = PresetCarriers.RangeRenderers(preset);
            if (!rangeRenderers.Contains(renderer)) return false;
            var mesh = RendererMeshAccess.GetSharedMesh(renderer);
            if (mesh == null || submesh < 0 || submesh >= mesh.subMeshCount || mesh.uv == null || mesh.uv.Length == 0) return false;
            var rangeUsers = RecolorPreview.CollectUsers(rangeRenderers, texture);
            int userIndex = rangeUsers.FindIndex(u => u.Item1 == mesh && u.Item2 == submesh);
            if (userIndex < 0) return false;
            var table = UvChartDetector.GetOrBuild(mesh, submesh);
            if (table == null || triangleIndex < 0 || triangleIndex >= table.chartOfTriangle.Length) return false;

            var map = RecolorPipeline.ReadPresetSeedMap(texture, PresetLabels.CountMapMaxSize, rangeUsers, preset, out int width, out int height);
            if (map == null || width == 0 || height == 0) return false;
            int seedCount = Mathf.Min(preset.seeds.Count, RecolorPresetEdit.MaxSeeds);
            var seeds = preset.seeds.GetRange(0, seedCount);
            var links = PresetIslands.ShadeLinks(seeds, preset.referenceLightness);
            var user = rangeUsers[userIndex];
            var perChart = PresetIslands.CountSeedsPerChart(map, width, height, mesh.uv, mesh.GetTriangles(submesh), table.chartOfTriangle, table.chartCount,
                user.Item3, user.Item4, seedCount);
            int chart = table.chartOfTriangle[triangleIndex];
            var counts = perChart[chart];
            int anchor = PresetIslands.ChooseAnchor(counts, seeds, links, preset.referenceLightness);
            if (anchor < 0) return false;
            int pixelSeed = PixelSeed(map, width, height, uv, seedCount);
            int picked = ClickedSeed(pixelSeed, counts, anchor);
            island = new IslandInfo
            {
                renderer = renderer,
                mesh = mesh,
                submesh = submesh,
                triangle = triangleIndex,
                chart = chart,
                anchor = anchor,
                farEnd = PresetIslands.ChooseFarEnd(counts, seeds, links, anchor, preset.seedSlots ?? new List<int>(), preset.referenceLightness),
                ownEnd = PresetIslandJoins.ChooseOwnEnd(counts, seeds, links, anchor, preset.referenceLightness),
                chromaFloor = IslandChromaFloor(counts, seeds, picked, preset.referenceLightness),
                clicked = ClickedSeed(PresetIslands.DecidingSeed(pixelSeed, anchor, links), counts, anchor),
                picked = picked,
            };
            return true;
        }

        /// <summary>島の色の開きで決めた色味の床。島の EndShare 以上ある種のうち、基準から色味のいちばん離れた物で決める（それより少ない種は境目の混ざりや点の色なので数えない）</summary>
        private static float IslandChromaFloor(IReadOnlyList<int> counts, IReadOnlyList<Vector3> seeds, int anchor, float referenceLightness)
        {
            int total = 0;
            for (int i = 0; i < counts.Count; i++) total += counts[i];
            var others = new List<Vector3>();
            for (int i = 0; i < counts.Count && i < seeds.Count; i++)
                if (i != anchor && counts[i] > 0 && counts[i] >= PresetIslands.EndShare * total) others.Add(seeds[i]);
            return PresetSplit.ChromaFloorFor(seeds[anchor], others, referenceLightness);
        }

        /// <summary>クリックした所の種。その島に画素の無い種（境目で隣の島の色を拾った）や種の無い所なら島の基準</summary>
        private static int ClickedSeed(int deciding, IReadOnlyList<int> counts, int anchor) =>
            deciding >= 0 && deciding < counts.Count && counts[deciding] > 0 ? deciding : anchor;

        internal enum IslandJoinResult { Added, SameIsland, Full, Invalid }

        /// <summary>
        /// 島 from を、島 to の今の色にする上書きを足す（取り消し 1 回で戻る）。枠は分け直さない。
        /// 同じ 1 つ目の島（同じ Renderer・サブメッシュ・島）の上書きがあれば置き換える。
        /// from と to が同じ島なら SameIsland、置き換えずに MaxIslandJoins を超えるなら Full（どちらも何もしない）
        /// </summary>
        internal static IslandJoinResult AddIsland(ClickRecolor component, RecolorPresetEdit preset, IslandInfo from, IslandInfo to)
        {
            if (component == null || preset?.seeds == null || from.renderer == null || to.renderer == null) return IslandJoinResult.Invalid;
            if (!ValidSeed(preset, from.anchor) || !ValidSeed(preset, to.anchor)) return IslandJoinResult.Invalid;
            if (from.renderer == to.renderer && from.submesh == to.submesh && from.chart == to.chart) return IslandJoinResult.SameIsland;

            bool IsFromIsland(RecolorPresetIslandJoin j) =>
                j.renderer == from.renderer && j.submesh == from.submesh && ChartOf(from.mesh, j.submesh, j.triangle) == from.chart;
            int kept = 0;
            if (preset.islandJoins != null) foreach (var join in preset.islandJoins) if (!IsFromIsland(join)) kept++;
            if (kept >= RecolorPresetEdit.MaxIslandJoins) return IslandJoinResult.Full;

            // 合わせる先はクリックした所に見えている色（画素そのものの種を、その所を描いている枠で変えた色）。
            // 影を元の色の種へ読み替えると、暗い所をクリックしても光の当たった所の色にそろい、明るすぎる。
            // 島のグラデーションの端（基準・もう一方の端）をクリックしたときだけ、もう一方の色も持っていく
            int toMain = ValidSeed(preset, to.picked) ? to.picked : to.anchor;
            int toVia = ValidSeed(preset, to.clicked) ? to.clicked : toMain;
            int toPartner = toMain == to.anchor ? to.farEnd : toMain == to.farEnd ? to.anchor : -1;
            // 変更する島はクリックした画素そのものの色を基準にする。島の基準（光の当たった側）にすると、色味の少ない服では
            // ほとんどの色が同じ色の明暗としてつながり、いちばん明るい所が基準になって、島の大部分が変更先より暗く残るため
            int fromMain = ValidSeed(preset, from.picked) ? from.picked : from.anchor;
            int fromPartner = fromMain == from.anchor ? from.ownEnd : fromMain == from.ownEnd ? from.anchor : -1;
            Undo.RecordObject(component, "Tocolo: 同じ色にそろえる");
            if (preset.islandJoins == null) preset.islandJoins = new List<RecolorPresetIslandJoin>();
            preset.islandJoins.RemoveAll(IsFromIsland);
            preset.islandJoins.Add(new RecolorPresetIslandJoin
            {
                renderer = from.renderer,
                submesh = from.submesh,
                triangle = from.triangle,
                fromAnchor = preset.seeds[fromMain],
                hasFromEnd = ValidSeed(preset, fromPartner),
                fromEnd = ValidSeed(preset, fromPartner) ? preset.seeds[fromPartner] : default,
                toAnchor = preset.seeds[toMain],
                hasToEnd = ValidSeed(preset, toPartner),
                toEnd = ValidSeed(preset, toPartner) ? preset.seeds[toPartner] : default,
                chromaFloor = from.chromaFloor,
                hasToVia = true,
                toVia = preset.seeds[toVia],
            });
            EditorUtility.SetDirty(component);
            return IslandJoinResult.Added;
        }

        /// <summary>
        /// 一覧に出す、島の上書きの変更先の色（変更先の基準の種の枠の色）。1 つ目の Renderer が適用先に無い・三角形が外・
        /// 覚えた色に近い種が無い・変更先の種が枠に入っていなければ false（効いていない）
        /// </summary>
        internal static bool IslandTargetColor(RecolorPresetEdit preset, RecolorPresetIslandJoin join, out Color color)
        {
            color = default;
            if (preset?.seeds == null || preset.seedSlots == null || preset.slotColors == null || join.renderer == null) return false;
            if (!PresetCarriers.RangeRenderers(preset).Contains(join.renderer)) return false;
            if (ChartOf(RendererMeshAccess.GetSharedMesh(join.renderer), join.submesh, join.triangle) < 0) return false;
            var seeds = preset.seeds.GetRange(0, Mathf.Min(preset.seeds.Count, RecolorPresetEdit.MaxSeeds));
            int from = PresetSplit.Nearest(join.fromAnchor, seeds, preset.lightnessWeight, preset.chromaWeight, PresetSplit.NearDistance);
            int to = PresetSplit.Nearest(join.hasToVia ? join.toVia : join.toAnchor, seeds, preset.lightnessWeight, preset.chromaWeight, PresetSplit.NearDistance);
            if (from < 0 || to < 0 || to >= preset.seedSlots.Count) return false;
            int slot = preset.seedSlots[to];
            if (slot < 0 || slot >= preset.slotColors.Count) return false;
            color = preset.slotColors[slot];
            return true;
        }

        /// <summary>index 番目の島の上書きを外す（取り消し 1 回で戻る）。番号が外なら false</summary>
        internal static bool RemoveIsland(ClickRecolor component, RecolorPresetEdit preset, int index)
        {
            if (component == null || preset?.islandJoins == null || index < 0 || index >= preset.islandJoins.Count) return false;
            Undo.RecordObject(component, "Tocolo: 同じ色にそろえる指定を外す");
            preset.islandJoins.RemoveAt(index);
            EditorUtility.SetDirty(component);
            return true;
        }

        /// <summary>mesh のサブメッシュ submesh の三角形 triangle の島の番号。無ければ -1</summary>
        internal static int ChartOf(Mesh mesh, int submesh, int triangle)
        {
            if (mesh == null || submesh < 0 || submesh >= mesh.subMeshCount) return -1;
            var table = UvChartDetector.GetOrBuild(mesh, submesh);
            return table == null || triangle < 0 || triangle >= table.chartOfTriangle.Length ? -1 : table.chartOfTriangle[triangle];
        }

        private static bool ValidSeed(RecolorPresetEdit preset, int seed) => seed >= 0 && seed < preset.seeds.Count;

        /// <summary>index 番目の組を外し、枠を分け直す（取り消し 1 回で戻る）。番号が外なら false</summary>
        internal static bool Remove(ClickRecolor component, RecolorPresetEdit preset, int index)
        {
            if (component == null || preset?.joins == null || index < 0 || index >= preset.joins.Count) return false;
            Undo.RecordObject(component, "Tocolo: 同じ色にそろえる指定を外す");
            preset.joins.RemoveAt(index);
            PresetApply.Regroup(component, preset, preset.mergeDistance);
            EditorUtility.SetDirty(component);
            return true;
        }
    }
}
