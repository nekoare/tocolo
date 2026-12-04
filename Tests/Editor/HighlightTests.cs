using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.NDMF;
using Nekoare.ClickRecolor.Editor.Pipeline;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 選択範囲のハイライト（Highlight.compute、GPU）のテスト。
    /// 8×8 の灰色の画像に、左半分がマスク 1・右半分がマスク 0 のマスクを掛ける
    /// </summary>
    public class HighlightTests
    {
        private const int Size = 8;
        // 作業 RT は ARGBHalf なので半精度で丸まる（1/2048 程度）
        private const float HalfTolerance = 1e-3f;

        private static readonly Color Gray = new Color(0.4f, 0.4f, 0.4f, 0.7f);

        private readonly List<Object> _cleanup = new List<Object>();
        private readonly List<RenderTexture> _works = new List<RenderTexture>();
        private readonly List<RenderTexture> _masks = new List<RenderTexture>();

        [SetUp]
        public void SetUp()
        {
            if (!SystemInfo.supportsComputeShaders
                || !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf))
            {
                Assert.Ignore("この環境はcompute shader（ARGBHalfへの書き込み）に対応していません");
            }
            Assert.That(SelectionHighlight.IsAvailable, Is.True, "Highlight.computeが読み込めません（.metaのGUIDを確認）");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var rt in _works) RecolorPipeline.DestroyWorkTexture(rt);
            _works.Clear();
            foreach (var rt in _masks) MaskTextures.Destroy(rt);
            _masks.Clear();
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private static bool Selected(int x) => x < Size / 2;

        private RenderTexture MakeSource(Color color)
        {
            var pixels = new Color[Size * Size];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = color;
            var tex = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            _cleanup.Add(tex);
            tex.SetPixels(pixels);
            tex.Apply(false);
            var rt = RecolorPipeline.CreateWorkTexture(Size, Size, "HighlightTests_Source");
            _works.Add(rt);
            Blit(tex, rt);
            return rt;
        }

        private RenderTexture MakeMask()
        {
            var bytes = new byte[Size * Size];
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) bytes[y * Size + x] = Selected(x) ? (byte)255 : (byte)0;
            var tex = new Texture2D(Size, Size, TextureFormat.R8, false, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            _cleanup.Add(tex);
            tex.LoadRawTextureData(bytes);
            tex.Apply(false);
            var rt = MaskTextures.Create(Size, Size, "HighlightTests_Mask");
            _masks.Add(rt);
            Blit(tex, rt);
            return rt;
        }

        private static void Blit(Texture src, RenderTexture dst)
        {
            var previous = RenderTexture.active;
            try
            {
                // どちらも Linear なので色空間の変換は掛からない
                Graphics.Blit(src, dst);
            }
            finally
            {
                RenderTexture.active = previous;
            }
        }

        private static Color[] ReadLinear(RenderTexture rt)
        {
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBAHalf, false, true);
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                tex.Apply(false);
                return tex.GetPixels();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(tex);
            }
        }

        private Color[] Run() => Run(Gray);

        private Color[] Run(Color source)
        {
            var src = MakeSource(source);
            var mask = MakeMask();
            var dst = RecolorPipeline.CreateWorkTexture(Size, Size, "HighlightTests_Dst");
            _works.Add(dst);
            SelectionHighlight.Apply(src, mask, dst);
            return ReadLinear(dst);
        }

        [Test]
        public void マスク1の画素は橙の方へ色が寄る()
        {
            var result = Run();
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    if (!Selected(x)) continue;
                    var c = result[y * Size + x];
                    // 明るさもずらすので、R・B の値そのものではなく R と B の差（橙らしさ）で見る
                    Assert.That(c.r - c.b, Is.GreaterThan(Gray.r - Gray.b + 0.01f), $"({x},{y})が橙の方へ寄っていません");
                }
            }
        }

        [Test]
        public void 明るい画素の縞は濃い色にする()
        {
            var white = new Color(1f, 1f, 1f, 1f);
            var result = Run(white);
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    if (!Selected(x)) continue;
                    var c = result[y * Size + x];
                    Assert.That(c.r, Is.LessThan(0.99f), $"({x},{y})が暗くなっていません");
                    // 橙なら R が残って B が大きく減る。紺なら B のほうが残る
                    Assert.That(c.b, Is.GreaterThan(c.r), $"({x},{y})が紺の方へ動いていません");
                }
            }
        }

        [Test]
        public void 暗い画素の縞は今までどおり橙にする()
        {
            var dark = new Color(0.05f, 0.05f, 0.05f, 1f);
            var result = Run(dark);
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    if (!Selected(x)) continue;
                    var c = result[y * Size + x];
                    Assert.That(c.r, Is.GreaterThan(c.b + 0.01f), $"({x},{y})が橙の方へ動いていません");
                }
            }
        }

        [Test]
        public void 縞の色と似た下地でも縞の所は明るさが変わる()
        {
            // 淡いピンク（sRGB (0.93, 0.55, 0.55)）。橙と色相も明るさも近い
            var pink = new Color(0.855f, 0.263f, 0.263f, 1f);
            var result = Run(pink);
            float before = Lightness(pink);
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    if (!Selected(x)) continue;
                    Assert.That(Lightness(result[y * Size + x]), Is.LessThan(before - 0.03f), $"({x},{y})の明るさが変わっていません");
                }
            }
        }

        /// <summary>線形 RGB の Oklab L</summary>
        private static float Lightness(Color c)
        {
            float l = 0.4122214708f * c.r + 0.5363325363f * c.g + 0.0514459929f * c.b;
            float m = 0.2119034982f * c.r + 0.6806995451f * c.g + 0.1073969566f * c.b;
            float s = 0.0883024619f * c.r + 0.2817188376f * c.g + 0.6299787005f * c.b;
            return 0.2104542553f * Mathf.Pow(l, 1f / 3f) + 0.7936177850f * Mathf.Pow(m, 1f / 3f) - 0.0040720468f * Mathf.Pow(s, 1f / 3f);
        }

        [Test]
        public void マスク0の画素は変わらない()
        {
            var result = Run();
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    if (Selected(x)) continue;
                    var c = result[y * Size + x];
                    Assert.That(c.r, Is.EqualTo(Gray.r).Within(HalfTolerance), $"({x},{y})のR");
                    Assert.That(c.g, Is.EqualTo(Gray.g).Within(HalfTolerance), $"({x},{y})のG");
                    Assert.That(c.b, Is.EqualTo(Gray.b).Within(HalfTolerance), $"({x},{y})のB");
                }
            }
        }

        [Test]
        public void α_は変わらない()
        {
            var result = Run();
            for (int i = 0; i < result.Length; i++)
            {
                Assert.That(result[i].a, Is.EqualTo(Gray.a).Within(HalfTolerance), $"画素{i}の α");
            }
        }
    }
}
