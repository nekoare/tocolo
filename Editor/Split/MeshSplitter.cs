using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Nekoare.ClickRecolor.Editor.Split
{
    /// <summary>
    /// 「このパーツだけ」の三角形を、元のサブメッシュから外して末尾の新しいサブメッシュへ移したメッシュを作る。
    /// 頂点は変えずインデックスだけ書き換えるので、ボーン・ブレンドシェイプ・境界はそのまま使える
    /// （頂点を複製して重ねる方式だと同じ面を 2 回描き、不透明な面でちらつき・輪郭線の二重化が出る）
    /// </summary>
    internal static class MeshSplitter
    {
        private const int MaxUInt16Vertices = 65535;

        /// <summary>1 つの新しいサブメッシュへ移す三角形（移し元のサブメッシュと、その中のローカル番号）</summary>
        internal readonly struct Move
        {
            public readonly int submesh;
            public readonly IReadOnlyList<int> triangles;

            public Move(int submesh, IReadOnlyList<int> triangles)
            {
                this.submesh = submesh;
                this.triangles = triangles;
            }
        }

        /// <summary>
        /// マテリアル数 materialCount の Renderer で分けられるか。マテリアルがサブメッシュより少ない（描かれないサブメッシュがある）と、
        /// 足したサブメッシュの番号とマテリアルの番号が合わなくなるので分けない
        /// </summary>
        internal static bool CanSplit(Mesh source, int materialCount) =>
            source != null && source.isReadable && source.subMeshCount > 0 && materialCount >= source.subMeshCount;

        /// <summary>
        /// moves[i] の三角形を、番号 firstAppended + i の新しいサブメッシュへ移した複製を返す（呼び出し側の所有）。
        /// マテリアルがサブメッシュより多いときは、余分なマテリアルが今までどおり最後のサブメッシュを描くよう、最後のサブメッシュを複製して数を揃えてから足す。
        /// 同じサブメッシュの moves どうしで三角形が重ならないこと（SplitPlan が保証する）。分けられない・移す三角形が無ければ null
        /// </summary>
        internal static Mesh Split(Mesh source, int materialCount, IReadOnlyList<Move> moves, out int firstAppended)
        {
            firstAppended = -1;
            if (!HasAnyTriangle(source, materialCount, moves)) return null;

            var mesh = Object.Instantiate(source);
            mesh.name = source.name + " (Split)";
            mesh.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                SplitInPlace(mesh, materialCount, moves, out firstAppended);
                return mesh;
            }
            catch
            {
                Object.DestroyImmediate(mesh);
                throw;
            }
        }

        /// <summary>
        /// Split と同じ分け方を、複製せずに mesh そのものへ掛ける（呼び出し側が持っている複製用。重ね貼りの表示用メッシュ）。
        /// 頂点は変えないので、mesh の頂点・サブメッシュの後ろに何か足してあっても、移す三角形の番号は元のメッシュと同じ。分けなかったら false
        /// </summary>
        internal static bool SplitInPlace(Mesh mesh, int materialCount, IReadOnlyList<Move> moves, out int firstAppended)
        {
            firstAppended = -1;
            if (!HasAnyTriangle(mesh, materialCount, moves)) return false;

            int count = mesh.subMeshCount;
            var moved = new Dictionary<int, HashSet<int>>();
            var appended = new List<List<int>>(moves.Count);
            var originals = new Dictionary<int, int[]>();
            foreach (var move in moves)
            {
                var indices = new List<int>();
                appended.Add(indices);
                if (!IsMovable(mesh, move, count)) continue;
                if (!originals.TryGetValue(move.submesh, out var triangles))
                {
                    triangles = mesh.GetTriangles(move.submesh);
                    originals.Add(move.submesh, triangles);
                }
                if (!moved.TryGetValue(move.submesh, out var set))
                {
                    set = new HashSet<int>();
                    moved.Add(move.submesh, set);
                }
                foreach (int t in move.triangles)
                {
                    if (t < 0 || t * 3 + 2 >= triangles.Length || !set.Add(t)) continue;
                    indices.Add(triangles[t * 3]);
                    indices.Add(triangles[t * 3 + 1]);
                    indices.Add(triangles[t * 3 + 2]);
                }
            }

            // baseVertex を外した絶対番号で書き直すので、UInt16 で baseVertex 込みの番号が収まらないメッシュは UInt32 にする
            if (mesh.vertexCount > MaxUInt16Vertices && mesh.indexFormat == IndexFormat.UInt16) SwitchToUInt32(mesh);

            foreach (var pair in moved)
            {
                var triangles = originals[pair.Key];
                var kept = new List<int>(triangles.Length);
                for (int t = 0; t * 3 + 2 < triangles.Length; t++)
                {
                    if (pair.Value.Contains(t)) continue;
                    kept.Add(triangles[t * 3]);
                    kept.Add(triangles[t * 3 + 1]);
                    kept.Add(triangles[t * 3 + 2]);
                }
                mesh.SetTriangles(kept, pair.Key, false);
            }

            firstAppended = PadSubmeshesToMaterialCount(mesh, materialCount);
            mesh.subMeshCount = firstAppended + appended.Count;
            for (int i = 0; i < appended.Count; i++) mesh.SetTriangles(appended[i], firstAppended + i, false);
            return true;
        }

        private static bool IsMovable(Mesh mesh, Move move, int count) =>
            move.submesh >= 0 && move.submesh < count && move.triangles != null && mesh.GetTopology(move.submesh) == MeshTopology.Triangles;

        /// <summary>分けられて、移す三角形が 1 つ以上あるか</summary>
        private static bool HasAnyTriangle(Mesh mesh, int materialCount, IReadOnlyList<Move> moves)
        {
            if (!CanSplit(mesh, materialCount) || moves == null || moves.Count == 0) return false;
            int count = mesh.subMeshCount;
            foreach (var move in moves)
            {
                if (!IsMovable(mesh, move, count)) continue;
                int triangleCount = (int)(mesh.GetIndexCount(move.submesh) / 3);
                foreach (int t in move.triangles)
                {
                    if (t >= 0 && t < triangleCount) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// インデックス形式を UInt32 に変える。切り替えで既存のインデックスが保たれるかは Unity の実装に頼らず、
        /// 全サブメッシュのインデックス（baseVertex を足す前）・トポロジ・baseVertex を退避して書き戻す
        /// </summary>
        private static void SwitchToUInt32(Mesh mesh)
        {
            int count = mesh.subMeshCount;
            var indices = new int[count][];
            var topologies = new MeshTopology[count];
            var baseVertices = new int[count];
            for (int i = 0; i < count; i++)
            {
                indices[i] = mesh.GetIndices(i, false);
                topologies[i] = mesh.GetTopology(i);
                baseVertices[i] = (int)mesh.GetBaseVertex(i);
            }
            mesh.indexFormat = IndexFormat.UInt32;
            mesh.subMeshCount = count;
            for (int i = 0; i < count; i++) mesh.SetIndices(indices[i], topologies[i], i, false, baseVertices[i]);
        }

        /// <summary>
        /// materialCount がサブメッシュ数より多ければ、最後のサブメッシュを複製して数を揃える（DecalOverlayMesh と同じ扱い）。
        /// 新しいサブメッシュを入れ始める番号（揃えた後のサブメッシュ数）を返す
        /// </summary>
        private static int PadSubmeshesToMaterialCount(Mesh mesh, int materialCount)
        {
            int count = mesh.subMeshCount;
            if (materialCount <= count) return count;
            int last = count - 1;
            // 移した後の最後のサブメッシュを複製する（余分なマテリアルが、分けた三角形まで重ね描きしないように）
            var indices = mesh.GetIndices(last, false);
            var topology = mesh.GetTopology(last);
            int baseVertex = (int)mesh.GetBaseVertex(last);
            mesh.subMeshCount = materialCount;
            for (int i = count; i < materialCount; i++) mesh.SetIndices(indices, topology, i, false, baseVertex);
            return materialCount;
        }
    }
}
