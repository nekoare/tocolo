using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Preset;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>決めた色から残りの色をおすすめする計算（PresetSuggest）のテスト</summary>
    public class PresetSuggestTests
    {
        private static readonly Color Gray = H("808080");
        private static readonly Color Lock = H("7FB3E0");
        private static readonly string[] Dusk = { "1D2A4A", "4A5F8E", "A9BBDD", "F0C49A" };

        private static Color H(string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out var c);
            return new Color(c.r, c.g, c.b, 1f);
        }

        private static (string, IReadOnlyList<Color>) T(string id, params string[] hexes) => (id, hexes.Select(H).ToList());

        private static List<(string id, IReadOnlyList<Color> colors)> AllBuiltin() =>
            BuiltinColorSets.All.Select(s => (s.id, s.colors)).ToList();

        private static Vector3 Lch(Color c) => OklabConverter.SRGBToOklch(c);

        private static bool Close(Color a, Color b) =>
            Mathf.Abs(a.r - b.r) < 0.005f && Mathf.Abs(a.g - b.g) < 0.005f && Mathf.Abs(a.b - b.b) < 0.005f;

        private static float HueGap(float a, float b) => Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, b * Mathf.Rad2Deg));

        [Test]
        public void 用意した30組はどれも組むときの決まりに合う()
        {
            foreach (var set in BuiltinColorSets.All)
                Assert.That(PresetSuggest.FollowsRules(set.colors), Is.True, set.id);
        }

        [Test]
        public void 明るさの幅が狭い組は決まりに合わない()
        {
            Assert.That(PresetSuggest.FollowsRules(new[] { H("E0E0E0"), H("C8C8C8"), H("B0B0B0"), H("D07070") }), Is.False);
        }

        [Test]
        public void 強い色が3つある組は決まりに合わない()
        {
            Assert.That(PresetSuggest.FollowsRules(new[] { H("F2F0EC"), H("D9403A"), H("3060E0"), H("1EA050") }), Is.False);
        }

        [Test]
        public void 決めた色に近い色を持つ手本から_その色を置き換えた組が出る()
        {
            var result = PresetSuggest.Suggest(new[] { Lock, Gray, Gray, Gray }, new[] { true, false, false, false },
                new[] { T("dusk", Dusk) }, null);

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result[0].templateId, Is.EqualTo("dusk"));
            Assert.That(Close(result[0].colors[0], Lock), Is.True, "鍵の色は動かない");
            // 回しても明るさは変わらないので、残りの 3 色の明るさは dusk のどれかの明るさ
            var duskL = Dusk.Select(h => Lch(H(h)).x).ToList();
            foreach (var c in result[0].colors.Skip(1))
                Assert.That(duskL.Any(l => Mathf.Abs(l - Lch(c).x) < 0.01f), Is.True);
        }

        [Test]
        public void 色相が45度より離れた手本からは出ない()
        {
            var result = PresetSuggest.Suggest(new[] { Lock, Gray, Gray, Gray }, new[] { true, false, false, false },
                new[] { T("torii", "F4F1EC", "C73E2E", "26211F", "3F5B45") }, null);

            Assert.That(result, Is.Empty);
        }

        [Test]
        public void 色味の弱い色は回さず_色味のある色は色相を保ったまま回す()
        {
            // 8FA9C4 は色味の弱い色（彩度 0.049）、9A6A45 は色味のある茶色（彩度 0.081）
            var template = new[] { "3B5378", "8FA9C4", "F2EFE9", "9A6A45" };
            var result = PresetSuggest.Suggest(new[] { H("4A70A0"), Gray, Gray, Gray }, new[] { true, false, false, false },
                new[] { T("denim", template) }, null);

            Assert.That(result.Count, Is.EqualTo(1));
            float turn = Mathf.DeltaAngle(Lch(H("3B5378")).z * Mathf.Rad2Deg, Lch(H("4A70A0")).z * Mathf.Rad2Deg);
            foreach (var c in result[0].colors.Skip(1))
            {
                var lch = Lch(c);
                var source = template.Select(h => Lch(H(h))).OrderBy(s => Mathf.Abs(s.x - lch.x)).First();
                float expected = source.y >= PresetSuggest.RotateChroma ? source.z * Mathf.Rad2Deg + turn : source.z * Mathf.Rad2Deg;
                if (lch.y > 0.01f) Assert.That(HueGap(lch.z, expected * Mathf.Deg2Rad), Is.LessThan(2f), "彩度を下げて収めても色相は変えない");
            }
        }

        [Test]
        public void sRGBで表せない色は_明るさと色相を保ったまま彩度を下げて収める()
        {
            var outside = new Vector3(0.7f, 0.4f, 2.0f);

            var lch = Lch(PresetSuggest.FitToSRGB(outside));

            Assert.That(lch.x, Is.EqualTo(0.7f).Within(0.02f));
            Assert.That(HueGap(lch.z, 2.0f), Is.LessThan(2f));
            Assert.That(lch.y, Is.InRange(0.05f, 0.4f), "白や灰色に潰れない");
        }

        [Test]
        public void 灰色を固定すると_手本の色味の弱い色と入れ替わり_ほかの色は回さない()
        {
            var cafe = new[] { "6B4A35", "C6A07C", "EFE3D0", "2F4858" };
            var result = PresetSuggest.Suggest(new[] { Gray, Gray, Gray, Gray }, new[] { true, false, false, false },
                new[] { T("cafe", cafe) }, null);

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(Close(result[0].colors[0], Gray), Is.True);
            foreach (var c in result[0].colors.Skip(1))
                Assert.That(cafe.Any(h => Close(H(h), c)), Is.True, "手本の色そのまま");
            // 入れ替わったのは色味の弱い色（入れ替わらずに残った 3 色に、色味の弱い色が全部残ってはいない）
            var weak = cafe.Where(h => Lch(H(h)).y < PresetSuggest.RotateChroma).ToList();
            Assert.That(weak.All(h => result[0].colors.Skip(1).Any(c => Close(H(h), c))), Is.False);
        }

        [TestCase("FFFFFF")]
        [TestCase("000000")]
        public void 白や黒を固定しても_おすすめが出る(string hex)
        {
            var result = PresetSuggest.Suggest(new[] { H(hex), Gray, Gray, Gray }, new[] { true, false, false, false }, AllBuiltin(), null);

            Assert.That(result, Is.Not.Empty);
            Assert.That(result.All(r => Close(r.colors[0], H(hex))), Is.True);
        }

        [Test]
        public void 真っ白真っ黒の決まりは_固定した色には掛けない()
        {
            var colors = new[] { H("FFFFFF"), H("8FA9C4"), H("3B5378"), H("C08060") };

            Assert.That(PresetSuggest.FollowsRules(colors), Is.False);
            Assert.That(PresetSuggest.FollowsRules(colors, new[] { true, false, false, false }), Is.True);
        }

        [Test]
        public void 衣装の明るさの差に近い順に並ぶ()
        {
            var result = PresetSuggest.Suggest(new[] { Lock, Gray, Gray, Gray }, new[] { true, false, false, false },
                AllBuiltin(), new[] { 0.86f, 0.48f, 0.30f, 0.70f });

            Assert.That(result[0].templateId, Is.EqualTo("builtin.dusk"));
            Assert.That(result.Select(r => r.gap), Is.Ordered);
            Assert.That(result.Count, Is.LessThanOrEqualTo(PresetSuggest.MaxSuggestions));
        }

        [Test]
        public void 衣装の明るさが無ければ手本の順に並ぶ()
        {
            var templates = AllBuiltin();
            var result = PresetSuggest.Suggest(new[] { Lock, Gray, Gray, Gray }, new[] { true, false, false, false }, templates, null);

            var order = result.Select(r => templates.FindIndex(t => t.id == r.templateId)).ToList();
            Assert.That(order, Is.Ordered);
            Assert.That(result, Is.Not.Empty);
        }

        [Test]
        public void 同じ手本からは1件だけ()
        {
            var result = PresetSuggest.Suggest(new[] { Lock, Gray, Gray, Gray }, new[] { true, false, false, false },
                AllBuiltin(), new[] { 0.86f, 0.48f, 0.30f, 0.70f });

            Assert.That(result.Select(r => r.templateId), Is.Unique);
        }

        [Test]
        public void 鍵が無ければ何も出ない()
        {
            Assert.That(PresetSuggest.Suggest(new[] { Lock, Gray, Gray, Gray }, new[] { false, false, false, false }, AllBuiltin(), null), Is.Empty);
        }

        [Test]
        public void 全部に鍵があれば何も出ない()
        {
            Assert.That(PresetSuggest.Suggest(new[] { Lock, Gray, Gray, Gray }, new[] { true, true, true, true }, AllBuiltin(), null), Is.Empty);
        }

        [Test]
        public void 鍵の2つ目の色は残り_手本のいちばん近い色の代わりになる()
        {
            var peach = H("F0C49A");
            var result = PresetSuggest.Suggest(new[] { Lock, peach, Gray, Gray }, new[] { true, true, false, false },
                new[] { T("dusk", Dusk) }, null);

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(Close(result[0].colors[1], peach), Is.True);
            // dusk の桃色（いちばん近い色）は鍵の桃色の代わりになるので、残りの 2 色には出ない
            float peachL = Lch(peach).x;
            Assert.That(result[0].colors.Skip(2).All(c => Mathf.Abs(Lch(c).x - peachL) > 0.05f), Is.True);
        }

        [Test]
        public void 色が5色以上なら手本の色を鍵の無い所へ順に入れ_余りは今の色のまま()
        {
            var extra1 = H("405060");
            var extra2 = H("E0D0C0");
            var result = PresetSuggest.Suggest(new[] { Lock, Gray, Gray, Gray, extra1, extra2 }, new[] { true, false, false, false, false, false },
                new[] { T("dusk", Dusk) }, null);

            Assert.That(result.Count, Is.EqualTo(1));
            Assert.That(result[0].colors.Count, Is.EqualTo(6));
            Assert.That(Close(result[0].colors[4], extra1), Is.True);
            Assert.That(Close(result[0].colors[5], extra2), Is.True);
            Assert.That(result[0].colors.Skip(1).Take(3).Any(c => Close(c, Gray)), Is.False);
        }

        [Test]
        public void 明るさの差の食い違いは_明るさの順に並べた2色ずつの差で測る()
        {
            Assert.That(PresetSuggest.ContrastGap(new[] { 0.9f, 0.5f, 0.3f }, new[] { 0.8f, 0.4f, 0.2f }), Is.EqualTo(0f).Within(1e-5f));
            Assert.That(PresetSuggest.ContrastGap(new[] { 0.3f, 0.9f }, new[] { 0.6f, 0.3f }), Is.EqualTo(0.3f).Within(1e-5f));
        }

        [Test]
        public void 明るさの数が違えば_広い順に少ない方の数だけ比べる()
        {
            Assert.That(PresetSuggest.ContrastGap(new[] { 0.9f, 0.3f }, new[] { 0.8f, 0.2f, 0.5f }), Is.EqualTo(0f).Within(1e-5f));
        }
    }
}
