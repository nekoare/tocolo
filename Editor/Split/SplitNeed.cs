using System.Collections.Generic;
using System.Text;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.Picking;
using Nekoare.ClickRecolor.Editor.Pipeline;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Split
{
    /// <summary>
    /// 「このパーツだけ」の編集を本当に分ける必要があるか。分けずに元のテクスチャへ掛けたときに色が付く UV の範囲を、
    /// 選んでいない三角形（同じテクスチャをメインに使う全スロット）が使っていなければ、分けなくても見た目は同じなので分けない
    /// （マテリアル・テクスチャ・メッシュの複製が増えるだけになる）。
    ///
    /// 色が付く範囲は、種の編集（UV アイランド・色）では種のチャート全体、箱では選んだ三角形。
    /// 種の編集で選んだ三角形だけにしないのは、分けない編集はチャート全体に掛かるため（左右が UV の辺でつながった 1 つのチャートだと、
    /// UV が重なっていなくても反対側まで塗られる）。
    /// UV はマス目で比べ、1 マス太らせる。迷うとき（UV が 0〜1 の外・メッシュが読めない・スロットが見つからない）は分ける側にする
    /// </summary>
    internal static class SplitNeed
    {
        /// <summary>
        /// UV を比べるマス目の細かさ（1 辺）。1 マスは 4K のテクスチャで 4 画素・2K で 2 画素。太らせる 1 マスは UV の丸めの分。
        /// 粗くすると近くの別の島まで「重なる」になり、重なっていないのに分けてマテリアル枠が増える
        /// </summary>
        internal const int Resolution = 1024;

        /// <summary>UV が 0〜1 をはみ出しても範囲内とみなす幅（書き出しの丸め誤差の分）</summary>
        private const float UvMargin = 1e-4f;

        /// <summary>保持する判定結果の数の上限</summary>
        internal const int Capacity = 32;

        // 末尾ほど最近使ったもの（LRU）
        private static readonly List<(string key, bool needed)> s_entries = new List<(string, bool)>();

        /// <summary>キャッシュ中の件数（テスト用）</summary>
        internal static int Count => s_entries.Count;

        /// <summary>判定結果のキャッシュを消す（RecolorPreview.ClearCaches から呼ぶ）</summary>
        internal static void ClearCache() => s_entries.Clear();

        /// <summary>
        /// edit（「このパーツだけ」の編集）を分ける必要があるか。selected はその編集で移す三角形（SplitSelection.Collect の結果）、
        /// renderers は元のテクスチャを掛ける Renderer（ここから同じテクスチャを使うスロットを集める）
        /// </summary>
        internal static bool IsNeeded(
            RecolorEdit edit, Dictionary<(Renderer renderer, int submesh), HashSet<int>> selected, IReadOnlyList<Renderer> renderers)
        {
            if (edit == null || selected == null || edit.sourceTexture == null) return true;
            // 選べた三角形が無い（種の Renderer が非アクティブでプレビューの担当外・チャート表が取れない等）なら分ける側にする。
            // 「分けなくていい」にすると分けない編集として元のテクスチャに掛かり、同じ UV を使う別のパーツまで色が変わる。
            // 分ける側なら、移す三角形が無いのでこの担当範囲では掛からない
            if (!HasAnyTriangle(selected)) return true;
            var slots = PositionMap.CollectSlots(renderers, edit.sourceTexture);
            bool wholeCharts = edit.mode != SelectionMode.Box;
            string key = KeyOf(edit.sourceTexture, wholeCharts, selected, slots);
            for (int i = 0; i < s_entries.Count; i++)
            {
                if (s_entries[i].key != key) continue;
                var hit = s_entries[i];
                s_entries.RemoveAt(i);
                s_entries.Add(hit);
                return hit.needed;
            }

            bool needed = Compute(wholeCharts, selected, slots);
            s_entries.Add((key, needed));
            while (s_entries.Count > Capacity) s_entries.RemoveAt(0);
            return needed;
        }

        private static bool HasAnyTriangle(Dictionary<(Renderer renderer, int submesh), HashSet<int>> selected)
        {
            foreach (var set in selected.Values)
            {
                if (set != null && set.Count > 0) return true;
            }
            return false;
        }

        private static bool Compute(
            bool wholeCharts, Dictionary<(Renderer renderer, int submesh), HashSet<int>> selected, List<PositionMap.Slot> slots)
        {
            var meshes = new Dictionary<Mesh, (Vector2[] uv, Dictionary<int, int[]> triangles)>();
            var painted = new bool[Resolution * Resolution];
            foreach (var pair in selected)
            {
                if (!TryFindSlot(slots, pair.Key.renderer, pair.Key.submesh, out var slot)) return true;
                if (!TryGetMeshData(meshes, slot, out var uv, out var triangles)) return true;
                foreach (int t in AffectedTriangles(slot, triangles, pair.Value, wholeCharts))
                {
                    if (!Paint(painted, Corners(uv, triangles, t, slot))) return true;
                }
            }
            painted = Dilate(painted);

            foreach (var slot in slots)
            {
                if (!TryGetMeshData(meshes, slot, out var uv, out var triangles)) return true;
                selected.TryGetValue((slot.renderer, slot.submesh), out var chosen);
                for (int t = 0; t < triangles.Length / 3; t++)
                {
                    if (chosen != null && chosen.Contains(t)) continue;
                    if (Touches(painted, Corners(uv, triangles, t, slot))) return true;
                }
            }
            return false;
        }

        /// <summary>分けずに掛けたとき色が付く三角形: 種の編集なら選んだ三角形のチャートの全三角形、箱なら選んだ三角形そのもの</summary>
        private static IEnumerable<int> AffectedTriangles(PositionMap.Slot slot, int[] triangles, HashSet<int> chosen, bool wholeCharts)
        {
            if (!wholeCharts) return chosen;
            var table = UvChartDetector.GetOrBuild(RendererMeshAccess.GetSharedMesh(slot.renderer), slot.submesh);
            int count = triangles.Length / 3;
            // チャート表が引けなければ全三角形を塗る（分ける側に倒れる）
            if (table == null || table.chartOfTriangle.Length != count)
            {
                var all = new List<int>(count);
                for (int t = 0; t < count; t++) all.Add(t);
                return all;
            }
            var charts = new HashSet<int>();
            foreach (int t in chosen)
            {
                if (t >= 0 && t < count) charts.Add(table.chartOfTriangle[t]);
            }
            var result = new List<int>();
            for (int t = 0; t < count; t++)
            {
                if (charts.Contains(table.chartOfTriangle[t])) result.Add(t);
            }
            return result;
        }

        private static bool TryFindSlot(List<PositionMap.Slot> slots, Renderer renderer, int submesh, out PositionMap.Slot slot)
        {
            foreach (var s in slots)
            {
                if (s.renderer == renderer && s.submesh == submesh)
                {
                    slot = s;
                    return true;
                }
            }
            slot = default;
            return false;
        }

        private static bool TryGetMeshData(
            Dictionary<Mesh, (Vector2[] uv, Dictionary<int, int[]> triangles)> meshes, PositionMap.Slot slot,
            out Vector2[] uv, out int[] triangles)
        {
            uv = null;
            triangles = null;
            var mesh = RendererMeshAccess.GetSharedMesh(slot.renderer);
            if (mesh == null || !mesh.isReadable) return false;
            if (slot.submesh < 0 || slot.submesh >= mesh.subMeshCount || mesh.GetTopology(slot.submesh) != MeshTopology.Triangles) return false;
            if (!meshes.TryGetValue(mesh, out var data))
            {
                data = (mesh.uv, new Dictionary<int, int[]>());
                meshes.Add(mesh, data);
            }
            if (data.uv == null || data.uv.Length != mesh.vertexCount) return false;
            if (!data.triangles.TryGetValue(slot.submesh, out triangles))
            {
                triangles = mesh.GetTriangles(slot.submesh);
                data.triangles.Add(slot.submesh, triangles);
            }
            uv = data.uv;
            return true;
        }

        /// <summary>三角形 t の 3 頂点のテクスチャ座標（マテリアルの Tiling/Offset を掛けたもの）</summary>
        private static (Vector2 a, Vector2 b, Vector2 c) Corners(Vector2[] uv, int[] triangles, int t, PositionMap.Slot slot) =>
            (ToTexture(uv[triangles[t * 3]], slot), ToTexture(uv[triangles[t * 3 + 1]], slot), ToTexture(uv[triangles[t * 3 + 2]], slot));

        private static Vector2 ToTexture(Vector2 uv, PositionMap.Slot slot) => Vector2.Scale(uv, slot.uvScale) + slot.uvOffset;

        /// <summary>三角形の掛かるマスを塗る。UV が 0〜1 の外なら false（どこに色が付くか決めきれない）</summary>
        internal static bool Paint(bool[] grid, (Vector2 a, Vector2 b, Vector2 c) corners)
        {
            if (!InRange(corners)) return false;
            ForEachCell(corners, cell =>
            {
                grid[cell] = true;
                return false;
            });
            return true;
        }

        /// <summary>三角形の掛かるマスに塗ったマスがあるか。UV が 0〜1 の外なら true（重なっていないと言い切れない）</summary>
        internal static bool Touches(bool[] grid, (Vector2 a, Vector2 b, Vector2 c) corners)
        {
            if (!InRange(corners)) return true;
            return ForEachCell(corners, cell => grid[cell]);
        }

        private static bool InRange((Vector2 a, Vector2 b, Vector2 c) t) => InRange(t.a) && InRange(t.b) && InRange(t.c);

        private static bool InRange(Vector2 p) =>
            p.x >= -UvMargin && p.x <= 1f + UvMargin && p.y >= -UvMargin && p.y <= 1f + UvMargin;

        /// <summary>
        /// 三角形の掛かるマス（中心が三角形の内側にあるマスと、頂点のあるマス）ごとに visit を呼ぶ。visit が true を返したら止めて true。
        /// 頂点のマスも入れるのは、マスより小さい三角形が中心を 1 つも含まないことがあるため
        /// </summary>
        private static bool ForEachCell((Vector2 a, Vector2 b, Vector2 c) t, System.Func<int, bool> visit)
        {
            var a = t.a * Resolution;
            var b = t.b * Resolution;
            var c = t.c * Resolution;
            if (visit(CellOf(a)) || visit(CellOf(b)) || visit(CellOf(c))) return true;

            int minX = Clamp(Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x))));
            int maxX = Clamp(Mathf.FloorToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x))));
            int minY = Clamp(Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y))));
            int maxY = Clamp(Mathf.FloorToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y))));
            float area = Cross(a, b, c);
            if (Mathf.Abs(area) < 1e-12f) return false;
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    float w0 = Cross(b, c, p), w1 = Cross(c, a, p), w2 = Cross(a, b, p);
                    // 巻き順に依らず、3 つの符号がそろえば内側（辺の上も含む）
                    bool inside = area > 0 ? (w0 >= 0 && w1 >= 0 && w2 >= 0) : (w0 <= 0 && w1 <= 0 && w2 <= 0);
                    if (inside && visit(y * Resolution + x)) return true;
                }
            }
            return false;
        }

        private static float Cross(Vector2 a, Vector2 b, Vector2 p) => (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);

        private static int CellOf(Vector2 p) => Clamp(Mathf.FloorToInt(p.y)) * Resolution + Clamp(Mathf.FloorToInt(p.x));

        private static int Clamp(int v) => v < 0 ? 0 : v >= Resolution ? Resolution - 1 : v;

        /// <summary>塗ったマスを上下左右斜めに 1 マス太らせる（隣り合うマスの境目の丸めの分）</summary>
        private static bool[] Dilate(bool[] grid)
        {
            var result = new bool[grid.Length];
            for (int y = 0; y < Resolution; y++)
            {
                for (int x = 0; x < Resolution; x++)
                {
                    if (!grid[y * Resolution + x]) continue;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = y + dy;
                        if (ny < 0 || ny >= Resolution) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx;
                            if (nx >= 0 && nx < Resolution) result[ny * Resolution + nx] = true;
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>判定を決めるもの: テクスチャ・範囲の取り方・選んだ三角形・スロット（メッシュの形と Tiling/Offset）</summary>
        private static string KeyOf(
            Texture2D texture, bool wholeCharts, Dictionary<(Renderer renderer, int submesh), HashSet<int>> selected,
            List<PositionMap.Slot> slots)
        {
            var builder = new StringBuilder();
            builder.Append(texture.GetInstanceID()).Append(wholeCharts ? 'c' : 'b');
            var keys = new List<(Renderer renderer, int submesh)>(selected.Keys);
            keys.Sort((x, y) => x.renderer.GetInstanceID() != y.renderer.GetInstanceID()
                ? x.renderer.GetInstanceID().CompareTo(y.renderer.GetInstanceID())
                : x.submesh.CompareTo(y.submesh));
            foreach (var k in keys)
            {
                var set = selected[k];
                // 順序に依らない畳み方（HashSet の列挙順は決まっていない）
                long sum = 0, squares = 0;
                foreach (int t in set)
                {
                    sum += t;
                    squares += (long)t * t;
                }
                builder.Append("|s").Append(k.renderer != null ? k.renderer.GetInstanceID() : 0).Append(',').Append(k.submesh)
                    .Append(',').Append(set.Count).Append(',').Append(sum).Append(',').Append(squares);
            }
            foreach (var slot in slots)
            {
                var mesh = RendererMeshAccess.GetSharedMesh(slot.renderer);
                builder.Append("|u").Append(slot.renderer.GetInstanceID()).Append(',').Append(slot.submesh)
                    .Append(',').Append(mesh != null ? mesh.GetInstanceID() : 0).Append(',').Append(UvChartDetector.Fingerprint(mesh))
                    .Append(',').Append(slot.uvScale.x).Append(',').Append(slot.uvScale.y)
                    .Append(',').Append(slot.uvOffset.x).Append(',').Append(slot.uvOffset.y);
            }
            return builder.ToString();
        }
    }
}
