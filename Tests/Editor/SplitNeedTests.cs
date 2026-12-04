using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.Split;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 「このパーツだけ」を本当に分ける必要があるか（SplitNeed）のテスト。
    /// 2 枚の板（三角形 0,1 が左の板・2,3 が右の板）の左だけを選び、右の板やほかの Renderer の UV との重なりで決まることを確かめる
    /// </summary>
    public class SplitNeedTests
    {
        private readonly List<Object> _cleanup = new List<Object>();
        private Texture2D _texture;

        [SetUp]
        public void SetUp()
        {
            _texture = Track(new Texture2D(4, 4));
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
            UvChartDetector.ClearCache();
            SplitNeed.ClearCache();
        }

        private T Track<T>(T obj) where T : Object
        {
            _cleanup.Add(obj);
            return obj;
        }

        /// <summary>左下・右下・左上・右上の順の UV</summary>
        private static Vector2[] Square(float x0, float y0, float x1, float y1) =>
            new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x0, y1), new Vector2(x1, y1) };

        /// <summary>3D で離れた 2 枚の板を持つ Renderer。左の板の UV が left、右の板の UV が right</summary>
        private MeshRenderer MakePlates(Vector2[] left, Vector2[] right, Vector2? offset = null)
        {
            var mesh = Track(new Mesh());
            mesh.vertices = new[]
            {
                new Vector3(-2f, 0f, 0f), new Vector3(-1f, 0f, 0f), new Vector3(-2f, 1f, 0f), new Vector3(-1f, 1f, 0f),
                new Vector3(1f, 0f, 0f), new Vector3(2f, 0f, 0f), new Vector3(1f, 1f, 0f), new Vector3(2f, 1f, 0f),
            };
            mesh.uv = new[] { left[0], left[1], left[2], left[3], right[0], right[1], right[2], right[3] };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3, 4, 6, 5, 5, 6, 7 };

            var go = Track(new GameObject("plates"));
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            var material = Track(new Material(Shader.Find("Unlit/Texture")));
            material.SetTexture("_MainTex", _texture);
            if (offset.HasValue) material.SetTextureOffset("_MainTex", offset.Value);
            renderer.sharedMaterial = material;
            return renderer;
        }

        private RecolorEdit Edit(SelectionMode mode) =>
            new RecolorEdit { id = "a", mode = mode, separatePart = true, sourceTexture = _texture };

        private static Dictionary<(Renderer, int), HashSet<int>> LeftPlate(Renderer renderer) =>
            new Dictionary<(Renderer, int), HashSet<int>> { { (renderer, 0), new HashSet<int> { 0, 1 } } };

        [Test]
        public void UVがほかと離れていれば分けない()
        {
            var renderer = MakePlates(Square(0.1f, 0.1f, 0.4f, 0.4f), Square(0.6f, 0.6f, 0.9f, 0.9f));

            Assert.That(SplitNeed.IsNeeded(Edit(SelectionMode.Island), LeftPlate(renderer), new[] { renderer }), Is.False);
            Assert.That(SplitNeed.IsNeeded(Edit(SelectionMode.Box), LeftPlate(renderer), new[] { renderer }), Is.False);
        }

        [Test]
        public void ほかのパーツと同じUVなら分ける()
        {
            var uv = Square(0.1f, 0.1f, 0.4f, 0.4f);
            var renderer = MakePlates(uv, uv);

            Assert.That(SplitNeed.IsNeeded(Edit(SelectionMode.Island), LeftPlate(renderer), new[] { renderer }), Is.True);
        }

        [Test]
        public void UVの辺でつながった1つのまとまりなら重なっていなくても分ける()
        {
            // 右の板の左の辺が、左の板の右の辺と同じ UV（1 つのチャート）。分けない編集はチャート全体を塗るので右の板まで色が付く
            var renderer = MakePlates(Square(0.1f, 0.1f, 0.4f, 0.4f), Square(0.4f, 0.1f, 0.7f, 0.4f));

            Assert.That(SplitNeed.IsNeeded(Edit(SelectionMode.Island), LeftPlate(renderer), new[] { renderer }), Is.True);
        }

        [Test]
        public void 同じテクスチャを使う別のRendererと重なれば分ける()
        {
            var renderer = MakePlates(Square(0.1f, 0.1f, 0.4f, 0.4f), Square(0.6f, 0.6f, 0.9f, 0.9f));
            var other = MakePlates(Square(0.2f, 0.2f, 0.3f, 0.3f), Square(0.6f, 0.6f, 0.9f, 0.9f));

            Assert.That(SplitNeed.IsNeeded(Edit(SelectionMode.Island), LeftPlate(renderer), new Renderer[] { renderer, other }), Is.True);
        }

        [Test]
        public void TilingとOffsetを掛けた位置で比べる()
        {
            var renderer = MakePlates(Square(0.1f, 0.1f, 0.4f, 0.4f), Square(0.6f, 0.6f, 0.9f, 0.9f));
            // UV の値は離れているが、Offset で左の板の位置へずれる
            var other = MakePlates(Square(0.6f, 0.6f, 0.7f, 0.7f), Square(0.6f, 0.6f, 0.7f, 0.7f), new Vector2(-0.4f, -0.4f));

            Assert.That(SplitNeed.IsNeeded(Edit(SelectionMode.Island), LeftPlate(renderer), new Renderer[] { renderer, other }), Is.True);
        }

        [Test]
        public void UVが0から1の外にはみ出す三角形があれば分ける()
        {
            // はみ出した UV はテクスチャの繰り返しでどこに当たるか決めきれない
            var renderer = MakePlates(Square(0.1f, 0.1f, 0.4f, 0.4f), Square(1.2f, 1.2f, 1.5f, 1.5f));

            Assert.That(SplitNeed.IsNeeded(Edit(SelectionMode.Island), LeftPlate(renderer), new[] { renderer }), Is.True);
        }
    }
}
