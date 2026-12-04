using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.NDMF;
using Nekoare.ClickRecolor.Editor.Picking;
using Nekoare.ClickRecolor.Editor.Pipeline;
using Nekoare.ClickRecolor.Editor.Split;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// スポイトの「見えている色」（DisplayedColor）と、プレビューのノードから面に貼った結果 RT を引く所のテスト。
    /// ノードは Instantiate を通さずに直接作る（ComputeContext が要らない形で、差し替え配列・借りた複製・縞の対応を渡す）
    /// </summary>
    public class DisplayedColorTests
    {
        private readonly List<Object> _cleanup = new List<Object>();
        private readonly List<RecolorPreview.Node> _nodes = new List<RecolorPreview.Node>();

        [TearDown]
        public void TearDown()
        {
            foreach (var node in _nodes) node.Dispose();
            _nodes.Clear();
            foreach (var o in _cleanup)
            {
                if (o is RenderTexture rt) rt.Release();
                if (o != null) Object.DestroyImmediate(o);
            }
            _cleanup.Clear();
        }

        private T Track<T>(T obj) where T : Object
        {
            _cleanup.Add(obj);
            return obj;
        }

        /// <summary>左半分が left・右半分が right の線形 RT（プレビューの結果 RT と同じ ARGBHalf・sRGB なし）</summary>
        private RenderTexture MakeResult(Color left, Color right, int size = 512)
        {
            var source = Track(new Texture2D(2, 1, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point });
            source.SetPixels(new[] { left, right });
            source.Apply(false);
            var rt = Track(new RenderTexture(new RenderTextureDescriptor(size, size, RenderTextureFormat.ARGBHalf, 0) { sRGB = false }));
            rt.Create();
            Graphics.Blit(source, rt);
            return rt;
        }

        private MeshRenderer MakeRenderer(Texture2D texture, out Material material)
        {
            var go = Track(new GameObject("renderer"));
            var renderer = go.AddComponent<MeshRenderer>();
            material = Track(new Material(Shader.Find("Unlit/Texture")));
            material.SetTexture("_MainTex", texture);
            renderer.sharedMaterial = material;
            return renderer;
        }

        private RecolorPreview.Node MakeNode(
            Renderer renderer, Material material, Texture2D texture, RenderTexture bound,
            Dictionary<RenderTexture, (RenderTexture, Texture2D)> plainOf,
            Dictionary<Renderer, SplitMeshCache.Entry> meshes = null,
            Material[] overrides = null)
        {
            var lease = PreviewMaterialCache.Acquire(renderer.GetInstanceID(), material, "_MainTex", texture, bound, " (test)");
            var node = new RecolorPreview.Node(
                new Dictionary<Renderer, Material[]> { { renderer, overrides ?? new[] { lease.Material } } },
                new List<PreviewMaterialCache.Lease> { lease },
                new List<PreviewTextureCache.Entry>(),
                new List<RenderTexture>(),
                meshes ?? new Dictionary<Renderer, SplitMeshCache.Entry>(),
                plainOf);
            _nodes.Add(node);
            return node;
        }

        private static PickHit Hit(Renderer renderer, Texture2D texture, Vector2 uv, int slot = 0, int triangle = 0) => new PickHit
        {
            renderer = renderer,
            materialSlot = slot,
            subMeshIndex = 0,
            triangleIndex = triangle,
            uv = uv,
            hasMainTexture = true,
            mainTexture = new MainTextureInfo { propertyName = "_MainTex", texture = texture, scale = Vector2.one },
        };

        private static void AssertColor(Color actual, Color expected)
        {
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(0.01f), "r");
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(0.01f), "g");
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(0.01f), "b");
        }

        [Test]
        public void クリックした位置のまわりの結果の色を平均して取る()
        {
            var rt = MakeResult(new Color(0.2f, 0.4f, 0.6f, 1f), new Color(1f, 0f, 0f, 1f));

            AssertColor(DisplayedColor.AverageAround(rt, new Vector2(0.25f, 0.5f)).Value, new Color(0.2f, 0.4f, 0.6f));
            AssertColor(DisplayedColor.AverageAround(rt, new Vector2(0.75f, 0.5f)).Value, new Color(1f, 0f, 0f));
        }

        [Test]
        public void sRGBのテクスチャならプレビューの線形の値をsRGBに直して返す()
        {
            var texture = Track(TextureColorSpaceUtility.CreateRuntimeTexture(4, 4, TextureFormat.RGBA32, false, isSrgb: true));
            var renderer = MakeRenderer(texture, out var material);
            var linear = new Color(0.2f, 0.4f, 0.6f, 1f);
            var rt = MakeResult(linear, linear);
            MakeNode(renderer, material, texture, rt, new Dictionary<RenderTexture, (RenderTexture, Texture2D)> { { rt, (rt, texture) } });

            AssertColor(DisplayedColor.Sample(Hit(renderer, texture, new Vector2(0.5f, 0.5f))).Value, linear.gamma);
        }

        [Test]
        public void 線形のテクスチャなら結果の値をそのまま返す()
        {
            var texture = Track(TextureColorSpaceUtility.CreateRuntimeTexture(4, 4, TextureFormat.RGBA32, false, isSrgb: false));
            var renderer = MakeRenderer(texture, out var material);
            var linear = new Color(0.2f, 0.4f, 0.6f, 1f);
            var rt = MakeResult(linear, linear);
            MakeNode(renderer, material, texture, rt, new Dictionary<RenderTexture, (RenderTexture, Texture2D)> { { rt, (rt, texture) } });

            AssertColor(DisplayedColor.Sample(Hit(renderer, texture, new Vector2(0.5f, 0.5f))).Value, linear);
        }

        [Test]
        public void 選択範囲の縞を貼っていても縞を掛ける前の色を取る()
        {
            var texture = Track(TextureColorSpaceUtility.CreateRuntimeTexture(4, 4, TextureFormat.RGBA32, false, isSrgb: false));
            var renderer = MakeRenderer(texture, out var material);
            var plain = MakeResult(Color.red, Color.red);
            var striped = MakeResult(Color.white, Color.white);
            MakeNode(renderer, material, texture, striped,
                new Dictionary<RenderTexture, (RenderTexture, Texture2D)> { { plain, (plain, texture) }, { striped, (plain, texture) } });

            AssertColor(DisplayedColor.Sample(Hit(renderer, texture, new Vector2(0.5f, 0.5f))).Value, Color.red);
        }

        [Test]
        public void このパーツだけで移した三角形は移した先の枠の色を取る()
        {
            var texture = Track(TextureColorSpaceUtility.CreateRuntimeTexture(4, 4, TextureFormat.RGBA32, false, isSrgb: false));
            var renderer = MakeRenderer(texture, out var material);
            var original = MakeResult(Color.red, Color.red);
            var part = MakeResult(Color.blue, Color.blue);
            var mainLease = PreviewMaterialCache.Acquire(renderer.GetInstanceID(), material, "_MainTex", texture, original, " (test)");
            var partLease = PreviewMaterialCache.Acquire(renderer.GetInstanceID() * 31 + 1, material, "_MainTex", texture, part, " (test)");
            var split = new SplitMeshCache.Entry
            {
                moves = new[] { new MeshSplitter.Move(0, new[] { 3, 5 }) },
                firstAppended = 1,
            };
            var node = new RecolorPreview.Node(
                new Dictionary<Renderer, Material[]> { { renderer, new[] { mainLease.Material, partLease.Material } } },
                new List<PreviewMaterialCache.Lease> { mainLease, partLease },
                new List<PreviewTextureCache.Entry>(),
                new List<RenderTexture>(),
                new Dictionary<Renderer, SplitMeshCache.Entry> { { renderer, split } },
                new Dictionary<RenderTexture, (RenderTexture, Texture2D)> { { original, (original, texture) }, { part, (part, texture) } });
            _nodes.Add(node);

            AssertColor(DisplayedColor.Sample(Hit(renderer, texture, new Vector2(0.5f, 0.5f), triangle: 5)).Value, Color.blue);
            AssertColor(DisplayedColor.Sample(Hit(renderer, texture, new Vector2(0.5f, 0.5f), triangle: 4)).Value, Color.red);
        }

        [Test]
        public void プレビューが差し替えていない面では取らない()
        {
            var texture = Track(TextureColorSpaceUtility.CreateRuntimeTexture(4, 4, TextureFormat.RGBA32, false, isSrgb: false));
            var renderer = MakeRenderer(texture, out var material);

            Assert.That(DisplayedColor.Sample(Hit(renderer, texture, new Vector2(0.5f, 0.5f))), Is.Null, "ノードが無い");

            var rt = MakeResult(Color.red, Color.red);
            MakeNode(renderer, material, texture, rt, new Dictionary<RenderTexture, (RenderTexture, Texture2D)> { { rt, (rt, texture) } },
                overrides: new[] { material });
            Assert.That(DisplayedColor.Sample(Hit(renderer, texture, new Vector2(0.5f, 0.5f))), Is.Null, "元のマテリアルのままの枠");
        }

        [Test]
        public void 古いノードを破棄しても新しいノードの色を取れる_新しいノードを破棄したら取らない()
        {
            var texture = Track(TextureColorSpaceUtility.CreateRuntimeTexture(4, 4, TextureFormat.RGBA32, false, isSrgb: false));
            var renderer = MakeRenderer(texture, out var material);
            var oldRt = MakeResult(Color.red, Color.red);
            var newRt = MakeResult(Color.blue, Color.blue);
            var oldNode = MakeNode(renderer, material, texture, oldRt, new Dictionary<RenderTexture, (RenderTexture, Texture2D)> { { oldRt, (oldRt, texture) } });
            var newNode = MakeNode(renderer, material, texture, newRt, new Dictionary<RenderTexture, (RenderTexture, Texture2D)> { { newRt, (newRt, texture) } });

            oldNode.Dispose();
            AssertColor(DisplayedColor.Sample(Hit(renderer, texture, new Vector2(0.5f, 0.5f))).Value, Color.blue);

            newNode.Dispose();
            Assert.That(DisplayedColor.Sample(Hit(renderer, texture, new Vector2(0.5f, 0.5f))), Is.Null);
        }
    }
}
