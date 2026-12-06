using System.Collections.Generic;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Pipeline
{
    /// <summary>
    /// 房のどこを毛先とするかの基準: てっぺん（点）から一番遠い所か、向きへ一番進んだ所。座標系は TipDistance.Compute の positions と同じ
    /// </summary>
    internal readonly struct TipReference : System.IEquatable<TipReference>
    {
        private readonly bool _byDirection;

        /// <summary>てっぺんの位置、または長さ 1 の向き</summary>
        private readonly Vector3 _value;

        private TipReference(bool byDirection, Vector3 value)
        {
            _byDirection = byDirection;
            _value = value;
        }

        internal static TipReference FromTop(Vector3 top) => new TipReference(false, top);

        internal static TipReference Toward(Vector3 direction) => new TipReference(true, UnitDirection(direction));

        /// <summary>長さ 1 にした向き。長さ 0 の向きは真下として扱う（向きが決まらないと房の全部の頂点が毛先になる）</summary>
        internal static Vector3 UnitDirection(Vector3 direction)
        {
            var unit = direction.normalized;
            return unit.sqrMagnitude > 0.5f ? unit : Vector3.down;
        }

        internal static TipReference Of(RecolorEdit edit) =>
            edit.gradientTipMode == GradientTipMode.Direction ? Toward(DirectionOf(edit.gradientTipRotation)) : FromTop(edit.gradientTipTop);

        /// <summary>毛先の向きの回転（RecolorEdit.gradientTipRotation）が指す向き。回転なしが真下。値が入っていない回転（全部 0）も真下になる</summary>
        internal static Vector3 DirectionOf(Quaternion rotation) => Quaternion.Normalize(rotation) * Vector3.down;

        /// <summary>direction を指す毛先の向きの回転（真下からの最短の回転）</summary>
        internal static Quaternion RotationToward(Vector3 direction) => Quaternion.FromToRotation(Vector3.down, UnitDirection(direction));

        /// <summary>毛先らしさ（m）。房の中でこれが一番大きい所が毛先。向きのときは負にもなる</summary>
        internal float TipScore(Vector3 position) => _byDirection ? Vector3.Dot(position, _value) : Vector3.Distance(position, _value);

        public bool Equals(TipReference other) => _byDirection == other._byDirection && _value == other._value;

        public override bool Equals(object obj) => obj is TipReference other && Equals(other);

        public override int GetHashCode()
        {
            unchecked { return _value.GetHashCode() * 397 ^ (_byDirection ? 1 : 0); }
        }
    }

    /// <summary>
    /// グラデーション「毛先から」の頂点ごとの値: 毛先からの距離（面に沿った最短距離、m）と、その頂点が属する房の長さ（m）。
    /// 房 = 三角形でつながった頂点のまとまり（同じ位置の頂点は 1 つとみなす）。
    /// 毛先 = 房の中で毛先らしさ（TipReference.TipScore）が一番大きい頂点と、それより TipBand 以内しか小さくない頂点。
    /// それに加えて、房の途中から分かれた束の先（BranchTips）。房に 1 か所だけだと、長い束とつながった短い束の先に色が入らない。
    /// 房の長さ = 房の中の毛先からの距離の最大。束ごとの長さにしないのは、束の境目で長さが変わると % 指定の色に段が出るため
    /// </summary>
    internal static class TipDistance
    {
        /// <summary>
        /// 毛先とみなす幅（m）。毛先の縁は幅のある辺なので、一番遠い 1 点だけから測ると縁の反対側が「毛先から幅ぶん離れた所」になる
        /// </summary>
        internal const float TipBand = 0.005f;

        /// <summary>
        /// 房の途中から分かれた束の先を毛先とみなすのに要る、分かれ目からの深さ（m）。
        /// 浅くすると髪のうねりや裾の小さなぎざぎざまで毛先になり、途中に毛先の色の点が出る。深くすると短い束の先が毛先にならない
        /// </summary>
        internal const float BranchDepth = 0.02f;

        /// <summary>同じ位置とみなす格子の細かさ（1/m）。UV の継ぎ目や法線の分かれ目で分かれた頂点をつなぐ</summary>
        private const float WeldScale = 1e5f;

        internal readonly struct Result
        {
            /// <summary>元の頂点ごとの毛先からの距離（m）。三角形に使われていない頂点は 0</summary>
            public readonly float[] distance;

            /// <summary>元の頂点ごとの房の長さ（m）。三角形に使われていない頂点は 0</summary>
            public readonly float[] length;

            public Result(float[] distance, float[] length)
            {
                this.distance = distance;
                this.length = length;
            }
        }

        /// <summary>positions（任意の座標系）と triangles（3 つずつの頂点番号）から、reference を毛先の基準として頂点ごとの値を求める</summary>
        internal static Result Compute(IReadOnlyList<Vector3> positions, IReadOnlyList<int> triangles, TipReference reference)
        {
            int n = positions.Count;
            var distance = new float[n];
            var length = new float[n];
            if (n == 0 || triangles == null || triangles.Count < 3) return new Result(distance, length);

            var weld = Weld(positions);
            var graph = BuildGraph(positions, triangles, weld);
            var island = Islands(graph, out int islandCount);

            var welded = new List<int>(graph.Count);
            foreach (var v in graph.Keys) welded.Add(v);

            var score = new float[n];
            foreach (var v in welded) score[v] = reference.TipScore(positions[v]);

            // 房ごとの毛先らしさの最大。向きのときは負にもなるので 0 から始めない
            var farthest = new float[islandCount];
            for (int i = 0; i < islandCount; i++) farthest[i] = float.NegativeInfinity;
            foreach (var v in welded)
            {
                if (score[v] > farthest[island[v]]) farthest[island[v]] = score[v];
            }
            var branchTips = BranchTips(graph, welded, score);

            var dist = new Dictionary<int, float>(welded.Count);
            var heap = new MinHeap();
            foreach (var v in welded)
            {
                // 房で一番先の高さにある頂点は、つながっていなくても毛先にする（ぎざぎざの裾は、浅い谷で分かれた歯の先がどれも毛先）
                bool tip = score[v] >= farthest[island[v]] - TipBand || branchTips.Contains(v);
                dist[v] = tip ? 0f : float.PositiveInfinity;
                if (tip) heap.Push(0f, v);
            }
            // 房どうしはつながっていないので、全房の毛先から同時に測っても各房の中だけで広がる
            while (heap.Count > 0)
            {
                var (d, v) = heap.Pop();
                if (d > dist[v]) continue;
                foreach (var edge in graph[v])
                {
                    float nd = d + edge.length;
                    if (nd < dist[edge.to])
                    {
                        dist[edge.to] = nd;
                        heap.Push(nd, edge.to);
                    }
                }
            }

            var islandLength = new float[islandCount];
            foreach (var v in welded)
            {
                if (dist[v] > islandLength[island[v]]) islandLength[island[v]] = dist[v];
            }

            for (int i = 0; i < n; i++)
            {
                int v = weld[i];
                if (!dist.TryGetValue(v, out var d)) continue;
                distance[i] = d;
                length[i] = islandLength[island[v]];
            }
            return new Result(distance, length);
        }

        /// <summary>
        /// 房の途中から分かれた束の先の頂点（房で一番先の所は含まない。そちらは呼び出し側が高さで拾う）。
        /// 束の先 = まわりのどこよりも毛先らしさが大きい所で、そこから BranchDepth 以上戻らないと、もっと先のある所へ行けないもの。
        /// 毛先らしさの大きい頂点から順につないでいき、2 つのまとまりが初めてつながる頂点を「分かれ目」として、
        /// 低いほうのまとまりの一番先と分かれ目の差が BranchDepth 以上なら束の先とする。
        /// 束の先と、そこから TipBand 以内の高さでつながった頂点を返す
        /// </summary>
        private static HashSet<int> BranchTips(Dictionary<int, List<Edge>> graph, List<int> welded, float[] score)
        {
            var order = new List<int>(welded);
            order.Sort((a, b) => score[b].CompareTo(score[a]));

            // parent[v] < 0 はまだつないでいない頂点。peak[根] はそのまとまりで一番先の頂点
            var parent = new int[score.Length];
            var peak = new int[score.Length];
            for (int i = 0; i < parent.Length; i++) parent[i] = -1;

            var branchPeaks = new List<int>();
            foreach (int v in order)
            {
                parent[v] = v;
                peak[v] = v;
                foreach (var edge in graph[v])
                {
                    if (parent[edge.to] < 0) continue;
                    int a = Find(parent, v), b = Find(parent, edge.to);
                    if (a == b) continue;
                    int higher = score[peak[a]] >= score[peak[b]] ? peak[a] : peak[b];
                    int lower = higher == peak[a] ? peak[b] : peak[a];
                    if (score[lower] - score[v] >= BranchDepth) branchPeaks.Add(lower);
                    parent[b] = a;
                    peak[a] = higher;
                }
            }

            var tips = new HashSet<int>();
            var stack = new Stack<int>();
            foreach (int p in branchPeaks)
            {
                if (!tips.Add(p)) continue;
                float floor = score[p] - TipBand;
                stack.Push(p);
                while (stack.Count > 0)
                {
                    int v = stack.Pop();
                    foreach (var edge in graph[v])
                    {
                        if (score[edge.to] < floor || !tips.Add(edge.to)) continue;
                        stack.Push(edge.to);
                    }
                }
            }
            return tips;
        }

        private static int Find(int[] parent, int v)
        {
            int root = v;
            while (parent[root] != root) root = parent[root];
            while (parent[v] != root)
            {
                int next = parent[v];
                parent[v] = root;
                v = next;
            }
            return root;
        }

        /// <summary>頂点ごとの代表の頂点番号（同じ位置の頂点のうち最初のもの）</summary>
        private static int[] Weld(IReadOnlyList<Vector3> positions)
        {
            var weld = new int[positions.Count];
            var first = new Dictionary<Vector3Int, int>(positions.Count);
            for (int i = 0; i < positions.Count; i++)
            {
                var p = positions[i];
                var key = new Vector3Int(Mathf.RoundToInt(p.x * WeldScale), Mathf.RoundToInt(p.y * WeldScale), Mathf.RoundToInt(p.z * WeldScale));
                if (!first.TryGetValue(key, out var rep))
                {
                    rep = i;
                    first[key] = i;
                }
                weld[i] = rep;
            }
            return weld;
        }

        private readonly struct Edge
        {
            public readonly int to;
            public readonly float length;

            public Edge(int to, float length)
            {
                this.to = to;
                this.length = length;
            }
        }

        /// <summary>代表の頂点どうしの辺（三角形の辺、重複あり）。三角形に使われた代表の頂点だけがキーになる</summary>
        private static Dictionary<int, List<Edge>> BuildGraph(IReadOnlyList<Vector3> positions, IReadOnlyList<int> triangles, int[] weld)
        {
            var graph = new Dictionary<int, List<Edge>>();
            int n = positions.Count;
            for (int t = 0; t + 2 < triangles.Count; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                if ((uint)a >= (uint)n || (uint)b >= (uint)n || (uint)c >= (uint)n) continue;
                a = weld[a];
                b = weld[b];
                c = weld[c];
                AddEdge(graph, positions, a, b);
                AddEdge(graph, positions, b, c);
                AddEdge(graph, positions, c, a);
            }
            return graph;
        }

        private static void AddEdge(Dictionary<int, List<Edge>> graph, IReadOnlyList<Vector3> positions, int a, int b)
        {
            if (!graph.TryGetValue(a, out var la)) graph[a] = la = new List<Edge>();
            if (!graph.TryGetValue(b, out var lb)) graph[b] = lb = new List<Edge>();
            if (a == b) return;
            float d = Vector3.Distance(positions[a], positions[b]);
            la.Add(new Edge(b, d));
            lb.Add(new Edge(a, d));
        }

        /// <summary>代表の頂点 → 房の番号（0..count-1）</summary>
        private static Dictionary<int, int> Islands(Dictionary<int, List<Edge>> graph, out int count)
        {
            var island = new Dictionary<int, int>(graph.Count);
            var stack = new Stack<int>();
            count = 0;
            foreach (var start in graph.Keys)
            {
                if (island.ContainsKey(start)) continue;
                island[start] = count;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int v = stack.Pop();
                    foreach (var edge in graph[v])
                    {
                        if (island.ContainsKey(edge.to)) continue;
                        island[edge.to] = count;
                        stack.Push(edge.to);
                    }
                }
                count++;
            }
            return island;
        }

        /// <summary>距離の小さい順に取り出す二分ヒープ（同じ頂点を何度入れてもよい。古い値は取り出した側で読み飛ばす）</summary>
        private sealed class MinHeap
        {
            private readonly List<(float key, int value)> _items = new List<(float, int)>();

            public int Count => _items.Count;

            public void Push(float key, int value)
            {
                _items.Add((key, value));
                int i = _items.Count - 1;
                while (i > 0)
                {
                    int parent = (i - 1) / 2;
                    if (_items[parent].key <= _items[i].key) break;
                    (_items[parent], _items[i]) = (_items[i], _items[parent]);
                    i = parent;
                }
            }

            public (float key, int value) Pop()
            {
                var top = _items[0];
                int last = _items.Count - 1;
                _items[0] = _items[last];
                _items.RemoveAt(last);
                int i = 0;
                while (true)
                {
                    int l = i * 2 + 1, r = l + 1, smallest = i;
                    if (l < _items.Count && _items[l].key < _items[smallest].key) smallest = l;
                    if (r < _items.Count && _items[r].key < _items[smallest].key) smallest = r;
                    if (smallest == i) break;
                    (_items[smallest], _items[i]) = (_items[i], _items[smallest]);
                    i = smallest;
                }
                return top;
            }
        }
    }
}
