using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Masks;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Split
{
    /// <summary>
    /// プレビューで使う「このパーツだけ」の分けたメッシュ（参照カウント付き）。鍵は (元メッシュ, その形の指紋, マテリアル数, 移す三角形)。
    /// 色のスライダーを動かすたびにノードが作り直されるので、新旧のノードで同じメッシュを共有する
    /// （顔・体のメッシュはブレンドシェイプごと複製するので、毎回作ると 1 回に 1 秒ほど止まる）。誰も使っていないメッシュはその場で破棄する
    /// </summary>
    internal static class SplitMeshCache
    {
        internal readonly struct Key : System.IEquatable<Key>
        {
            private readonly int _meshId;
            private readonly int _fingerprint;
            private readonly int _materialCount;
            private readonly int _movesHash;

            internal Key(Mesh mesh, int materialCount, IReadOnlyList<MeshSplitter.Move> moves)
            {
                _meshId = mesh.GetInstanceID();
                _fingerprint = UvChartDetector.Fingerprint(mesh);
                _materialCount = materialCount;
                _movesHash = HashMoves(moves);
            }

            public bool Equals(Key other) =>
                _meshId == other._meshId && _fingerprint == other._fingerprint
                && _materialCount == other._materialCount && _movesHash == other._movesHash;

            public override bool Equals(object obj) => obj is Key other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    return ((_meshId * 397 ^ _fingerprint) * 397 ^ _materialCount) * 397 ^ _movesHash;
                }
            }
        }

        internal sealed class Entry
        {
            public Key key;
            public Mesh mesh;
            /// <summary>分ける前のメッシュ</summary>
            public Mesh source;
            /// <summary>分けたときのマテリアル数（MeshSplitter.Split の materialCount）</summary>
            public int materialCount;
            /// <summary>移した三角形（呼び出し側の一覧を写したもの。重ね貼りのプレビューが同じ分け方を自分の表示用メッシュに掛ける）</summary>
            public IReadOnlyList<MeshSplitter.Move> moves;
            /// <summary>足したサブメッシュの最初の番号（MeshSplitter.Split の firstAppended）</summary>
            public int firstAppended;
            public int refCount;
        }

        private static readonly Dictionary<Key, Entry> s_entries = new Dictionary<Key, Entry>();

        /// <summary>キャッシュ中の件数（テスト用）</summary>
        internal static int Count => s_entries.Count;

        /// <summary>分けたメッシュを借りる（無ければ作る）。分けられなければ null</summary>
        internal static Entry Acquire(Mesh source, int materialCount, IReadOnlyList<MeshSplitter.Move> moves)
        {
            if (source == null) return null;
            var key = new Key(source, materialCount, moves);
            if (s_entries.TryGetValue(key, out var entry) && entry.mesh != null)
            {
                entry.refCount++;
                return entry;
            }
            var mesh = MeshSplitter.Split(source, materialCount, moves, out int firstAppended);
            if (mesh == null) return null;
            entry = new Entry
            {
                key = key, mesh = mesh, source = source, materialCount = materialCount, moves = CopyMoves(moves),
                firstAppended = firstAppended, refCount = 1,
            };
            s_entries[key] = entry;
            return entry;
        }

        /// <summary>mesh がこのキャッシュの分けたメッシュ（使用中）なら、その記録を返す</summary>
        internal static bool TryFind(Mesh mesh, out Entry entry)
        {
            entry = null;
            if (mesh == null) return false;
            foreach (var candidate in s_entries.Values)
            {
                if (candidate.mesh != mesh) continue;
                entry = candidate;
                return true;
            }
            return false;
        }

        private static List<MeshSplitter.Move> CopyMoves(IReadOnlyList<MeshSplitter.Move> moves)
        {
            var result = new List<MeshSplitter.Move>(moves.Count);
            foreach (var move in moves) result.Add(new MeshSplitter.Move(move.submesh, new List<int>(move.triangles)));
            return result;
        }

        /// <summary>参照を 1 つ減らし、0 になったらメッシュを破棄する</summary>
        internal static void Release(Entry entry)
        {
            if (entry == null || entry.refCount <= 0) return;
            entry.refCount--;
            if (entry.refCount > 0) return;
            if (s_entries.TryGetValue(entry.key, out var current) && ReferenceEquals(current, entry)) s_entries.Remove(entry.key);
            if (entry.mesh != null) Object.DestroyImmediate(entry.mesh);
            entry.mesh = null;
        }

        /// <summary>
        /// キャッシュを空にする。destroyInUse なら使用中のメッシュも破棄する（ドメインリロード前）。
        /// false なら外すだけで、持っているノードの Release で破棄される
        /// </summary>
        internal static void Clear(bool destroyInUse)
        {
            if (destroyInUse)
            {
                foreach (var entry in s_entries.Values)
                {
                    if (entry.mesh != null) Object.DestroyImmediate(entry.mesh);
                    entry.mesh = null;
                }
            }
            s_entries.Clear();
        }

        private static int HashMoves(IReadOnlyList<MeshSplitter.Move> moves)
        {
            unchecked
            {
                int h = 17;
                if (moves == null) return h;
                foreach (var move in moves)
                {
                    h = h * 31 + move.submesh;
                    if (move.triangles == null) continue;
                    h = h * 31 + move.triangles.Count;
                    foreach (int t in move.triangles) h = h * 31 + t;
                }
                return h;
            }
        }
    }
}
