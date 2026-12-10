using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Preset;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 種どうしの明るさ違いの関係と、島ごとの基準の種を決める計算のテスト
    /// </summary>
    public class PresetIslandsTests
    {
        private const float Lref = 0.5f;

        // 色味を明るさに比例させた、同じ色の明るい側と暗い側
        private static readonly Vector3 Lit = new Vector3(0.5f, 0.02f, -0.03f);
        private static readonly Vector3 Shade = new Vector3(0.3f, 0.012f, -0.018f);
        // 色味の違う色（金の縁取り）
        private static readonly Vector3 Gold = new Vector3(0.8f, 0.01f, 0.1f);

        private static bool[,] Links(params Vector3[] seeds) => PresetIslands.ShadeLinks(seeds, Lref);

        [Test]
        public void 色味が同じで明るさの違う種は明るさ違いとみなす()
        {
            var links = Links(Lit, Shade);

            Assert.That(links[0, 1], Is.True);
            Assert.That(links[1, 0], Is.True);
        }

        [Test]
        public void 色味の違う種は明るさ違いとみなさない()
        {
            Assert.That(Links(Lit, Gold)[0, 1], Is.False);
        }

        [Test]
        public void 明るさがほとんど同じ種は明るさ違いとみなさない()
        {
            // 白とうすい水色のように、色味の差は小さくても明るさの差が無い色は別の色として残す
            var white = new Vector3(0.95f, 0f, 0f);
            var paleBlue = new Vector3(0.94f, -0.01f, -0.02f);

            Assert.That(Links(white, paleBlue)[0, 1], Is.False);
        }

        [Test]
        public void 種は自分自身と明るさ違いの関係にある()
        {
            Assert.That(Links(Lit)[0, 0], Is.True);
        }

        [Test]
        public void 色を決めている種は_画素の種が島の基準の陰なら基準の種()
        {
            var links = Links(Lit, Shade, Gold);

            Assert.That(PresetIslands.DecidingSeed(1, 0, links), Is.EqualTo(0));
        }

        [Test]
        public void 色を決めている種は_画素の種が基準の陰でなければ画素の種()
        {
            var links = Links(Lit, Shade, Gold);

            Assert.That(PresetIslands.DecidingSeed(2, 0, links), Is.EqualTo(2));
        }

        [Test]
        public void 画素がどの種でもなければ基準の種_基準が無ければ画素の種()
        {
            var links = Links(Lit, Shade, Gold);

            Assert.That(PresetIslands.DecidingSeed(-1, 0, links), Is.EqualTo(0));
            Assert.That(PresetIslands.DecidingSeed(2, -1, links), Is.EqualTo(2));
        }

        [Test]
        public void 島の基準はいちばん多い種になる()
        {
            var seeds = new[] { Lit, Gold };

            Assert.That(PresetIslands.ChooseAnchor(new[] { 10, 90 }, seeds, Links(seeds), Lref), Is.EqualTo(1));
        }

        [Test]
        public void 影の多い島でも明るい方が15パーセント以上あれば明るい方が基準になる()
        {
            var seeds = new[] { Lit, Shade };

            Assert.That(PresetIslands.ChooseAnchor(new[] { 30, 70 }, seeds, Links(seeds), Lref), Is.EqualTo(0));
        }

        [Test]
        public void 明るい方が15パーセント未満なら多い方が基準のまま()
        {
            var seeds = new[] { Lit, Shade };

            Assert.That(PresetIslands.ChooseAnchor(new[] { 10, 90 }, seeds, Links(seeds), Lref), Is.EqualTo(1));
        }

        // 基準（Lit）より暗く、色味の違う色（濃い紫のグラデーションの暗い側）
        private static readonly Vector3 DeepPurple = new Vector3(0.3f, 0.06f, -0.1f);
        private static readonly Vector3 DarkerPurple = new Vector3(0.2f, 0.05f, -0.09f);
        // DeepPurple の陰ではない、それより暗い色
        private static readonly Vector3 DarkGold = new Vector3(0.15f, 0.03f, 0.05f);

        private static int FarEnd(int[] counts, Vector3[] seeds, int[] seedSlots, int anchor = 0) =>
            PresetIslands.ChooseFarEnd(counts, seeds, Links(seeds), anchor, seedSlots, Lref);

        [Test]
        public void 基準より暗く別の枠の種が島の十分な広さを占めれば_もう一方の端になる()
        {
            Assert.That(FarEnd(new[] { 60, 40 }, new[] { Lit, DeepPurple }, new[] { 0, 1 }), Is.EqualTo(1));
        }

        [Test]
        public void 端の候補が複数あれば_基準から明るさのいちばん離れた種()
        {
            Assert.That(FarEnd(new[] { 50, 25, 25 }, new[] { Lit, DeepPurple, DarkerPurple }, new[] { 0, 1, 2 }), Is.EqualTo(2));
        }

        [Test]
        public void 基準の陰の種は_別の枠でも端にしない()
        {
            Assert.That(FarEnd(new[] { 60, 40 }, new[] { Lit, Shade }, new[] { 0, 1 }), Is.EqualTo(-1));
        }

        [Test]
        public void 基準と同じ枠の種は_端にしない()
        {
            Assert.That(FarEnd(new[] { 60, 40 }, new[] { Lit, DeepPurple }, new[] { 0, 0 }), Is.EqualTo(-1));
        }

        [Test]
        public void 島の一割に満たない種は_端にしない()
        {
            Assert.That(FarEnd(new[] { 95, 5 }, new[] { Lit, DeepPurple }, new[] { 0, 1 }), Is.EqualTo(-1));
        }

        [Test]
        public void 基準より明るい別の枠の種も_端になる()
        {
            // 暗い色が広くて基準になり、明るい側へ向かうグラデーション
            Assert.That(FarEnd(new[] { 60, 40 }, new[] { DeepPurple, Lit }, new[] { 0, 1 }), Is.EqualTo(1));
        }

        [Test]
        public void 明るい側と暗い側の両方に候補があれば_基準から明るさのいちばん離れた種()
        {
            // 基準 DeepPurple（L 0.3）から、DarkGold（0.15）より Gold（0.8）の方が離れている
            Assert.That(FarEnd(new[] { 40, 30, 30 }, new[] { DeepPurple, DarkGold, Gold }, new[] { 0, 1, 2 }), Is.EqualTo(2));
        }

        [Test]
        public void 画素の無い島は基準が無い()
        {
            var seeds = new[] { Lit, Shade };

            Assert.That(PresetIslands.ChooseAnchor(new[] { 0, 0 }, seeds, Links(seeds), Lref), Is.EqualTo(-1));
        }

        [Test]
        public void 基準の明るさ違いの種は基準の枠に入り_別の色の種は自分の枠のまま()
        {
            var links = Links(Lit, Shade, Gold);
            var seedSlots = new List<int> { 0, 1, 2 };

            Assert.That(PresetIslands.SlotOf(1, 0, links, seedSlots), Is.EqualTo(0));
            Assert.That(PresetIslands.SlotOf(2, 0, links, seedSlots), Is.EqualTo(2));
        }

        [Test]
        public void 島ごとに島の三角形が覆う画素の種を数える()
        {
            // 4×4 の種の地図: 左半分が種 0、右半分が種 1。島 0 は左半分、島 1 は右半分を覆う四角形（三角形 2 つずつ）
            const int size = 4;
            var map = new byte[size * size];
            for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) map[y * size + x] = (byte)(x < 2 ? 0 : 1);
            var uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0.5f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 1f), new Vector2(1f, 1f),
            };
            var triangles = new[] { 0, 1, 2, 2, 1, 3, 4, 5, 6, 6, 5, 7 };
            var chartOfTriangle = new[] { 0, 0, 1, 1 };

            var counts = PresetIslands.CountSeedsPerChart(map, size, size, uv, triangles, chartOfTriangle, 2, Vector2.one, Vector2.zero, 2);

            Assert.That(counts[0], Is.EqualTo(new[] { 8, 0 }));
            Assert.That(counts[1], Is.EqualTo(new[] { 0, 8 }));
        }

        [Test]
        public void どの種でもない画素は数えない()
        {
            const int size = 2;
            var map = new byte[] { 0, 255, 255, 255 };
            var uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            var triangles = new[] { 0, 1, 2, 2, 1, 3 };

            var counts = PresetIslands.CountSeedsPerChart(map, size, size, uv, triangles, new[] { 0, 0 }, 1, Vector2.one, Vector2.zero, 1);

            Assert.That(counts[0], Is.EqualTo(new[] { 1 }));
        }

        [Test]
        public void 基準が無いか種が無ければ置き換えない()
        {
            var links = Links(Lit, Shade);
            var seedSlots = new List<int> { 0, 1 };

            Assert.That(PresetIslands.SlotOf(1, -1, links, seedSlots), Is.EqualTo(1));
            Assert.That(PresetIslands.SlotOf(-1, 0, links, seedSlots), Is.EqualTo(-1));
        }
    }
}
