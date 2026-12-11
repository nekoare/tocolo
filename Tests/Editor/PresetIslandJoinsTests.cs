using Nekoare.ClickRecolor.Editor.Preset;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    public class PresetIslandJoinsTests
    {
        private const float Reference = 0.6f;
        private static readonly Vector3 Pink = new Vector3(0.80f, 0.10f, 0.02f);
        private static readonly Vector3 DarkPink = new Vector3(0.55f, 0.08f, 0.01f);
        private static readonly Vector3 Blue = new Vector3(0.55f, -0.03f, -0.12f);
        private static readonly Vector3 LightBlue = new Vector3(0.80f, -0.02f, -0.08f);
        private static readonly Vector3 Green = new Vector3(0.70f, -0.12f, 0.08f);
        private static readonly Vector3 Yellow = new Vector3(0.90f, -0.01f, 0.15f);

        private static Vector3 ShownBy(Vector4 map, Vector4 bias, Vector3 seed) => PresetIslandJoins.Shown(seed, map, bias, Reference);

        private static void AssertClose(Vector3 actual, Vector3 expected, string message = null)
            => Assert.That((actual - expected).magnitude, Is.LessThan(1e-3f), $"{message} actual={actual} expected={expected}");

        [Test]
        public void 枠の変え方で種を変えると_枠の目標の色になる()
        {
            var (map, bias) = PresetSplit.SlotMap(Pink, Blue, Reference);

            AssertClose(PresetIslandJoins.Shown(Pink, map, bias, Reference), Blue);
        }

        [Test]
        public void 変更先の島に端が無ければ_1つ目の島の基準の種が変更先の基準の今の色になる()
        {
            var result = PresetIslandJoins.Build(Pink, null, Blue, Green, null, null, Reference);

            Assert.That(result.hasEnd, Is.False);
            AssertClose(ShownBy(result.anchorMap, result.anchorBias, Pink), Green);
        }

        [Test]
        public void 変更先の島に端が無ければ_1つ目の島に端があってもつながない()
        {
            var result = PresetIslandJoins.Build(Pink, DarkPink, Blue, Green, null, null, Reference);

            Assert.That(result.hasEnd, Is.False);
        }

        [Test]
        public void 両方に端があると_明るい方どうし暗い方どうしを組にする()
        {
            // 1 つ目は基準が明るい側、2 つ目は基準が暗い側
            var result = PresetIslandJoins.Build(Pink, DarkPink, Blue, Green, LightBlue, Yellow, Reference);

            Assert.That(result.hasEnd, Is.True);
            AssertClose(ShownBy(result.anchorMap, result.anchorBias, Pink), Yellow, "明るいピンクは明るい側の今の色へ");
            AssertClose(ShownBy(result.endMap, result.endBias, DarkPink), Green, "暗いピンクは暗い側の今の色へ");
        }

        [Test]
        public void 両方に端があり明暗の向きが同じなら_基準どうし端どうしを組にする()
        {
            var result = PresetIslandJoins.Build(Pink, DarkPink, LightBlue, Yellow, Blue, Green, Reference);

            AssertClose(ShownBy(result.anchorMap, result.anchorBias, Pink), Yellow);
            AssertClose(ShownBy(result.endMap, result.endBias, DarkPink), Green);
        }

        [Test]
        public void 一つ目の島に端が無ければ_変更先の明るさの差だけずらした仮の端でつなぐ()
        {
            var result = PresetIslandJoins.Build(Pink, null, LightBlue, Yellow, Blue, Green, Reference);

            Assert.That(result.hasEnd, Is.True);
            Assert.That(result.endBias.w, Is.EqualTo(Pink.x + (Blue.x - LightBlue.x)).Within(1e-5f), "仮の端の明るさ");
            Assert.That(result.anchorBias.w, Is.EqualTo(Pink.x).Within(1e-5f));
            AssertClose(ShownBy(result.anchorMap, result.anchorBias, Pink), Yellow);
        }

        [Test]
        public void 変え方には目標の明るさと種の明るさを持たせる()
        {
            var result = PresetIslandJoins.Build(Pink, null, Blue, Green, null, null, Reference);

            Assert.That(result.anchorBias.z, Is.EqualTo(Green.x).Within(1e-5f));
            Assert.That(result.anchorBias.w, Is.EqualTo(Pink.x).Within(1e-5f));
        }

        [Test]
        public void 一つ目の島の端は_別の枠でなくても基準から明るさのいちばん離れた種になる()
        {
            var seeds = new[] { Pink, Blue, Yellow };
            var links = new bool[3, 3];
            for (int i = 0; i < 3; i++) links[i, i] = true;

            int end = PresetIslandJoins.ChooseOwnEnd(new[] { 60, 25, 15 }, seeds, links, 0, Reference);

            Assert.That(end, Is.EqualTo(1), "黄は明るさが近く、青のほうが離れている");
        }

        [Test]
        public void 一つ目の島の端は_明るさ違いの種と少ない種を選ばない()
        {
            var seeds = new[] { Pink, DarkPink, Blue };
            var links = new bool[3, 3];
            for (int i = 0; i < 3; i++) links[i, i] = true;
            links[0, 1] = links[1, 0] = true;

            int end = PresetIslandJoins.ChooseOwnEnd(new[] { 90, 50, 5 }, seeds, links, 0, Reference);

            Assert.That(end, Is.EqualTo(-1));
        }

        private static (Vector4[] maps, Vector4[] biases) SlotMapsOf(params (Vector3 seed, Vector3 target)[] slots)
        {
            var maps = new Vector4[16];
            var biases = new Vector4[16];
            for (int i = 0; i < slots.Length; i++) (maps[i], biases[i]) = PresetSplit.SlotMap(slots[i].seed, slots[i].target, Reference);
            return (maps, biases);
        }

        private static readonly Vector3 Nudge = new Vector3(0.005f, 0.002f, 0f);

        [Test]
        public void 覚えた色に近い種が無ければ_島の上書きは効かない()
        {
            var seeds = new[] { Pink, Blue };
            var (maps, biases) = SlotMapsOf((Pink, Yellow), (Blue, Green));
            var join = new RecolorPresetIslandJoin { fromAnchor = Yellow, toAnchor = Blue };

            Assert.That(PresetIslandJoins.Resolve(join, seeds, new[] { 0, 1 }, maps, biases, 1f, 1f, Reference), Is.Null);
        }

        [Test]
        public void 覚えた色はいちばん近い種へ付け直し_1つ目の島はその種の枠の今の色になる()
        {
            var seeds = new[] { Pink, Blue };
            var (maps, biases) = SlotMapsOf((Pink, Yellow), (Blue, Green));
            var join = new RecolorPresetIslandJoin { fromAnchor = Pink + Nudge, toAnchor = Blue - Nudge };

            var result = PresetIslandJoins.Resolve(join, seeds, new[] { 0, 1 }, maps, biases, 1f, 1f, Reference);

            Assert.That(result.HasValue, Is.True);
            Assert.That(result.Value.hasEnd, Is.False);
            var shown = PresetIslandJoins.Shown(Pink, result.Value.anchorMap, result.Value.anchorBias, Reference);
            Assert.That((shown - Green).magnitude, Is.LessThan(0.002f));
        }

        [Test]
        public void 変更先に端があれば_1つ目の島も端の種の今の色へつなぐ()
        {
            var seeds = new[] { Pink, DarkPink, LightBlue, Blue };
            var (maps, biases) = SlotMapsOf((Pink, Yellow), (DarkPink, Yellow), (LightBlue, Yellow), (Blue, Green));
            var join = new RecolorPresetIslandJoin
            {
                fromAnchor = Pink, hasFromEnd = true, fromEnd = DarkPink,
                toAnchor = LightBlue, hasToEnd = true, toEnd = Blue,
            };

            var result = PresetIslandJoins.Resolve(join, seeds, new[] { 0, 1, 2, 3 }, maps, biases, 1f, 1f, Reference);

            Assert.That(result.HasValue && result.Value.hasEnd, Is.True);
            var end = PresetIslandJoins.Shown(DarkPink, result.Value.endMap, result.Value.endBias, Reference);
            Assert.That((end - Green).magnitude, Is.LessThan(0.002f), "暗い端は変更先の暗い端（緑）");
        }

        private static float Hue(Vector3 lab) => Mathf.Atan2(lab.z, lab.y) * Mathf.Rad2Deg;

        [Test]
        public void 島の色の開きに合わせた床で作ると_基準と色相の違う色も2つ目の色相になる()
        {
            // 基準はピンク寄りの紫、同じ島に青寄りの紫が混ざる。2 つ目の色は青
            var anchor = new Vector3(0.525f, 0.037f, -0.008f);
            var bluish = new Vector3(0.375f, 0.019f, -0.036f);
            var target = new Vector3(0.610f, -0.018f, -0.048f);
            float floor = PresetSplit.ChromaFloorFor(anchor, new[] { bluish }, Reference);

            var result = PresetIslandJoins.Build(anchor, null, anchor, target, null, null, Reference, floor);

            AssertClose(ShownBy(result.anchorMap, result.anchorBias, anchor), target, "基準はちょうど 2 つ目の色");
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(Hue(ShownBy(result.anchorMap, result.anchorBias, bluish)), Hue(target))), Is.LessThan(12f),
                "青寄りの紫も青（色の違いが回って水色にならない）");
        }

        [Test]
        public void 色が1つの島の床は_いつもの床()
        {
            Assert.That(PresetSplit.ChromaFloorFor(Pink, new Vector3[0], Reference), Is.EqualTo(PresetSplit.ChromaFloor));
        }
    }
}
