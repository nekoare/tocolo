using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Decal;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.Picking;
using Nekoare.ClickRecolor.Editor.Pipeline;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Split
{
    /// <summary>
    /// 「このパーツだけ」（RecolorEdit.separatePart）で別のサブメッシュへ移す三角形を、編集の種・箱から求める。
    /// 三角形の番号はサブメッシュ内ローカル（RecolorEdit.seedTriangle と同じ）。
    ///
    /// パーツ・色（つながり／パーツ内）では、種の UV チャートのうち種と 3D でつながっている三角形を選ぶ。
    /// チャートだけで選ばないのは、左右で同じ UV を使うパーツが UV の辺を共有して 1 つのチャートにまとまるため（UvTwinDetector）。
    /// 3D のつながりは頂点の番号ではなく位置で見る（硬い辺の法線で頂点が分かれていても同じパーツにする）
    /// </summary>
    internal static class SplitSelection
    {
        /// <summary>頂点の位置を同一視する細かさ（1e-5 単位）。左右対称の中心線でたまたま近い別パーツをつながないよう細かめにする</summary>
        private const float PositionQuant = 100000f;

        /// <summary>
        /// 分けられる影響範囲か。テクスチャ全体・アバター全体・テクスチャの残りは「どのパーツか」が無いので分けない
        /// </summary>
        internal static bool CanSeparate(RecolorEdit edit)
        {
            if (edit == null || edit.wholeTexture) return false;
            switch (edit.mode)
            {
                case SelectionMode.Island:
                case SelectionMode.Box:
                    return true;
                case SelectionMode.Color:
                    return edit.scope == ColorScope.Contiguous || edit.scope == ColorScope.Island;
                default:
                    return false;
            }
        }

        /// <summary>このパーツだけが ON で、分けられる影響範囲の編集か</summary>
        internal static bool IsSeparating(RecolorEdit edit) => edit != null && edit.separatePart && CanSeparate(edit);

        /// <summary>
        /// edit で移す三角形を (Renderer, サブメッシュ) ごとに返す。分けない編集・何も選べないときは空。
        /// renderers は箱の中で調べる Renderer（除外リストを外したもの）、root は箱の基準（対象ルート）。種の編集では使わない
        /// </summary>
        internal static Dictionary<(Renderer renderer, int submesh), HashSet<int>> Collect(
            RecolorEdit edit, Transform root, IReadOnlyList<Renderer> renderers)
        {
            if (!IsSeparating(edit)) return new Dictionary<(Renderer, int), HashSet<int>>();
            return CollectParts(edit, root, renderers);
        }

        /// <summary>
        /// 「このパーツだけ」を ON にしたら移す三角形（Collect と同じ選び方。separatePart は見ない）。
        /// OFF の編集で「分けたら意味があるか」を調べるのに使う。分けられない影響範囲なら空
        /// </summary>
        internal static Dictionary<(Renderer renderer, int submesh), HashSet<int>> CollectParts(
            RecolorEdit edit, Transform root, IReadOnlyList<Renderer> renderers)
        {
            var result = new Dictionary<(Renderer, int), HashSet<int>>();
            if (edit == null || !CanSeparate(edit)) return result;

            if (edit.mode == SelectionMode.Box)
            {
                CollectBox(edit, root, renderers, result);
                return result;
            }

            AddSeed(result, edit.seedRenderer, edit.seedSubmesh, edit.seedTriangle);
            if (edit.extraSeeds != null)
            {
                foreach (var seed in edit.extraSeeds)
                {
                    if (seed != null) AddSeed(result, seed.renderer, seed.submesh, seed.triangle);
                }
            }
            return result;
        }

        private static void AddSeed(Dictionary<(Renderer, int), HashSet<int>> result, Renderer renderer, int submesh, int triangle)
        {
            var mesh = RendererMeshAccess.GetSharedMesh(renderer);
            var table = UvChartDetector.GetOrBuild(mesh, submesh);
            if (table == null || triangle < 0 || triangle >= table.chartOfTriangle.Length) return;

            if (!result.TryGetValue((renderer, submesh), out var set))
            {
                set = new HashSet<int>();
                result.Add((renderer, submesh), set);
            }
            CollectConnectedInChart(mesh.vertices, mesh.GetTriangles(submesh), table.chartOfTriangle, triangle, set);
        }

        /// <summary>
        /// seedTriangle と同じチャートにあり、位置の同じ頂点をたどって 3D でつながっている三角形を result に足す（seedTriangle 自身も含む）
        /// </summary>
        internal static void CollectConnectedInChart(
            Vector3[] vertices, int[] triangles, int[] chartOfTriangle, int seedTriangle, HashSet<int> result)
        {
            int triangleCount = triangles.Length / 3;
            if (seedTriangle < 0 || seedTriangle >= triangleCount) return;
            int chart = chartOfTriangle[seedTriangle];

            // 位置 → その位置の頂点を持つ同じチャートの三角形
            var trianglesAt = new Dictionary<(int, int, int), List<int>>();
            for (int t = 0; t < triangleCount; t++)
            {
                if (chartOfTriangle[t] != chart) continue;
                for (int k = 0; k < 3; k++)
                {
                    var key = PositionKey(vertices[triangles[t * 3 + k]]);
                    if (!trianglesAt.TryGetValue(key, out var list))
                    {
                        list = new List<int>(6);
                        trianglesAt.Add(key, list);
                    }
                    list.Add(t);
                }
            }

            var visited = new HashSet<int> { seedTriangle };
            var queue = new Queue<int>();
            queue.Enqueue(seedTriangle);
            while (queue.Count > 0)
            {
                int t = queue.Dequeue();
                result.Add(t);
                for (int k = 0; k < 3; k++)
                {
                    foreach (int neighbor in trianglesAt[PositionKey(vertices[triangles[t * 3 + k]])])
                    {
                        if (visited.Add(neighbor)) queue.Enqueue(neighbor);
                    }
                }
            }
        }

        /// <summary>(メッシュ, サブメッシュ) → 三角形ごとのパーツ番号（PartOf）。上限を超えたら全部捨てる</summary>
        private static readonly Dictionary<(int meshId, int submesh), int[]> s_partTables = new Dictionary<(int, int), int[]>();
        private const int PartTableCapacity = 32;

        /// <summary>
        /// mesh のサブメッシュ submesh の三角形 triangle のパーツ番号: 同じチャートで、位置の同じ頂点をたどって 3D でつながる三角形が同じ番号
        /// （CollectConnectedInChart で集まる範囲と同じ）。同じ UV を使う別のパーツは同じチャートでも別の番号になる。取れなければ −1
        /// </summary>
        internal static int PartOf(Mesh mesh, int submesh, int triangle)
        {
            if (mesh == null || triangle < 0) return -1;
            var key = (mesh.GetInstanceID(), submesh);
            if (!s_partTables.TryGetValue(key, out var parts))
            {
                parts = BuildPartTable(mesh, submesh);
                if (s_partTables.Count >= PartTableCapacity) s_partTables.Clear();
                s_partTables[key] = parts;
            }
            return parts != null && triangle < parts.Length ? parts[triangle] : -1;
        }

        /// <summary>PartOf の表を捨てる（RecolorPreview.ClearCaches から呼ぶ。メッシュの差し替え・再インポートに追従させる）</summary>
        internal static void ClearPartTables() => s_partTables.Clear();

        private static int[] BuildPartTable(Mesh mesh, int submesh)
        {
            var table = UvChartDetector.GetOrBuild(mesh, submesh);
            if (table == null || !mesh.isReadable) return null;
            var vertices = mesh.vertices;
            var triangles = mesh.GetTriangles(submesh);
            int count = Mathf.Min(triangles.Length / 3, table.chartOfTriangle.Length);
            var parent = new int[count];
            for (int t = 0; t < count; t++) parent[t] = t;

            int Find(int t)
            {
                while (parent[t] != t)
                {
                    parent[t] = parent[parent[t]];
                    t = parent[t];
                }
                return t;
            }

            // 同じチャートで同じ位置の頂点を持つ三角形どうしをつなぐ
            var firstAt = new Dictionary<(int chart, (int, int, int) position), int>();
            for (int t = 0; t < count; t++)
            {
                for (int k = 0; k < 3; k++)
                {
                    var key = (table.chartOfTriangle[t], PositionKey(vertices[triangles[t * 3 + k]]));
                    if (!firstAt.TryGetValue(key, out int other))
                    {
                        firstAt.Add(key, t);
                        continue;
                    }
                    int a = Find(t), b = Find(other);
                    if (a != b) parent[a] = b;
                }
            }
            var result = new int[count];
            for (int t = 0; t < count; t++) result[t] = Find(t);
            return result;
        }

        private static (int, int, int) PositionKey(Vector3 p) =>
            (Mathf.RoundToInt(p.x * PositionQuant), Mathf.RoundToInt(p.y * PositionQuant), Mathf.RoundToInt(p.z * PositionQuant));

        /// <summary>
        /// 箱の中: 編集のテクスチャをメインに持つスロットのうち、今のポーズで箱と交わる三角形（DecalProjection.TriangleTouchesBox と同じ判定）
        /// </summary>
        private static void CollectBox(
            RecolorEdit edit, Transform root, IReadOnlyList<Renderer> renderers, Dictionary<(Renderer, int), HashSet<int>> result)
        {
            if (root == null || renderers == null || edit.sourceTexture == null) return;
            var half = new Vector3(Mathf.Abs(edit.boxSize.x), Mathf.Abs(edit.boxSize.y), Mathf.Abs(edit.boxSize.z)) * 0.5f;
            var rootToBox = BoxMaskBuilder.RootToBox(edit.boxPosition, edit.boxRotation) * root.worldToLocalMatrix;

            var slotsOf = new Dictionary<Renderer, List<int>>();
            foreach (var slot in PositionMap.CollectSlots(renderers, edit.sourceTexture))
            {
                if (!slotsOf.TryGetValue(slot.renderer, out var submeshes))
                {
                    submeshes = new List<int>();
                    slotsOf.Add(slot.renderer, submeshes);
                }
                if (!submeshes.Contains(slot.submesh)) submeshes.Add(slot.submesh);
            }

            foreach (var pair in slotsOf)
            {
                if (!MeshRaycaster.TryGetMeshData(pair.Key, out var mesh, out var localToWorld, out bool ownsMesh)) continue;
                try
                {
                    if (!mesh.isReadable) continue;
                    var toBox = rootToBox * localToWorld;
                    var source = mesh.vertices;
                    var inBox = new Vector3[source.Length];
                    for (int i = 0; i < source.Length; i++) inBox[i] = toBox.MultiplyPoint3x4(source[i]);

                    foreach (int submesh in pair.Value)
                    {
                        if (submesh < 0 || submesh >= mesh.subMeshCount || mesh.GetTopology(submesh) != MeshTopology.Triangles) continue;
                        var set = new HashSet<int>();
                        CollectTouchingBox(inBox, mesh.GetTriangles(submesh), half, set);
                        if (set.Count > 0) result[(pair.Key, submesh)] = set;
                    }
                }
                finally
                {
                    if (ownsMesh && mesh != null) Object.DestroyImmediate(mesh);
                }
            }
        }

        /// <summary>箱のローカルに移した頂点で、箱（中心原点・半分の大きさ half）と交わる三角形を result に足す</summary>
        internal static void CollectTouchingBox(Vector3[] verticesInBox, int[] triangles, Vector3 half, HashSet<int> result)
        {
            for (int t = 0; t < triangles.Length / 3; t++)
            {
                var v0 = verticesInBox[triangles[t * 3]];
                var v1 = verticesInBox[triangles[t * 3 + 1]];
                var v2 = verticesInBox[triangles[t * 3 + 2]];
                if (DecalProjection.TriangleTouchesBox(v0, v1, v2, half)) result.Add(t);
            }
        }
    }
}
