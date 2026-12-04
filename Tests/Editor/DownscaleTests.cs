using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Pipeline;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>「このパーツだけ」の画質で結果を縮める RecolorPipeline.Downscale のテスト</summary>
    public class DownscaleTests
    {
        private readonly List<Object> _cleanup = new List<Object>();
        private readonly List<RenderTexture> _works = new List<RenderTexture>();

        [TearDown]
        public void TearDown()
        {
            foreach (var rt in _works) RecolorPipeline.DestroyWorkTexture(rt);
            _works.Clear();
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        /// <summary>size×size の作業 RT。左半分が left・右半分が right</summary>
        private RenderTexture MakeWork(int size, Color left, Color right)
        {
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) pixels[y * size + x] = x < size / 2 ? left : right;
            var tex = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true) { filterMode = FilterMode.Point };
            _cleanup.Add(tex);
            tex.SetPixels(pixels);
            tex.Apply(false);
            var rt = RecolorPipeline.CreateWorkTexture(size, size, "DownscaleTests_Src", useMipMap: true);
            _works.Add(rt);
            var previous = RenderTexture.active;
            Graphics.Blit(tex, rt);
            RenderTexture.active = previous;
            rt.GenerateMips();
            return rt;
        }

        private static Color[] Read(RenderTexture rt)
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

        [TestCase(2, 64)]
        [TestCase(4, 32)]
        public void 指定の分の1の大きさにして色の配置は保つ(int divisor, int expected)
        {
            var source = MakeWork(128, Color.red, Color.blue);

            var small = RecolorPipeline.Downscale(source, divisor, null);
            _works.Add(small);

            Assert.That(small.width, Is.EqualTo(expected));
            Assert.That(small.height, Is.EqualTo(expected));
            var pixels = Read(small);
            var left = pixels[expected / 2 * expected + 2];
            var right = pixels[expected / 2 * expected + expected - 3];
            Assert.That(left.r, Is.EqualTo(1f).Within(1e-2f));
            Assert.That(left.b, Is.EqualTo(0f).Within(1e-2f));
            Assert.That(right.b, Is.EqualTo(1f).Within(1e-2f));
            Assert.That(right.r, Is.EqualTo(0f).Within(1e-2f));
        }

        [Test]
        public void 縮めない指定なら何も作らない()
        {
            var source = MakeWork(8, Color.red, Color.blue);
            Assert.That(RecolorPipeline.Downscale(source, 1, null), Is.Null);
        }
    }
}
