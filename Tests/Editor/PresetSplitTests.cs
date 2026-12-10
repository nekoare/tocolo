using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Preset;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// プリセットを当てる範囲の色を、種（代表の色）と枠に分ける計算のテスト
    /// </summary>
    public class PresetSplitTests
    {
        private const float Lw = RecolorPresetEdit.DefaultLightnessWeight;
        private const float Cw = RecolorPresetEdit.DefaultChromaWeight;
        private const float Max = PresetSplit.NearDistance;

        private static Vector3 Lab(string hex)
        {
            Assert.That(ColorUtility.TryParseHtmlString("#" + hex, out var color), Is.True, hex);
            return OklabConverter.LinearRGBToOklab(OklabConverter.SRGBToLinear(color));
        }

        private static List<Vector3> Pixels(params (Vector3 lab, int count)[] groups) =>
            groups.SelectMany(g => Enumerable.Repeat(g.lab, g.count)).ToList();

        private static List<Vector3> Seeds(List<Vector3> pixels, int maxSeeds = 12) =>
            PresetSplit.FindSeeds(pixels, Lw, Cw, maxSeeds);

        [Test]
        public void 離れた2色の画素からは_種が2つ見つかり_多い色が先に来る()
        {
            var red = Lab("D03030");
            var blue = Lab("3050D0");
            var seeds = Seeds(Pixels((blue, 30), (red, 70)));

            Assert.That(seeds.Count, Is.EqualTo(2));
            Assert.That(PresetSplit.Distance(seeds[0], red, Lw, Cw), Is.LessThan(0.01f));
            Assert.That(PresetSplit.Distance(seeds[1], blue, Lw, Cw), Is.LessThan(0.01f));
        }

        [Test]
        public void 明るさだけ違う画素は_同じ色の影として1つの種にまとまる()
        {
            var baseLab = Lab("C07070");
            var shade = baseLab + new Vector3(-0.1f, 0f, 0f);

            Assert.That(Seeds(Pixels((baseLab, 70), (shade, 30))).Count, Is.EqualTo(1));
        }

        [Test]
        public void 白とうすい水色は_別の種になる()
        {
            var seeds = Seeds(Pixels((Lab("F6F7F6"), 60), (Lab("E2F3FC"), 40)));

            Assert.That(seeds.Count, Is.EqualTo(2));
        }

        [Test]
        public void 種の数は_maxSeedsを超えない()
        {
            var pixels = Pixels((Lab("D03030"), 10), (Lab("30D030"), 10), (Lab("3030D0"), 10), (Lab("D0D030"), 10));

            Assert.That(Seeds(pixels, 3).Count, Is.EqualTo(3));
        }

        [Test]
        public void 画素が無ければ_種も無い()
        {
            Assert.That(Seeds(new List<Vector3>()), Is.Empty);
        }

        [Test]
        public void 残りがごくわずかになったら_そこで種探しを止める()
        {
            // 全体の 1% の青は StopRemaining（2%）以下なので種にしない
            var seeds = Seeds(Pixels((Lab("D03030"), 99), (Lab("3050D0"), 1)));

            Assert.That(seeds.Count, Is.EqualTo(1));
        }

        [Test]
        public void どの種からも遠い画素は_Nearestが負になる()
        {
            var seeds = new List<Vector3> { Lab("D03030") };

            Assert.That(PresetSplit.Nearest(Lab("3050D0"), seeds, Lw, Cw, Max), Is.EqualTo(-1));
        }

        [Test]
        public void 画素は_いちばん近い種の番号になる()
        {
            var seeds = new List<Vector3> { Lab("D03030"), Lab("3050D0") };

            Assert.That(PresetSplit.Nearest(Lab("D43434"), seeds, Lw, Cw, Max), Is.EqualTo(0));
            Assert.That(PresetSplit.Nearest(Lab("2C4CD4"), seeds, Lw, Cw, Max), Is.EqualTo(1));
        }

        [Test]
        public void 種ごとの画素数は_Nearestで数える()
        {
            var red = Lab("D03030");
            var blue = Lab("3050D0");
            var pixels = Pixels((red, 7), (blue, 3), (Lab("30D030"), 5));

            var areas = PresetSplit.Areas(pixels, new List<Vector3> { red, blue }, Lw, Cw, Max);

            Assert.That(areas, Is.EqualTo(new[] { 7f, 3f }));
        }

        [Test]
        public void 種が枠より多いとき_色相の近い種が同じ枠に入り_広い組が枠0になる()
        {
            var seeds = new List<Vector3> { Lab("D03030"), Lab("D07030"), Lab("3050D0") };
            var areas = new[] { 20f, 20f, 30f };

            var slots = PresetSplit.AssignSlots(seeds, areas, 2, 0f);

            Assert.That(slots[0], Is.EqualTo(slots[1]));
            Assert.That(slots[0], Is.EqualTo(0));
            Assert.That(slots[2], Is.EqualTo(1));
        }

        private static Vector3 Lch(float lightness, float chroma, float hueDegrees) =>
            new Vector3(lightness, chroma * Mathf.Cos(hueDegrees * Mathf.Deg2Rad), chroma * Mathf.Sin(hueDegrees * Mathf.Deg2Rad));

        [Test]
        public void 同じ色相で明るさの違う種は_色相の小さな揺れではなく明るさの近い種どうしが同じ枠に入る()
        {
            // 色相だけでまとめると -40° と -42°・-60° と -58° が組になり、明るさ 0.3 と 0.85 が同じ枠に混ざる
            var seeds = new List<Vector3> { Lch(0.3f, 0.1f, -40f), Lch(0.35f, 0.1f, -60f), Lch(0.85f, 0.1f, -42f), Lch(0.9f, 0.1f, -58f) };

            var slots = PresetSplit.AssignSlots(seeds, new[] { 10f, 10f, 10f, 10f }, 2, 0f);

            Assert.That(slots[0], Is.EqualTo(slots[1]), "暗い 2 つ");
            Assert.That(slots[2], Is.EqualTo(slots[3]), "明るい 2 つ");
            Assert.That(slots[0], Is.Not.EqualTo(slots[2]));
        }

        [Test]
        public void 明るさが近くても色相の大きく違う種は_別の枠に入る()
        {
            var seeds = new List<Vector3> { Lch(0.6f, 0.1f, 30f), Lch(0.8f, 0.1f, 35f), Lch(0.6f, 0.1f, 200f) };

            var slots = PresetSplit.AssignSlots(seeds, new[] { 10f, 10f, 10f }, 2, 0f);

            Assert.That(slots[0], Is.EqualTo(slots[1]));
            Assert.That(slots[2], Is.Not.EqualTo(slots[0]));
        }

        [Test]
        public void 種が枠より少なければ_広い種から順に別々の枠に入る()
        {
            var seeds = new List<Vector3> { Lab("3050D0"), Lab("D03030") };
            var areas = new[] { 10f, 40f };

            var slots = PresetSplit.AssignSlots(seeds, areas, 4, 0f);

            Assert.That(slots, Is.EqualTo(new[] { 1, 0 }));
        }

        [Test]
        public void 広さが並びの順でなくても_結果は元の種の並びで返る()
        {
            var seeds = new List<Vector3> { Lab("D03030"), Lab("3050D0"), Lab("30D030") };
            var areas = new[] { 5f, 50f, 20f };

            var slots = PresetSplit.AssignSlots(seeds, areas, 3, 0f);

            Assert.That(slots, Is.EqualTo(new[] { 2, 0, 1 }));
        }

        [Test]
        public void 広さが0の種があっても_落ちずに枠が決まる()
        {
            var seeds = new List<Vector3> { Lab("D03030"), Lab("3050D0"), Lab("30D030") };
            var areas = new[] { 0f, 0f, 0f };

            var slots = PresetSplit.AssignSlots(seeds, areas, 2, 0f);

            Assert.That(slots.Length, Is.EqualTo(3));
            Assert.That(slots.All(s => s >= 0 && s < 2), Is.True);
        }

        [Test]
        public void 種が無ければ_枠も空()
        {
            Assert.That(PresetSplit.AssignSlots(new List<Vector3>(), new float[0], 3, 0f), Is.Empty);
        }

        [Test]
        public void mergeDistance以内の種は_枠が足りていても同じ枠に入る()
        {
            var seeds = new List<Vector3> { Lab("D03030"), Lab("D43434"), Lab("3050D0") };
            var areas = new[] { 20f, 10f, 30f };

            var slots = PresetSplit.AssignSlots(seeds, areas, 3, 0.05f);

            Assert.That(slots[0], Is.EqualTo(slots[1]));
            Assert.That(slots[2], Is.Not.EqualTo(slots[0]));
        }

        [Test]
        public void 同じ色にする種は_明るさの帯をまたいでも合わせる先の枠に入り_ほかの種の枠は変わらない()
        {
            // 淡い色の服のテクスチャから取った種に近い並び。2 が袖、5 が体。自動では袖が白（0・1）の組、体が中くらいの組に入る
            var seeds = new List<Vector3>
            {
                Lch(0.947f, 0.006f, -108f), Lch(0.856f, 0.023f, -103f), Lch(0.855f, 0.037f, -82f), Lch(0.586f, 0.083f, -75f),
                Lch(0.406f, 0.097f, -76f), Lch(0.765f, 0.055f, -82f), Lch(0.676f, 0.071f, -82f), Lch(0.404f, 0.115f, -81f),
            };
            var areas = new[] { 28f, 13f, 12f, 7f, 7f, 7f, 6f, 6f };
            var automatic = PresetSplit.AssignSlots(seeds, areas, 3, 0.3f);
            Assume.That(automatic[2], Is.Not.EqualTo(automatic[5]), "自動では袖と体が別の枠");

            var slots = PresetSplit.AssignSlots(seeds, areas, 3, 0.3f, new[] { (2, 5) });

            Assert.That(slots[2], Is.EqualTo(slots[5]), "袖が体の枠へ");
            // 袖と同じ組だった白まで体の枠へ連れて行かない
            Assert.That(slots[0], Is.Not.EqualTo(slots[5]));
            Assert.That(slots[0], Is.EqualTo(slots[1]));
            Assert.That(slots[3], Is.EqualTo(slots[5]), "体の組の仲間はそのまま");
        }

        [Test]
        public void 移した種しかいなかった枠は無くなり_枠の番号は詰める()
        {
            var seeds = new List<Vector3> { Lab("D03030"), Lab("3050D0"), Lab("30D030") };
            var areas = new[] { 30f, 20f, 10f };

            var slots = PresetSplit.AssignSlots(seeds, areas, 3, 0f, new[] { (1, 0) });

            Assert.That(slots, Is.EqualTo(new[] { 0, 0, 1 }));
        }

        [Test]
        public void 覚えた色はいちばん近い種に付け直し_近い種が無ければ効かない()
        {
            var seeds = new List<Vector3> { Lab("D03030"), Lab("3050D0"), Lab("30D030") };
            var joins = new List<RecolorPresetJoin>
            {
                new RecolorPresetJoin { from = Lab("D23232"), to = Lab("3252D2") },
                new RecolorPresetJoin { from = Lab("D03030"), to = Lab("F0F000") },
            };

            var resolved = PresetJoins.Resolve(seeds, joins, Lw, Cw, Max);

            Assert.That(resolved, Is.EqualTo(new[] { (0, 1), (-1, -1) }));
        }

        [Test]
        public void 移す種と合わせる先が同じ種になる組は_効かない()
        {
            var seeds = new List<Vector3> { Lab("D03030"), Lab("3050D0") };
            var joins = new List<RecolorPresetJoin> { new RecolorPresetJoin { from = Lab("D03030"), to = Lab("D23232") } };

            Assert.That(PresetJoins.Resolve(seeds, joins, Lw, Cw, Max), Is.EqualTo(new[] { (-1, -1) }));
        }

        private static Color Srgb(string hex)
        {
            Assert.That(ColorUtility.TryParseHtmlString("#" + hex, out var color), Is.True, hex);
            return color;
        }

        [Test]
        public void 枠の色は広さの順ではなく明るさの順に当たる()
        {
            // 広い暗い枠（0）と狭い明るい枠（1）。プリセットは明るい色が先に並ぶ
            var seeds = new List<Vector3> { Lab("302830"), Lab("E8E0F0") };
            var colors = new[] { Srgb("F6F2F2"), Srgb("2A2628") };

            var match = PresetSplit.MatchColorsByLightness(seeds, new[] { 50f, 10f }, new[] { 0, 1 }, colors);

            Assert.That(match, Is.EqualTo(new[] { 1, 0 }), "暗い枠に暗い色・明るい枠に明るい色");
        }

        [Test]
        public void プリセットの色が枠より多いときは_明るさの近い色を明るさの順を崩さずに選ぶ()
        {
            var seeds = new List<Vector3> { Lab("505050"), Lab("A8A8A8") };
            var colors = new[] { Srgb("FFFFFF"), Srgb("101010"), Srgb("B0B0B0"), Srgb("585858") };

            var match = PresetSplit.MatchColorsByLightness(seeds, new[] { 10f, 10f }, new[] { 0, 1 }, colors);

            Assert.That(match, Is.EqualTo(new[] { 3, 2 }));
        }

        [Test]
        public void 枠の明るさは_枠に入った種の明るさを広さで重み付けした平均で見る()
        {
            // 枠 0 は暗い種（広い）と明るい種（狭い）の組。ただの平均なら枠 1 より明るいが、広さで重み付けると暗い側に寄る
            var seeds = new List<Vector3> { Lab("202020"), Lab("F0F0F0"), Lab("505050") };
            var colors = new[] { Srgb("FFFFFF"), Srgb("000000") };

            var match = PresetSplit.MatchColorsByLightness(seeds, new[] { 90f, 10f, 30f }, new[] { 0, 0, 1 }, colors);

            Assert.That(match, Is.EqualTo(new[] { 1, 0 }));
        }

        [Test]
        public void 明るさの基準は画素の明るさの中央値になる()
        {
            var pixels = new List<Vector3> { new Vector3(0.2f, 0f, 0f), new Vector3(0.9f, 0f, 0f), new Vector3(0.5f, 0f, 0f) };

            Assert.That(PresetSplit.ReferenceLightness(pixels), Is.EqualTo(0.5f).Within(1e-5f));
        }

        [Test]
        public void 画素が無いときの明るさの基準は既定値になる()
        {
            Assert.That(PresetSplit.ReferenceLightness(new List<Vector3>()), Is.EqualTo(PresetSplit.DefaultReferenceLightness));
        }

        [Test]
        public void 明るさの基準は極端な値に寄りすぎない()
        {
            Assert.That(PresetSplit.ReferenceLightness(new List<Vector3> { new Vector3(0.05f, 0f, 0f) }), Is.EqualTo(0.2f).Within(1e-5f));
            Assert.That(PresetSplit.ReferenceLightness(new List<Vector3> { new Vector3(1f, 0f, 0f) }), Is.EqualTo(0.95f).Within(1e-5f));
        }

        [Test]
        public void 色味を明るさに比例させた明るい色と暗い色は_陰影の座標で色味がそろう()
        {
            var dark = PresetSplit.Embed(new Vector3(0.25f, 0.0125f, -0.01875f), 0.5f);
            var light = PresetSplit.Embed(new Vector3(0.50f, 0.025f, -0.0375f), 0.5f);

            Assert.That(dark.y, Is.EqualTo(light.y).Within(1e-5f));
            Assert.That(dark.z, Is.EqualTo(light.z).Within(1e-5f));
            Assert.That(light.x, Is.GreaterThan(dark.x));
        }

        [Test]
        public void presetEditsは最初は空で_運び役の印は保存されない()
        {
            var go = new GameObject("PresetSplitTests");
            try
            {
                var component = go.AddComponent<ClickRecolor>();
                Assert.That(component.presetEdits, Is.Not.Null.And.Empty);

                var edit = RecolorEdit.CreateNew();
                edit.preset = RecolorPresetEdit.CreateNew();
                Assert.That(JsonUtility.ToJson(edit), Does.Not.Contain("\"preset\""));
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
