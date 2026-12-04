using System.Collections.Generic;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Pipeline
{
    /// <summary>
    /// 位置マップ・毛先マップに描く三角形の絞り込み（「このパーツだけ」で分けたテクスチャ用）。
    /// 同じ UV を使うパーツをまとめて描くと、地図の同じ画素に後から描いたパーツの位置が残り、分けたパーツのグラデーションが別のパーツの位置で決まってしまう。
    /// 分けたパーツのテクスチャはその三角形だけ（include）、元のテクスチャは分けた三角形を除いて（exclude）描く。
    /// 三角形の番号はサブメッシュ内（SplitPlan.triangles と同じ）
    /// </summary>
    internal sealed class TriangleFilter
    {
        private readonly Dictionary<(Renderer renderer, int submesh), HashSet<int>> _triangles;
        /// <summary>true なら _triangles の三角形だけ描く、false なら _triangles の三角形を除いて描く</summary>
        private readonly bool _include;

        /// <summary>キャッシュの鍵に畳む値（中身から作る。同じ絞り込みなら同じ値）</summary>
        public int Hash { get; }

        private TriangleFilter(Dictionary<(Renderer, int), HashSet<int>> triangles, bool include)
        {
            _triangles = triangles;
            _include = include;
            Hash = ComputeHash();
        }

        /// <summary>triangles の三角形だけ描く。triangles が空なら null（絞り込まない）</summary>
        internal static TriangleFilter Only(Dictionary<(Renderer, int), HashSet<int>> triangles) =>
            triangles != null && triangles.Count > 0 ? new TriangleFilter(triangles, include: true) : null;

        /// <summary>triangles の三角形を除いて描く。triangles が空なら null（絞り込まない）</summary>
        internal static TriangleFilter Except(Dictionary<(Renderer, int), HashSet<int>> triangles) =>
            triangles != null && triangles.Count > 0 ? new TriangleFilter(triangles, include: false) : null;

        /// <summary>
        /// (renderer, submesh) の描き方。false なら描かない。true で subset が null ならサブメッシュ全体、そうでなければ subset の三角形だけ
        /// （all はサブメッシュの三角形の並び。subset はそこから選んだ並び）
        /// </summary>
        internal bool TrySelect(Renderer renderer, int submesh, int[] all, out int[] subset)
        {
            subset = null;
            bool listed = _triangles.TryGetValue((renderer, submesh), out var set);
            if (_include)
            {
                if (!listed) return false;
            }
            else if (!listed)
            {
                return true;
            }

            var result = new List<int>(_include ? set.Count * 3 : all.Length);
            for (int t = 0; t * 3 + 2 < all.Length; t++)
            {
                if (set.Contains(t) != _include) continue;
                result.Add(all[t * 3]);
                result.Add(all[t * 3 + 1]);
                result.Add(all[t * 3 + 2]);
            }
            if (result.Count == 0) return false;
            subset = result.ToArray();
            return true;
        }

        /// <summary>
        /// mesh の頂点と UV0 だけを写し、triangles を 1 つのサブメッシュにした描画用のメッシュ（呼び出し側の所有。DestroyImmediate で破棄）。
        /// 位置マップのシェーダーは POSITION と TEXCOORD0 しか読まないので、ほかは写さない
        /// </summary>
        internal static Mesh SubsetMesh(Mesh mesh, int[] triangles)
        {
            var subset = new Mesh { hideFlags = HideFlags.HideAndDontSave, indexFormat = mesh.indexFormat };
            subset.vertices = mesh.vertices;
            subset.uv = mesh.uv;
            subset.SetTriangles(triangles, 0, calculateBounds: false);
            return subset;
        }

        private static int Mix(int value)
        {
            unchecked
            {
                uint x = (uint)value * 0x9E3779B1u;
                x ^= x >> 15;
                x *= 0x85EBCA6Bu;
                x ^= x >> 13;
                return (int)x;
            }
        }

        private int ComputeHash()
        {
            unchecked
            {
                int h = _include ? 17 : 19;
                // 並び順に左右されないよう、組ごとの値を足し合わせる
                foreach (var pair in _triangles)
                {
                    int g = (pair.Key.renderer != null ? pair.Key.renderer.GetInstanceID() : 0) * 31 + pair.Key.submesh;
                    int t = pair.Value.Count;
                    // 三角形ごとに値をよく混ぜてから足す（番号そのものを足すと、個数と番号の和が同じ別の集合が同じ値になりキャッシュを取り違える）
                    foreach (int triangle in pair.Value) t += Mix(triangle);
                    h += g * 397 ^ t;
                }
                return h;
            }
        }
    }
}
