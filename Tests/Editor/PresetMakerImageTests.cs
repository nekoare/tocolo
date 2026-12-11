using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>配色を作る窓で、画像から色を取る（PresetMakerImage）</summary>
    public class PresetMakerImageTests
    {
        private static readonly Color Red = new Color(0.85f, 0.15f, 0.15f, 1f);
        private static readonly Color Blue = new Color(0.15f, 0.25f, 0.8f, 1f);
        private static readonly Color Green = new Color(0.2f, 0.7f, 0.25f, 1f);
        private static readonly Color Black = new Color(0.02f, 0.02f, 0.02f, 1f);
        private static readonly Color White = new Color(0.98f, 0.98f, 0.98f, 1f);
        private static readonly Color Clear = new Color(1f, 0f, 1f, 0f);

        private readonly List<Object> _cleanup = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        /// <summary>16×16。左から赤 6 列・青 4 列・緑 2 列・黒 1 列・白 2 列・透明 1 列</summary>
        private static Color[] Painted()
        {
            var pixels = new Color[16 * 16];
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                    pixels[y * 16 + x] = x < 6 ? Red : x < 10 ? Blue : x < 12 ? Green : x < 13 ? Black : x < 15 ? White : Clear;
            return pixels;
        }

        private static void AssertColor(Color actual, Color expected, float tolerance, string message = null)
        {
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(tolerance), $"{message} r actual={actual}");
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(tolerance), $"{message} g actual={actual}");
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(tolerance), $"{message} b actual={actual}");
        }

        [Test]
        public void 塗り分けた画像から自動で拾うと_線と余白と透明を除いた色が広い順に出る()
        {
            var colors = PresetMakerImage.AutoColors(Painted(), 5, new Color[0]);

            Assert.That(colors.Count, Is.EqualTo(3));
            AssertColor(colors[0], Red, 0.02f, "いちばん広い赤");
            AssertColor(colors[1], Blue, 0.02f);
            AssertColor(colors[2], Green, 0.02f);
            Assert.That(colors[0].a, Is.EqualTo(1f));
        }

        [Test]
        public void 自動で拾う色は_固定した色に近い色を除く()
        {
            var colors = PresetMakerImage.AutoColors(Painted(), 5, new[] { Red });

            Assert.That(colors.Count, Is.EqualTo(2));
            AssertColor(colors[0], Blue, 0.02f);
        }

        [Test]
        public void 自動で拾う色は_数を超えない()
        {
            var colors = PresetMakerImage.AutoColors(Painted(), 2, new Color[0]);

            Assert.That(colors.Count, Is.EqualTo(2));
            AssertColor(colors[0], Red, 0.02f);
            AssertColor(colors[1], Blue, 0.02f);
        }

        [Test]
        public void 数えられる画素が無い画像から自動で拾うと_何も出ない()
        {
            var pixels = new Color[4 * 4];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = i % 3 == 0 ? Black : i % 3 == 1 ? White : Clear;

            Assert.That(PresetMakerImage.AutoColors(pixels, 5, new Color[0]), Is.Empty);
        }

        [Test]
        public void スポイトの色は_その所の色の3x3の平均()
        {
            var pixels = new Color[4 * 4];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = Color.black;
            pixels[1 * 4 + 1] = Color.white;

            var color = PresetMakerImage.ColorAt(pixels, 4, 4, new Vector2(1.5f / 4f, 1.5f / 4f));

            AssertColor(color, new Color(1f / 9f, 1f / 9f, 1f / 9f), 0.01f);
        }

        [Test]
        public void スポイトは画像の角でも外を読まない()
        {
            var pixels = new Color[4 * 4];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = Color.black;
            pixels[0] = Color.white;
            pixels[15] = Color.white;

            AssertColor(PresetMakerImage.ColorAt(pixels, 4, 4, Vector2.zero), new Color(0.25f, 0.25f, 0.25f), 0.01f, "左下の角");
            AssertColor(PresetMakerImage.ColorAt(pixels, 4, 4, Vector2.one), new Color(0.25f, 0.25f, 0.25f), 0.01f, "右上の角");
        }

        [Test]
        public void 自動で拾った色は_固定していない枠に左から入る()
        {
            var a = new Color(0.1f, 0f, 0f);
            var b = new Color(0.2f, 0f, 0f);
            var c = new Color(0.3f, 0f, 0f);
            var d = new Color(0.4f, 0f, 0f);
            var colors = new List<Color> { a, b, c, d };

            int filled = PresetMakerImage.FillUnlocked(colors, new[] { false, true, false, false }, new[] { Red, Blue });

            Assert.That(filled, Is.EqualTo(2));
            Assert.That(colors, Is.EqualTo(new[] { Red, b, Blue, d }));
        }

        [Test]
        public void 拾った色が足りなければ_残りの枠はそのまま()
        {
            var b = new Color(0.2f, 0f, 0f);
            var c = new Color(0.3f, 0f, 0f);
            var colors = new List<Color> { new Color(0.1f, 0f, 0f), b, c };

            int filled = PresetMakerImage.FillUnlocked(colors, new[] { false, false, false }, new[] { Red });

            Assert.That(filled, Is.EqualTo(1));
            Assert.That(colors, Is.EqualTo(new[] { Red, b, c }));
        }

        [Test]
        public void 読み取り不可のテクスチャも読める()
        {
            var texture = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            _cleanup.Add(texture);
            var fill = new Color[64];
            for (int i = 0; i < fill.Length; i++) fill[i] = Red;
            texture.SetPixels(fill);
            texture.Apply(false, true);

            var pixels = PresetMakerImage.Read(texture, PresetMakerImage.ReadMaxSize, out int width, out int height);

            Assert.That((width, height), Is.EqualTo((8, 8)));
            AssertColor(pixels[3 * 8 + 3], Red, 0.02f, "画面で見える色のまま");
        }

        [Test]
        public void 色空間がリニアのテクスチャも_見える値のまま読む()
        {
            var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            _cleanup.Add(texture);
            var fill = new Color[16];
            for (int i = 0; i < fill.Length; i++) fill[i] = Red;
            texture.SetPixels(fill);
            texture.Apply(false);

            var pixels = PresetMakerImage.Read(texture, PresetMakerImage.ReadMaxSize, out _, out _);

            AssertColor(pixels[5], Red, 0.02f);
        }

        [Test]
        public void 大きいテクスチャは長辺256に縮めて読む()
        {
            var texture = new Texture2D(512, 128, TextureFormat.RGBA32, false);
            _cleanup.Add(texture);

            PresetMakerImage.Read(texture, PresetMakerImage.ReadMaxSize, out int width, out int height);

            Assert.That((width, height), Is.EqualTo((256, 64)));
        }
    }
}
