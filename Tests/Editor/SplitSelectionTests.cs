using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.Split;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 「このパーツだけ」で分ける三角形の決め方と、三角形ごとの編集の組によるグループ分けのテスト
    /// </summary>
    public class SplitSelectionTests
    {
        private static readonly Vector2 Uv0 = new Vector2(0.1f, 0.1f);
        private static readonly Vector2 Uv1 = new Vector2(0.4f, 0.1f);
        private static readonly Vector2 Uv2 = new Vector2(0.1f, 0.4f);
        private static readonly Vector2 Uv3 = new Vector2(0.4f, 0.4f);

        private readonly List<Object> _cleanup = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
            UvChartDetector.ClearCache();
            SplitSelection.ClearPartTables();
            SplitNeed.ClearCache();
        }

        private static HashSet<int> ConnectedInChart(Vector3[] vertices, Vector2[] uv, int[] triangles, int seed)
        {
            var table = UvChartDetector.Build(uv, triangles);
            var result = new HashSet<int>();
            SplitSelection.CollectConnectedInChart(vertices, triangles, table.chartOfTriangle, seed, result);
            return result;
        }

        [Test]
        public void 左右で同じUVのパーツは種の側だけ選ばれる()
        {
            // 左右の板（2 三角形ずつ）。UV は左右で同じなので 1 つのチャートになる
            var vertices = new[]
            {
                new Vector3(-2f, 0f, 0f), new Vector3(-1f, 0f, 0f), new Vector3(-2f, 1f, 0f), new Vector3(-1f, 1f, 0f),
                new Vector3(1f, 0f, 0f), new Vector3(2f, 0f, 0f), new Vector3(1f, 1f, 0f), new Vector3(2f, 1f, 0f),
            };
            var uv = new[] { Uv0, Uv1, Uv2, Uv3, Uv0, Uv1, Uv2, Uv3 };
            var triangles = new[] { 0, 2, 1, 1, 2, 3, 4, 6, 5, 5, 6, 7 };

            Assert.That(UvChartDetector.Build(uv, triangles).chartCount, Is.EqualTo(1), "前提: 左右が 1 つのチャートにまとまる");
            Assert.That(ConnectedInChart(vertices, uv, triangles, 3), Is.EquivalentTo(new[] { 2, 3 }));
        }

        [Test]
        public void 同じUVの左右のパーツはチャートが同じでも別のパーツ番号になる()
        {
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-2f, 0f, 0f), new Vector3(-1f, 0f, 0f), new Vector3(-2f, 1f, 0f), new Vector3(-1f, 1f, 0f),
                    new Vector3(1f, 0f, 0f), new Vector3(2f, 0f, 0f), new Vector3(1f, 1f, 0f), new Vector3(2f, 1f, 0f),
                },
                uv = new[] { Uv0, Uv1, Uv2, Uv3, Uv0, Uv1, Uv2, Uv3 },
                triangles = new[] { 0, 2, 1, 1, 2, 3, 4, 6, 5, 5, 6, 7 },
            };
            _cleanup.Add(mesh);

            Assert.That(SplitSelection.PartOf(mesh, 0, 0), Is.EqualTo(SplitSelection.PartOf(mesh, 0, 1)), "左の板の 2 三角形は同じパーツ");
            Assert.That(SplitSelection.PartOf(mesh, 0, 2), Is.EqualTo(SplitSelection.PartOf(mesh, 0, 3)), "右の板の 2 三角形は同じパーツ");
            Assert.That(SplitSelection.PartOf(mesh, 0, 0), Is.Not.EqualTo(SplitSelection.PartOf(mesh, 0, 2)), "左右は別のパーツ");
        }

        [Test]
        public void 選べた三角形が無ければ分ける側にしてほかのパーツに色を広げない()
        {
            var edit = new RecolorEdit { id = "a", mode = SelectionMode.Island, separatePart = true, sourceTexture = new Texture2D(4, 4) };
            _cleanup.Add(edit.sourceTexture);

            Assert.That(SplitNeed.IsNeeded(edit, new Dictionary<(Renderer, int), HashSet<int>>(), new Renderer[0]), Is.True);
        }

        [Test]
        public void 三角形の数と番号の和が同じでも別の絞り込みは別のハッシュになる()
        {
            var go = new GameObject("r");
            _cleanup.Add(go);
            var renderer = go.AddComponent<MeshRenderer>();
            var a = Nekoare.ClickRecolor.Editor.Pipeline.TriangleFilter.Only(
                new Dictionary<(Renderer, int), HashSet<int>> { { (renderer, 0), new HashSet<int> { 0, 3 } } });
            var b = Nekoare.ClickRecolor.Editor.Pipeline.TriangleFilter.Only(
                new Dictionary<(Renderer, int), HashSet<int>> { { (renderer, 0), new HashSet<int> { 1, 2 } } });

            Assert.That(a.Hash, Is.Not.EqualTo(b.Hash));
        }

        [Test]
        public void 法線で頂点が分かれていても同じ位置ならつながる()
        {
            // 2 つ目の三角形は 1 つ目と同じ位置・同じ UV の別の頂点を使う（硬い辺）
            var vertices = new[]
            {
                new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f),
                new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 1f, 0f),
            };
            var uv = new[] { Uv0, Uv1, Uv2, Uv1, Uv2, Uv3 };
            var triangles = new[] { 0, 2, 1, 3, 4, 5 };

            Assert.That(ConnectedInChart(vertices, uv, triangles, 0), Is.EquivalentTo(new[] { 0, 1 }));
        }

        [Test]
        public void 立体でつながっていても別のUVチャートは選ばれない()
        {
            // 同じ板の 2 三角形だが、UV が離れている（別の色の領域を指す）
            var vertices = new[]
            {
                new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f),
                new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 1f, 0f),
            };
            var uv = new[]
            {
                Uv0, Uv1, Uv2,
                new Vector2(0.6f, 0.6f), new Vector2(0.6f, 0.9f), new Vector2(0.9f, 0.9f),
            };
            var triangles = new[] { 0, 2, 1, 3, 4, 5 };

            Assert.That(ConnectedInChart(vertices, uv, triangles, 0), Is.EquivalentTo(new[] { 0 }));
        }

        [Test]
        public void 箱と交わる三角形だけ選ばれる()
        {
            // 箱のローカル座標で、原点の三角形と遠くの三角形
            var vertices = new[]
            {
                new Vector3(-0.1f, -0.1f, 0f), new Vector3(0.1f, -0.1f, 0f), new Vector3(0f, 0.1f, 0f),
                new Vector3(5f, 5f, 0f), new Vector3(6f, 5f, 0f), new Vector3(5f, 6f, 0f),
            };
            var result = new HashSet<int>();
            SplitSelection.CollectTouchingBox(vertices, new[] { 0, 1, 2, 3, 4, 5 }, Vector3.one * 0.5f, result);

            Assert.That(result, Is.EquivalentTo(new[] { 0 }));
        }

        [TestCase(SelectionMode.Island, ColorScope.Contiguous, false, true)]
        [TestCase(SelectionMode.Box, ColorScope.Contiguous, false, true)]
        [TestCase(SelectionMode.Color, ColorScope.Contiguous, false, true)]
        [TestCase(SelectionMode.Color, ColorScope.Island, false, true)]
        [TestCase(SelectionMode.Color, ColorScope.WholeTexture, false, false)]
        [TestCase(SelectionMode.Color, ColorScope.WholeAvatar, false, false)]
        [TestCase(SelectionMode.Island, ColorScope.Contiguous, true, false)]
        public void パーツの無い影響範囲では分けない(SelectionMode mode, ColorScope scope, bool wholeTexture, bool expected)
        {
            var edit = new RecolorEdit { mode = mode, scope = scope, wholeTexture = wholeTexture, separatePart = true };
            Assert.That(SplitSelection.IsSeparating(edit), Is.EqualTo(expected));
        }

        [Test]
        public void このパーツだけがオフなら分けない()
        {
            Assert.That(SplitSelection.IsSeparating(new RecolorEdit { mode = SelectionMode.Island }), Is.False);
        }

        private Renderer CreateRenderer()
        {
            var go = new GameObject("split-test");
            _cleanup.Add(go);
            return go.AddComponent<MeshRenderer>();
        }

        private static Dictionary<(Renderer, int), HashSet<int>> Sets(Renderer renderer, params int[] triangles) =>
            new Dictionary<(Renderer, int), HashSet<int>> { { (renderer, 0), new HashSet<int>(triangles) } };

        [Test]
        public void 一部だけ重なる2つの編集では重なりが両方の組になる()
        {
            var renderer = CreateRenderer();
            var a = new RecolorEdit { id = "a", mode = SelectionMode.Island, separatePart = true };
            var b = new RecolorEdit { id = "b", mode = SelectionMode.Island, separatePart = true };
            var plan = SplitPlan.Build(new[] { (a, Sets(renderer, 0, 1)), (b, Sets(renderer, 1, 2)) });

            Assert.That(plan.groups.Count, Is.EqualTo(3));
            var byGroup = plan.triangles[(renderer, 0)];
            Assert.That(byGroup[plan.groups[0]], Is.EqualTo(new[] { 0 }));
            Assert.That(plan.groups[0].edits, Is.EqualTo(new[] { a }));
            Assert.That(byGroup[plan.groups[1]], Is.EqualTo(new[] { 1 }));
            Assert.That(plan.groups[1].edits, Is.EqualTo(new[] { a, b }));
            Assert.That(byGroup[plan.groups[2]], Is.EqualTo(new[] { 2 }));
            Assert.That(plan.groups[2].edits, Is.EqualTo(new[] { b }));
        }

        [Test]
        public void 同じ組の三角形は別のRendererでも同じグループになる()
        {
            var r1 = CreateRenderer();
            var r2 = CreateRenderer();
            var a = new RecolorEdit { id = "a", mode = SelectionMode.Island, separatePart = true };
            var sets = Sets(r1, 0);
            sets.Add((r2, 0), new HashSet<int> { 3 });
            var plan = SplitPlan.Build(new[] { (a, sets) });

            Assert.That(plan.groups.Count, Is.EqualTo(1));
            Assert.That(plan.triangles[(r2, 0)][plan.groups[0]], Is.EqualTo(new[] { 3 }));
        }

        [Test]
        public void 分けたパーツには分けない編集とそのパーツの編集を一覧の順に掛ける()
        {
            var whole = new RecolorEdit { id = "whole", mode = SelectionMode.Island };
            var a = new RecolorEdit { id = "a", mode = SelectionMode.Island, separatePart = true };
            var b = new RecolorEdit { id = "b", mode = SelectionMode.Island, separatePart = true };
            var after = new RecolorEdit { id = "after", mode = SelectionMode.Island };
            var ordered = new[] { whole, a, b, after };
            var renderer = CreateRenderer();
            var plan = SplitPlan.Build(new[] { (a, Sets(renderer, 0)), (b, Sets(renderer, 1)) });

            Assert.That(plan.EditsForGroup(ordered, plan.groups[0]), Is.EqualTo(new[] { whole, a, after }));
            Assert.That(plan.EditsForOriginal(ordered), Is.EqualTo(new[] { whole, after }));
        }

        [Test]
        public void 分けなくていいと判定した編集は分けない編集と同じく元にもパーツにも掛ける()
        {
            var a = new RecolorEdit { id = "a", mode = SelectionMode.Island, separatePart = true };
            var unneeded = new RecolorEdit { id = "unneeded", mode = SelectionMode.Island, separatePart = true };
            var ordered = new[] { a, unneeded };
            // 分けなくていい編集は Build に渡さない
            var plan = SplitPlan.Build(new[] { (a, Sets(CreateRenderer(), 0)) });

            Assert.That(plan.Separates(unneeded), Is.False);
            Assert.That(plan.EditsForGroup(ordered, plan.groups[0]), Is.EqualTo(new[] { a, unneeded }));
            Assert.That(plan.EditsForOriginal(ordered), Is.EqualTo(new[] { unneeded }));
        }
    }
}
