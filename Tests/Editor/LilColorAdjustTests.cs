using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Pipeline;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 「色調補正を焼き込む」（LilColorAdjust）のテスト。GPU（ColorShift.compute の CSLilColorAdjust）が lilToon の式を写した CPU 版と一致すること、
    /// 焼き込む値の決め方（Resolve）、複製から外す（RemoveFrom）
    /// </summary>
    public class LilColorAdjustTests
    {
        private const int Size = 8;
        private const float Tolerance = 3e-3f;

        private readonly List<Object> _cleanup = new List<Object>();
        private readonly List<RenderTexture> _renderTextures = new List<RenderTexture>();

        [TearDown]
        public void TearDown()
        {
            foreach (var rt in _renderTextures) RecolorPipeline.DestroyWorkTexture(rt);
            _renderTextures.Clear();
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T obj) where T : Object
        {
            _cleanup.Add(obj);
            return obj;
        }

        private static void RequireGpu()
        {
            if (!SystemInfo.supportsComputeShaders
                || !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf))
            {
                Assert.Ignore("この環境はcompute shader（ARGBHalfへの書き込み）に対応していません");
            }
            Assert.That(RecolorPipeline.IsShiftAvailable, Is.True, "ColorShift.computeが読み込めません（.metaのGUIDを確認）");
        }

        private static Color[] RandomLinearPixels(int seed)
        {
            var random = new System.Random(seed);
            var pixels = new Color[Size * Size];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble(), 1f);
            }
            return pixels;
        }

        private Texture2D LinearTexture(int width, int height, Color[] pixels)
        {
            var tex = Track(new Texture2D(width, height, TextureFormat.RGBAFloat, false, true)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            });
            tex.SetPixels(pixels);
            tex.Apply(false);
            return tex;
        }

        private Color[] RunGpu(Color[] src, LilColorAdjust adjust)
        {
            var work = RecolorPipeline.CreateWorkTexture(Size, Size, "LilColorAdjustTests_Src");
            var previous = RenderTexture.active;
            Graphics.Blit(LinearTexture(Size, Size, src), work);
            RenderTexture.active = previous;
            var dst = RecolorPipeline.ApplyLilColorAdjust(work, adjust, null, useMipMap: false);
            _renderTextures.Add(dst);

            var tex = new Texture2D(Size, Size, TextureFormat.RGBAHalf, false, true);
            try
            {
                RenderTexture.active = dst;
                tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                tex.Apply(false);
                return tex.GetPixels();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(tex);
            }
        }

        private static void AssertParity(Color[] src, Color[] gpu, LilColorAdjust adjust, float tolerance = Tolerance)
        {
            var gradation = adjust.gradation as Texture2D;
            var mask = adjust.mask as Texture2D;
            System.Func<float, int, float> lookup = null;
            if (gradation != null) lookup = (v, channel) => Bilinear(gradation, v, v)[channel];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int i = y * Size + x;
                    float maskValue = mask != null ? Bilinear(mask, (x + 0.5f) / Size, (y + 0.5f) / Size).r : 1f;
                    var expected = LilColorAdjust.Apply(new Vector3(src[i].r, src[i].g, src[i].b), adjust.hsvg, maskValue, lookup, adjust.gradationStrength);
                    Assert.That(gpu[i].r, Is.EqualTo(expected.x).Within(tolerance), $"({x},{y}) R");
                    Assert.That(gpu[i].g, Is.EqualTo(expected.y).Within(tolerance), $"({x},{y}) G");
                    Assert.That(gpu[i].b, Is.EqualTo(expected.z).Within(tolerance), $"({x},{y}) B");
                    Assert.That(gpu[i].a, Is.EqualTo(src[i].a).Within(1e-3f), $"({x},{y}) α");
                }
            }
        }

        /// <summary>
        /// GPU のバイリニア（Clamp）と同じ引き方: 画素の中心を (i + 0.5) / 幅 とする。
        /// Texture2D.GetPixelBilinear は中心を半画素ずらして扱い、画素の中心で引いても隣と半分混ざるので使わない
        /// </summary>
        private static Color Bilinear(Texture2D texture, float u, float v)
        {
            float fx = Mathf.Clamp(u * texture.width - 0.5f, 0f, texture.width - 1);
            float fy = Mathf.Clamp(v * texture.height - 0.5f, 0f, texture.height - 1);
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
            int x1 = Mathf.Min(x0 + 1, texture.width - 1), y1 = Mathf.Min(y0 + 1, texture.height - 1);
            float tx = fx - x0, ty = fy - y0;
            var bottom = Color.Lerp(texture.GetPixel(x0, y0), texture.GetPixel(x1, y0), tx);
            var top = Color.Lerp(texture.GetPixel(x0, y1), texture.GetPixel(x1, y1), tx);
            return Color.Lerp(bottom, top, ty);
        }

        [Test]
        public void 色相彩度明度ガンマの焼き込みがlilToonの式と一致する()
        {
            RequireGpu();
            var src = RandomLinearPixels(1);
            var adjust = new LilColorAdjust { hsvg = new Vector4(0.3f, 0.6f, 1.2f, 0.8f) };
            AssertParity(src, RunGpu(src, adjust), adjust);
        }

        [Test]
        public void 補正マスクの所だけ焼き込みlilToonの式と一致する()
        {
            RequireGpu();
            var src = RandomLinearPixels(2);
            var maskPixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) maskPixels[y * Size + x] = x < Size / 2 ? Color.white : Color.black;
            var maskTexture = LinearTexture(Size, Size, maskPixels);
            maskTexture.filterMode = FilterMode.Point;
            var adjust = new LilColorAdjust { hsvg = new Vector4(-0.2f, 1.5f, 0.7f, 1f), mask = maskTexture };
            var gpu = RunGpu(src, adjust);
            AssertParity(src, gpu, adjust);
            // マスクの外は元の色のまま
            Assert.That(gpu[Size - 1].r, Is.EqualTo(src[Size - 1].r).Within(Tolerance));
        }

        [Test]
        public void グラデーションマップの焼き込みがlilToonの式と一致する()
        {
            RequireGpu();
            var src = RandomLinearPixels(3);
            // 左から赤→緑→青。縦は 1 画素（lilToon は (v, v) で引くので、縦にそろっていれば同じ）
            var gradation = LinearTexture(3, 1, new[] { new Color(1f, 0.1f, 0.1f), new Color(0.2f, 0.9f, 0.2f), new Color(0.1f, 0.2f, 1f) });
            var adjust = new LilColorAdjust { hsvg = LilColorAdjust.DefaultHsvg, gradation = gradation, gradationStrength = 0.7f };
            // GPU のバイリニアは混ぜる割合を 8 ビット程度に丸める（隣り合う色の差 × 1/256 ずれる。この画像では最大 0.9 / 256 ≒ 0.0035）。
            // lilToon も同じ GPU の補間で引くので GPU の値が本番どおり。CPU 版との差はその分だけ許す
            AssertParity(src, RunGpu(src, adjust), adjust, 6e-3f);
        }

        // ── 値の決め方 ──

        private static Material LilToonMaterial(Texture texture, Vector4 hsvg)
        {
            var shader = Shader.Find("lilToon");
            if (shader == null) Assert.Ignore("lilToon が入っていません");
            var material = new Material(shader);
            material.SetTexture("_MainTex", texture);
            material.SetVector("_MainTexHSVG", hsvg);
            return material;
        }

        private (ClickRecolor component, Renderer[] renderers) MakeUsers(Texture2D texture, params Material[] materials)
        {
            var root = Track(new GameObject("Avatar"));
            var renderers = new Renderer[materials.Length];
            for (int i = 0; i < materials.Length; i++)
            {
                var go = new GameObject("Part" + i);
                go.transform.SetParent(root.transform);
                go.AddComponent<MeshFilter>();
                renderers[i] = go.AddComponent<MeshRenderer>();
                renderers[i].sharedMaterial = Track(materials[i]);
            }
            var component = root.AddComponent<ClickRecolor>();
            component.bakeColorAdjustTextures.Add(texture);
            return (component, renderers);
        }

        [Test]
        public void 同じ色調補正のマテリアルだけが使うテクスチャは焼き込む()
        {
            var texture = Track(new Texture2D(4, 4));
            var hsvg = new Vector4(0.1f, 0.8f, 1f, 1f);
            var (component, renderers) = MakeUsers(texture, LilToonMaterial(texture, hsvg), LilToonMaterial(texture, hsvg));

            var adjust = LilColorAdjust.Resolve(component, texture, renderers, out bool conflict);

            Assert.That(adjust, Is.Not.Null);
            Assert.That(adjust.hsvg, Is.EqualTo(hsvg));
            Assert.That(conflict, Is.False);
        }

        [Test]
        public void 色調補正の違うマテリアルも使うテクスチャは焼き込まない()
        {
            var texture = Track(new Texture2D(4, 4));
            var (component, renderers) = MakeUsers(texture,
                LilToonMaterial(texture, new Vector4(0.1f, 0.8f, 1f, 1f)), LilToonMaterial(texture, LilColorAdjust.DefaultHsvg));

            var adjust = LilColorAdjust.Resolve(component, texture, renderers, out bool conflict);

            Assert.That(adjust, Is.Null);
            Assert.That(conflict, Is.True, "焼けない理由を案内に出す");
        }

        [Test]
        public void 色調補正を手で戻したテクスチャは焼かず食い違いの案内も出さない()
        {
            var texture = Track(new Texture2D(4, 4));
            var (component, renderers) = MakeUsers(texture,
                LilToonMaterial(texture, LilColorAdjust.DefaultHsvg), LilToonMaterial(texture, LilColorAdjust.DefaultHsvg));

            Assert.That(LilColorAdjust.Resolve(component, texture, renderers, out bool conflict), Is.Null);
            Assert.That(conflict, Is.False, "焼くものが無いだけで、食い違いではない");
        }

        [Test]
        public void 焼き込む設定でないテクスチャは焼き込まない()
        {
            var texture = Track(new Texture2D(4, 4));
            var (component, renderers) = MakeUsers(texture, LilToonMaterial(texture, new Vector4(0.1f, 0.8f, 1f, 1f)));
            component.bakeColorAdjustTextures.Clear();

            Assert.That(LilColorAdjust.Resolve(component, texture, renderers, out bool conflict), Is.Null);
            Assert.That(conflict, Is.False);
        }

        [Test]
        public void 外すと色調補正が既定値になる()
        {
            var texture = Track(new Texture2D(4, 4));
            var material = Track(LilToonMaterial(texture, new Vector4(0.1f, 0.8f, 1.2f, 0.9f)));
            material.SetFloat("_MainGradationStrength", 0.5f);

            LilColorAdjust.RemoveFrom(material);

            Assert.That(material.GetVector("_MainTexHSVG"), Is.EqualTo(LilColorAdjust.DefaultHsvg));
            Assert.That(material.GetFloat("_MainGradationStrength"), Is.EqualTo(0f));
            Assert.That(LilColorAdjust.From(material), Is.Null);
        }
    }
}
