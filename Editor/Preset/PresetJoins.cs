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

            Undo.RecordObject(component, "Tocolo: 同じ色にする");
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

            int x = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(uv.x, 1f) * width), 0, width - 1);
            int y = Mathf.Clamp(Mathf.FloorToInt(Mathf.Repeat(uv.y, 1f) * height), 0, height - 1);
            int pixelSeed = map[y * width + x];
            if (pixelSeed >= seedCount) pixelSeed = -1;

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

        /// <summary>index 番目の組を外し、枠を分け直す（取り消し 1 回で戻る）。番号が外なら false</summary>
        internal static bool Remove(ClickRecolor component, RecolorPresetEdit preset, int index)
        {
            if (component == null || preset?.joins == null || index < 0 || index >= preset.joins.Count) return false;
            Undo.RecordObject(component, "Tocolo: 同じ色にするを外す");
            preset.joins.RemoveAt(index);
            PresetApply.Regroup(component, preset, preset.mergeDistance);
            EditorUtility.SetDirty(component);
            return true;
        }
    }
}
