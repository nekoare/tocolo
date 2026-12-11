using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.Pipeline;
using Nekoare.ClickRecolor.Editor.Preset;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// プリセットの編集の枠の地図（GPU）のテスト。地図の画素は枠の番号（どの枠でもなければ 255）
    /// </summary>
    public class PresetLabelsTests
    {
        private const int Size = 32;
        private const byte None = 255;

        private static readonly Color Red = new Color(0.8f, 0.05f, 0.05f, 1f);
        private static readonly Color Blue = new Color(0.05f, 0.1f, 0.8f, 1f);

        private readonly List<Object> _cleanup = new List<Object>();
        private readonly List<RenderTexture> _masks = new List<RenderTexture>();
        private readonly List<RenderTexture> _works = new List<RenderTexture>();

        [SetUp]
        public void SetUp()
        {
            if (!SystemInfo.supportsComputeShaders
                || !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.R8)
                || !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf))
            {
                Assert.Ignore("この環境はcompute shader（R8 / ARGBHalfへの書き込み）に対応していません");
            }
            Assert.That(PresetLabels.IsAvailable, Is.True, "PresetLabel.computeが読み込めません（.metaのGUIDを確認）");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var rt in _masks) MaskTextures.Destroy(rt);
            _masks.Clear();
            foreach (var rt in _works) RecolorPipeline.DestroyWorkTexture(rt);
            _works.Clear();
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        /// <summary>画素 (x, y) の色を colorAt(x, y) にした線形の作業 RT</summary>
        private RenderTexture MakeSource(System.Func<int, int, Color> colorAt)
        {
            var pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) pixels[y * Size + x] = colorAt(x, y);
            var tex = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
            };
            _cleanup.Add(tex);
            tex.SetPixels(pixels);
            tex.Apply(false);
            var rt = RecolorPipeline.CreateWorkTexture(Size, Size, "PresetLabelsTests_Source");
            _works.Add(rt);
            var previous = RenderTexture.active;
            try
            {
                // どちらも Linear なので色空間の変換は掛からない
                Graphics.Blit(tex, rt);
            }
            finally
            {
                RenderTexture.active = previous;
            }
            return rt;
        }

        /// <summary>inside(x, y) の所だけ 1 のマスク（範囲・全体の被覆に使う）</summary>
        private RenderTexture MakeMask(System.Func<int, int, bool> inside, string name)
        {
            var rt = MaskTextures.Create(Size, Size, name);
            _masks.Add(rt);
            var bytes = new byte[Size * Size];
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) bytes[y * Size + x] = inside(x, y) ? (byte)255 : (byte)0;
            FloodFill.WriteR8(bytes, rt);
            return rt;
        }

        private RenderTexture Everywhere(string name) => MakeMask((x, y) => true, name);

        private static Vector3 Lab(Color linear) => OklabConverter.LinearRGBToOklab(new Vector3(linear.r, linear.g, linear.b));

        /// <summary>「どの種からも遠い」とみなす上限（地図が上限の仕組みを持ち続けているかを見るため）</summary>
        private const float FarLimit = 0.141f;

        private static RecolorPresetEdit Preset(params (Color color, int slot)[] seeds)
        {
            var preset = RecolorPresetEdit.CreateNew();
            // 当てる編集の既定は上限なしなので、「どの種からも遠い画素」を作れるよう上限を付ける
            preset.maxDistance = FarLimit;
            foreach (var (color, slot) in seeds)
            {
                preset.seeds.Add(Lab(color));
                preset.seedSlots.Add(slot);
            }
            return preset;
        }

        /// <summary>地図を作り、画素ごとのいちばん近い種の枠（r）を返す</summary>
        private byte[] BuildLabels(RenderTexture source, RenderTexture range, RenderTexture full, RecolorPresetEdit preset, RenderTexture anchors = null)
        {
            var labels = BuildLabelsRt(source, range, full, preset, anchors);
            var pixels = ReadRgba(labels);
            var result = new byte[pixels.Length];
            for (int i = 0; i < pixels.Length; i++) result[i] = pixels[i].r;
            return result;
        }

        private RenderTexture BuildLabelsRt(RenderTexture source, RenderTexture range, RenderTexture full, RecolorPresetEdit preset, RenderTexture anchors = null)
        {
            var labels = PresetLabels.Build(source, range, full, anchors, preset);
            Assert.That(labels, Is.Not.Null);
            _masks.Add(labels);
            Assert.That(labels.width, Is.EqualTo(Size));
            Assert.That(labels.height, Is.EqualTo(Size));
            return labels;
        }

        private static Color32[] ReadRgba(RenderTexture rt)
        {
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, true);
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                tex.Apply(false);
                return tex.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(tex);
            }
        }

        private byte[] ExtractSlot(RenderTexture labels, int slot)
        {
            var dst = MaskTextures.Create(Size, Size, "PresetLabelsTests_Extract");
            _masks.Add(dst);
            PresetLabels.Extract(labels, slot, dst);
            return FloodFill.ReadR8(dst);
        }

        private static byte At(byte[] pixels, int x, int y) => pixels[y * Size + x];

        private static Color[] ReadLinear(RenderTexture rt)
        {
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBAFloat, false, true);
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

        [Test]
        public void 二色の画素は_それぞれいちばん近い種の枠になる()
        {
            var source = MakeSource((x, y) => x < Size / 2 ? Red : Blue);
            var preset = Preset((Red, 2), (Blue, 0));

            var labels = BuildLabels(source, Everywhere("Range"), Everywhere("Full"), preset);

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++) Assert.That(At(labels, x, y), Is.EqualTo(x < Size / 2 ? 2 : 0), $"({x},{y})");
            }
        }

        [Test]
        public void 色の振り分けは_CPUのNearestと同じになる()
        {
            // 列で明るさ、行で色相が変わる。種からの遠さもまちまちにして、どの枠にも入らない画素も混ぜる
            var source = MakeSource((x, y) =>
            {
                var c = Color.HSVToRGB(y / (float)Size, 0.2f + 0.8f * (x % 8) / 7f, 0.15f + 0.85f * x / (Size - 1f));
                return new Color(Mathf.GammaToLinearSpace(c.r), Mathf.GammaToLinearSpace(c.g), Mathf.GammaToLinearSpace(c.b), 1f);
            });
            var preset = Preset((Red, 0), (Blue, 1), (new Color(0.3f, 0.6f, 0.1f, 1f), 2), (new Color(0.7f, 0.7f, 0.7f, 1f), 3));

            var labels = BuildLabels(source, Everywhere("Range"), Everywhere("Full"), preset);

            var pixels = ReadLinear(source);
            int compared = 0, assigned = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                var lab = Lab(pixels[i]);
                // 境目ちょうどの画素は GPU と CPU の浮動小数の差でどちらにも転びうるので比べない
                if (IsNearTie(lab, preset)) continue;
                int seed = PresetSplit.Nearest(lab, preset.seeds, preset.lightnessWeight, preset.chromaWeight, preset.maxDistance);
                int expected = seed >= 0 ? preset.seedSlots[seed] : None;
                Assert.That(labels[i], Is.EqualTo(expected), $"画素 {i % Size},{i / Size}");
                compared++;
                if (seed >= 0) assigned++;
            }
            Assert.That(compared, Is.GreaterThan(pixels.Length * 9 / 10), "前提: ほとんどの画素を比べている");
            Assert.That(assigned, Is.GreaterThan(0), "前提: 枠に入る画素がある");
            Assert.That(assigned, Is.LessThan(compared), "前提: どの枠にも入らない画素がある");
        }

        private static bool IsNearTie(Vector3 lab, RecolorPresetEdit preset)
        {
            var distances = new List<float>();
            foreach (var seed in preset.seeds) distances.Add(PresetSplit.Distance(lab, seed, preset.lightnessWeight, preset.chromaWeight));
            distances.Sort();
            const float margin = 1e-3f;
            if (Mathf.Abs(distances[0] - preset.maxDistance) < margin) return true;
            return distances.Count > 1 && distances[1] - distances[0] < margin;
        }

        [Test]
        public void 範囲の被覆の外は_どの枠にも入らない()
        {
            var source = MakeSource((x, y) => Red);
            var range = MakeMask((x, y) => x < Size / 2, "Range");
            var preset = Preset((Red, 1));

            var labels = BuildLabels(source, range, Everywhere("Full"), preset);

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++) Assert.That(At(labels, x, y), Is.EqualTo(x < Size / 2 ? 1 : None), $"({x},{y})");
            }
        }

        [Test]
        public void 透明な画素は_どの枠にも入らない()
        {
            var source = MakeSource((x, y) => x < Size / 2 ? Red : new Color(Red.r, Red.g, Red.b, 0f));
            var preset = Preset((Red, 1));

            var labels = BuildLabels(source, Everywhere("Range"), Everywhere("Full"), preset);

            Assert.That(At(labels, 2, 2), Is.EqualTo(1));
            Assert.That(At(labels, Size - 2, 2), Is.EqualTo(None));
        }

        [Test]
        public void 枠はUVのすき間へPadding画素まで広がり_被覆の中の範囲外へは広がらない()
        {
            // x < 4 が範囲のパーツ、x ≥ 28 が範囲に入れていない別のパーツ、その間は UV のすき間
            var source = MakeSource((x, y) => Red);
            var range = MakeMask((x, y) => x < 4, "Range");
            var full = MakeMask((x, y) => x < 4 || x >= 28, "Full");
            var preset = Preset((Red, 3));

            var labels = BuildLabels(source, range, full, preset);

            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < 4 + PresetLabels.Padding; x++) Assert.That(At(labels, x, y), Is.EqualTo(3), $"範囲とすき間 ({x},{y})");
                for (int x = 4 + PresetLabels.Padding; x < Size; x++) Assert.That(At(labels, x, y), Is.EqualTo(None), $"遠いすき間と別のパーツ ({x},{y})");
            }
        }

        [Test]
        public void 種と枠の番号が足りない_範囲外でも落ちず_その種に近い画素は枠に入らない()
        {
            var source = MakeSource((x, y) => x < Size / 3 ? Red : x < Size * 2 / 3 ? Blue : Color.green);
            var preset = Preset((Red, 99), (Blue, -1));
            preset.seeds.Add(Lab(Color.green));
            // 3 つ目の種の枠の番号が無い

            var labels = BuildLabels(source, Everywhere("Range"), Everywhere("Full"), preset);

            foreach (var value in labels) Assert.That(value, Is.EqualTo(None));
        }

        [Test]
        public void 種が多すぎても落ちない()
        {
            var source = MakeSource((x, y) => Red);
            var preset = Preset();
            for (int i = 0; i < RecolorPresetEdit.MaxSeeds + 10; i++)
            {
                preset.seeds.Add(Lab(Color.Lerp(Blue, Color.green, i / 30f)));
                preset.seedSlots.Add(0);
            }
            preset.seeds.Add(Lab(Red));
            preset.seedSlots.Add(1);

            var labels = BuildLabels(source, Everywhere("Range"), Everywhere("Full"), preset);

            Assert.That(At(labels, 1, 1), Is.Not.EqualTo(1), "MaxSeeds より後の種は使わない");
        }

        [Test]
        public void Extractは_枠ごとと_どれかの枠を取り出す()
        {
            var source = MakeSource((x, y) => x < 8 ? Red : x < 16 ? Blue : Color.green);
            var preset = Preset((Red, 0), (Blue, 5));
            // 色が段で切り替わる（中間の色が無い）ので、境目をぼかしても重みは 0 か 1
            var labelsRt = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);

            var slot0 = ExtractSlot(labelsRt, 0);
            var slot5 = ExtractSlot(labelsRt, 5);
            var any = ExtractSlot(labelsRt, -1);
            var empty = ExtractSlot(labelsRt, 1);
            for (int x = 0; x < Size; x++)
            {
                Assert.That(At(slot0, x, 3), Is.EqualTo(x < 8 ? 255 : 0), $"枠0 x={x}");
                Assert.That(At(slot5, x, 3), Is.EqualTo(x >= 8 && x < 16 ? 255 : 0), $"枠5 x={x}");
                Assert.That(At(any, x, 3), Is.EqualTo(x < 16 ? 255 : 0), $"どれか x={x}");
                Assert.That(At(empty, x, 3), Is.EqualTo(0), $"使っていない枠 x={x}");
            }
        }

        [Test]
        public void 境目では2つの枠の重みの和が1で_境目から離れると片方が1になる()
        {
            // 左端の赤から右端の青へなめらかに変わる帯
            var source = MakeSource((x, y) => Color.Lerp(Red, Blue, x / (Size - 1f)));
            var preset = Preset((Red, 0), (Blue, 1));
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);

            var red = ExtractSlot(labels, 0);
            var blue = ExtractSlot(labels, 1);
            int blended = 0;
            for (int x = 0; x < Size; x++)
            {
                Assert.That(At(red, x, 5) + At(blue, x, 5), Is.InRange(254, 256), $"重みの和 x={x}");
                if (At(red, x, 5) > 10 && At(red, x, 5) < 245) blended++;
            }
            Assert.That(At(red, 0, 5), Is.EqualTo(255), "赤の端は赤の枠だけ");
            Assert.That(At(blue, Size - 1, 5), Is.EqualTo(255), "青の端は青の枠だけ");
            Assert.That(blended, Is.GreaterThan(1), "境目の近くは 2 つの枠が混ざる");
        }

        [Test]
        public void どの種からも遠い画素はどの枠の重みも0になる()
        {
            var source = MakeSource((x, y) => x < Size / 2 ? Red : Color.green);
            var preset = Preset((Red, 0));
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);

            var any = ExtractSlot(labels, -1);

            Assert.That(At(any, 2, 2), Is.EqualTo(255));
            Assert.That(At(any, Size - 2, 2), Is.EqualTo(0));
        }

        // 色味を明るさに比例させた、同じ布の明るい側と暗い側。重み付きの近さでは別の種になる程度に離れている
        private static readonly Vector3 LitLab = new Vector3(0.6f, 0.06f, -0.04f);
        private static readonly Vector3 ShadeLab = new Vector3(0.35f, 0.035f, -0.0233f);
        private static readonly Vector3 GoldLab = new Vector3(0.8f, 0.01f, 0.12f);

        private static Color FromLab(Vector3 lab)
        {
            var linear = OklabConverter.OklabToLinearRGB(lab);
            return new Color(linear.x, linear.y, linear.z, 1f);
        }

        /// <summary>UV の x が xMin〜xMax の四角形 1 枚（島 1 つ）</summary>
        private Mesh Quad(float xMin, float xMax)
        {
            var mesh = new Mesh();
            _cleanup.Add(mesh);
            mesh.vertices = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 1f, 0f) };
            mesh.uv = new[] { new Vector2(xMin, 0f), new Vector2(xMax, 0f), new Vector2(xMin, 1f), new Vector2(xMax, 1f) };
            mesh.triangles = new[] { 0, 1, 2, 2, 1, 3 };
            return mesh;
        }

        private static List<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> Users(params Mesh[] meshes)
        {
            var users = new List<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)>();
            foreach (var mesh in meshes) users.Add((mesh, 0, Vector2.one, Vector2.zero));
            return users;
        }

        private static RecolorPresetEdit IslandPreset()
        {
            var preset = RecolorPresetEdit.CreateNew();
            preset.seeds.AddRange(new[] { LitLab, ShadeLab, GoldLab });
            preset.seedSlots.AddRange(new[] { 0, 1, 2 });
            preset.referenceLightness = 0.5f;
            return preset;
        }

        private RenderTexture Anchors(RenderTexture source, RenderTexture range, RecolorPresetEdit preset, params Mesh[] meshes)
        {
            var seedMap = PresetLabels.BuildSeedMap(source, range, preset);
            Assert.That(seedMap, Is.Not.Null);
            _masks.Add(seedMap);
            var anchors = PresetLabels.BuildAnchors(seedMap, Users(meshes), preset);
            Assert.That(anchors, Is.Not.Null);
            _masks.Add(anchors);
            return anchors;
        }

        [Test]
        public void 一つの島の中の明るさ違いの2色は同じ枠になる()
        {
            // 左 6 割が明るい布、右 4 割が暗い布。島は全体で 1 つ
            var source = MakeSource((x, y) => FromLab(x < Size * 6 / 10 ? LitLab : ShadeLab));
            var range = Everywhere("Range");
            var preset = IslandPreset();

            var labels = BuildLabels(source, range, Everywhere("Full"), preset, Anchors(source, range, preset, Quad(0f, 1f)));

            Assert.That(At(labels, 2, 5), Is.EqualTo(0));
            Assert.That(At(labels, Size - 2, 5), Is.EqualTo(0), "暗い布も明るい布の枠");
        }

        [Test]
        public void 島の中の色味の違う縁取りは別の枠のまま()
        {
            var source = MakeSource((x, y) => FromLab(x < Size - 4 ? LitLab : GoldLab));
            var range = Everywhere("Range");
            var preset = IslandPreset();

            var labels = BuildLabels(source, range, Everywhere("Full"), preset, Anchors(source, range, preset, Quad(0f, 1f)));

            Assert.That(At(labels, 2, 5), Is.EqualTo(0));
            Assert.That(At(labels, Size - 1, 5), Is.EqualTo(2));
        }

        [Test]
        public void 島の外の画素は種を置き換えない()
        {
            // 島は左半分だけ。右半分の暗い布は島の外なので自分の枠のまま
            var source = MakeSource((x, y) => FromLab(x < Size / 2 ? LitLab : ShadeLab));
            var range = Everywhere("Range");
            var preset = IslandPreset();

            var labels = BuildLabels(source, range, Everywhere("Full"), preset, Anchors(source, range, preset, Quad(0f, 0.5f)));

            Assert.That(At(labels, 2, 5), Is.EqualTo(0));
            Assert.That(At(labels, Size - 2, 5), Is.EqualTo(1));
        }

        [Test]
        public void 影の多い島でも明るい方が十分あれば明るい方の枠になる()
        {
            // 明るい布 3 割・暗い布 7 割
            var source = MakeSource((x, y) => FromLab(x < Size * 3 / 10 ? LitLab : ShadeLab));
            var range = Everywhere("Range");
            var preset = IslandPreset();

            var labels = BuildLabels(source, range, Everywhere("Full"), preset, Anchors(source, range, preset, Quad(0f, 1f)));

            Assert.That(At(labels, Size - 2, 5), Is.EqualTo(0));
        }

        // ── 枠の色へのずれを足す（CSPresetOffset） ──

        private static readonly Color Yellow = new Color(1f, 0.85f, 0f, 1f);
        private static readonly Color Cyan = new Color(0f, 0.8f, 0.8f, 1f);

        private Color[] Offset(RenderTexture source, RenderTexture labels, RecolorPresetEdit preset)
        {
            var dst = RecolorPipeline.CreateWorkTexture(Size, Size, "PresetLabelsTests_Offset");
            _works.Add(dst);
            PresetLabels.ApplyOffset(source, labels, null, dst, preset);
            return ReadLinear(dst);
        }

        private static Vector3 LabOf(Color linear) => OklabConverter.LinearRGBToOklab(new Vector3(linear.r, linear.g, linear.b));

        private static void AssertLinear(Color actual, Color expectedLinear, float tolerance, string message)
        {
            Assert.That(actual.r, Is.EqualTo(expectedLinear.r).Within(tolerance), message);
            Assert.That(actual.g, Is.EqualTo(expectedLinear.g).Within(tolerance), message);
            Assert.That(actual.b, Is.EqualTo(expectedLinear.b).Within(tolerance), message);
        }

        [Test]
        public void 種の色そのままの画素は_その種の枠の色になる()
        {
            var source = MakeSource((x, y) => x < Size / 2 ? Red : Blue);
            var preset = Preset((Red, 0), (Blue, 1));
            preset.slotColors.Add(Yellow);
            preset.slotColors.Add(Cyan);
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);

            var result = Offset(source, labels, preset);

            AssertLinear(result[5 * Size + 2], Yellow.linear, 0.02f, "赤の所は黄色");
            AssertLinear(result[5 * Size + Size - 2], Cyan.linear, 0.02f, "青の所は水色");
        }

        /// <summary>左半分が赤・右半分が青の板を、赤→黄色・青→水色のプリセットで変える。adjust で当てたあとの調整を変える</summary>
        private Color[] OffsetRedBlue(System.Action<RecolorPresetEdit> adjust, Color red = default)
        {
            var left = red == default ? Red : red;
            var source = MakeSource((x, y) => x < Size / 2 ? left : Blue);
            var preset = Preset((left, 0), (Blue, 1));
            preset.slotColors.Add(Yellow);
            preset.slotColors.Add(Cyan);
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);
            adjust?.Invoke(preset);
            return Offset(source, labels, preset);
        }

        [Test]
        public void 不透明度が0なら_元の色のまま()
        {
            var result = OffsetRedBlue(p => p.strength = 0f);

            AssertLinear(result[5 * Size + 2], Red, 0.01f, "赤のまま");
            AssertLinear(result[5 * Size + Size - 2], Blue, 0.01f, "青のまま");
        }

        [Test]
        public void 不透明度が半分なら_元の色と枠の色の間になる()
        {
            var result = OffsetRedBlue(p => p.strength = 0.5f);

            AssertLinear(result[5 * Size + 2], Color.Lerp(Red, Yellow.linear, 0.5f), 0.02f, "赤と黄色の中間");
        }

        [Test]
        public void 明るさを下げると_種の所は枠の色からその分だけ暗くなる()
        {
            var result = OffsetRedBlue(p => p.brightness = -0.2f);

            Assert.That(LabOf(result[5 * Size + 2]).x, Is.EqualTo(LabOf(Yellow.linear).x - 0.2f).Within(0.03f));
        }

        [Test]
        public void 彩度を0にすると_無彩色になる()
        {
            var result = OffsetRedBlue(p => p.saturation = 0f);

            var lab = LabOf(result[5 * Size + 2]);
            Assert.That(new Vector2(lab.y, lab.z).magnitude, Is.LessThan(0.01f));
        }

        [Test]
        public void ガンマは_変えたあとの色の線形RGBに掛かる()
        {
            var result = OffsetRedBlue(p => p.gamma = 0.5f);

            var y = Yellow.linear;
            AssertLinear(result[5 * Size + 2], new Color(Mathf.Pow(y.r, 0.5f), Mathf.Pow(y.g, 0.5f), Mathf.Pow(y.b, 0.5f)), 0.02f, "黄色の平方根");
        }

        /// <summary>左端の赤（黄色の枠）から右端の青（枠なし）へなめらかに変わる板を、ガンマを gamma にして変える</summary>
        private Color[] OffsetRedToUnslottedBlue(float gamma)
        {
            var source = MakeSource((x, y) => FromLab(Vector3.Lerp(Lab(Red), Lab(Blue), x / (Size - 1f))));
            var preset = Preset((Red, 0), (Blue, -1));
            preset.slotColors.Add(Yellow);
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);
            preset.gamma = gamma;
            return Offset(source, labels, preset);
        }

        private static float MaxChannelGap(Color a, Color b) =>
            Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));

        [Test]
        public void ガンマは枠の重みに合わせて弱まり_枠の無い色との境目で段差にならない()
        {
            var plain = OffsetRedToUnslottedBlue(1f);
            var withGamma = OffsetRedToUnslottedBlue(0.5f);

            int row = 5 * Size, edges = 0;
            for (int x = 0; x < Size - 1; x++)
            {
                // 隣（右）がもう枠の外（ガンマの有無で変わらない）なら、この画素のガンマの効きも 0 に近いはず
                if (MaxChannelGap(withGamma[row + x + 1], plain[row + x + 1]) > 1e-4f) continue;
                if (MaxChannelGap(withGamma[row + x], plain[row + x]) <= 1e-4f) continue;
                edges++;
                Assert.That(MaxChannelGap(withGamma[row + x], plain[row + x]), Is.LessThan(0.03f), $"x={x} で段差");
            }
            Assert.That(edges, Is.EqualTo(1), "枠の外へ移る所が 1 か所ある");
        }

        /// <summary>左から 赤・暗い赤・青 の板。暗い赤も赤の枠に入る</summary>
        private Color[] OffsetWithShade(float shadowDepth)
        {
            var dark = new Color(Red.r * 0.3f, Red.g * 0.3f, Red.b * 0.3f, 1f);
            var source = MakeSource((x, y) => x < Size / 4 ? Red : x < Size / 2 ? dark : Blue);
            var preset = Preset((Red, 0), (Blue, 1));
            preset.slotColors.Add(Yellow);
            preset.slotColors.Add(Cyan);
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);
            preset.shadowDepth = shadowDepth;
            return Offset(source, labels, preset);
        }

        [Test]
        public void 陰影の暗さを上げると_種より暗い所だけさらに暗くなる()
        {
            var plain = OffsetWithShade(1f);
            var deep = OffsetWithShade(1.5f);

            int lit = 5 * Size + 2, shade = 5 * Size + Size * 3 / 8;
            Assert.That(LabOf(deep[lit]).x, Is.EqualTo(LabOf(plain[lit]).x).Within(0.005f), "種の所は変わらない");
            Assert.That(LabOf(deep[shade]).x, Is.LessThan(LabOf(plain[shade]).x - 0.03f), "暗い所はさらに暗い");
        }

        [Test]
        public void 陰影の暗さを下げると_種より暗い所が明るくなる()
        {
            var plain = OffsetWithShade(1f);
            var light = OffsetWithShade(0.5f);

            int shade = 5 * Size + Size * 3 / 8;
            Assert.That(LabOf(light[shade]).x, Is.GreaterThan(LabOf(plain[shade]).x + 0.03f));
        }

        /// <summary>左半分が暗い紺（種）、右半分が明るめの紺（同じ枠のしわの明るい所）の板を、明るい水色の枠で変える</summary>
        private (Color seed, Color bright) OffsetDarkToLight()
        {
            ColorUtility.TryParseHtmlString("#2B3A5C", out var navy);
            ColorUtility.TryParseHtmlString("#5F7398", out var brightNavy);
            ColorUtility.TryParseHtmlString("#A9BBDD", out var lightBlue);
            var source = MakeSource((x, y) => x < Size / 2 ? navy.linear : brightNavy.linear);
            var preset = Preset((navy.linear, 0));
            preset.slotColors.Add(lightBlue);
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);

            var result = Offset(source, labels, preset);
            return (result[5 * Size + 2], result[5 * Size + Size - 2]);
        }

        [Test]
        public void 暗い色を明るい色へ変えても_種より明るい所は白に飛ばず色味が残る()
        {
            var (_, bright) = OffsetDarkToLight();

            var lab = LabOf(bright);
            Assert.That(lab.x, Is.LessThan(0.985f), "真っ白にならない");
            Assert.That(new Vector2(lab.y, lab.z).magnitude, Is.GreaterThan(0.02f), "水色の色味が残る");
        }

        [Test]
        public void 暗い色を明るい色へ変えても_種の所は枠の色になり_明るい所はそれより明るい()
        {
            var (seed, bright) = OffsetDarkToLight();

            ColorUtility.TryParseHtmlString("#A9BBDD", out var lightBlue);
            AssertLinear(seed, lightBlue.linear, 0.02f, "種の所は枠の色");
            Assert.That(LabOf(bright).x, Is.GreaterThan(LabOf(seed).x + 0.02f), "明るさの順は残る");
        }

        [Test]
        public void 明るさの同じ色へ変えるときは_種より明るい所も元の明るさのまま()
        {
            var seed = new Vector3(0.5f, 0.02f, -0.06f);
            var bright = new Vector3(0.75f, 0.02f, -0.06f);
            var target = new Vector3(0.5f, 0.06f, 0.02f);
            var source = MakeSource((x, y) => x < Size / 2 ? FromLab(seed) : FromLab(bright));
            var preset = Preset((FromLab(seed), 0));
            preset.slotColors.Add(FromLab(target).gamma);
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);

            var result = Offset(source, labels, preset);

            Assert.That(LabOf(result[5 * Size + Size - 2]).x, Is.EqualTo(0.75f).Within(0.02f));
        }

        [Test]
        public void 同じ枠のもっと明るい種の所も_暗い色を明るい色へ変えたとき白に飛ばない()
        {
            ColorUtility.TryParseHtmlString("#2B3A5C", out var navy);
            ColorUtility.TryParseHtmlString("#7F93B8", out var brightNavy);
            ColorUtility.TryParseHtmlString("#A9BBDD", out var lightBlue);
            var source = MakeSource((x, y) => x < Size / 2 ? navy.linear : brightNavy.linear);
            var preset = Preset((navy.linear, 0), (brightNavy.linear, 0));
            preset.slotColors.Add(lightBlue);
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);

            var result = Offset(source, labels, preset);

            var lab = LabOf(result[5 * Size + Size - 2]);
            Assert.That(lab.x, Is.LessThan(0.985f), "真っ白にならない");
            Assert.That(new Vector2(lab.y, lab.z).magnitude, Is.GreaterThan(0.02f), "水色の色味が残る");
        }

        /// <summary>左半分がピンク・右半分が灰色の板を、2 つの種を同じ枠（近い色をまとめた枠）に入れて水色へ変える</summary>
        private Color[] OffsetMergedPinkGray()
        {
            var pink = new Vector3(0.6f, 0.12f, 0.03f);
            var gray = new Vector3(0.62f, 0.003f, 0.002f);
            var source = MakeSource((x, y) => FromLab(x < Size / 2 ? pink : gray));
            var preset = Preset((FromLab(pink), 0), (FromLab(gray), 0));
            preset.slotColors.Add(Cyan);
            preset.referenceLightness = 0.6f;
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);
            return Offset(source, labels, preset);
        }

        private static Vector3 CyanLab => OklabConverter.LinearRGBToOklab(new Vector3(Cyan.linear.r, Cyan.linear.g, Cyan.linear.b));

        [Test]
        public void 近い色をまとめた枠の灰色の所にも_枠の色の色味が付く()
        {
            var result = OffsetMergedPinkGray();

            var gray = LabOf(result[5 * Size + Size - 2]);
            var target = CyanLab;
            float chroma = new Vector2(gray.y, gray.z).magnitude;
            Assert.That(chroma, Is.GreaterThan(0.7f * new Vector2(target.y, target.z).magnitude), "灰色のまま残らない");
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(Mathf.Atan2(gray.z, gray.y) * Mathf.Rad2Deg, Mathf.Atan2(target.z, target.y) * Mathf.Rad2Deg)),
                Is.LessThan(20f), "水色の色相");
        }

        [Test]
        public void 近い色をまとめた枠でも_いちばん前の種の所はちょうど枠の色になる()
        {
            var result = OffsetMergedPinkGray();

            AssertLinear(result[5 * Size + 2], Cyan.linear, 0.02f, "ピンクの所は水色");
        }

        [Test]
        public void 同じ枠の二つの種の間のなめらかな変化は_明るさの順がそのまま残る()
        {
            var dark = new Color(0.02f, 0.03f, 0.2f, 1f);
            var light = new Color(0.2f, 0.3f, 0.8f, 1f);
            var source = MakeSource((x, y) => Color.Lerp(dark, light, x / (Size - 1f)));
            var preset = Preset((dark, 0), (light, 0));
            preset.slotColors.Add(Yellow);
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);

            var result = Offset(source, labels, preset);

            for (int x = 1; x < Size; x++)
            {
                float previous = LabOf(result[5 * Size + x - 1]).x;
                Assert.That(LabOf(result[5 * Size + x]).x, Is.GreaterThanOrEqualTo(previous - 1e-3f), $"x={x}");
            }
        }

        [Test]
        public void 違う枠の種の間のなめらかな変化は_一か所で跳ねずにつながる()
        {
            var source = MakeSource((x, y) => Color.Lerp(Red, Blue, x / (Size - 1f)));
            var preset = Preset((Red, 0), (Blue, 1));
            preset.slotColors.Add(Yellow);
            preset.slotColors.Add(Cyan);
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);

            var result = Offset(source, labels, preset);

            float total = 0f, largest = 0f;
            for (int x = 1; x < Size; x++)
            {
                float step = (LabOf(result[5 * Size + x]) - LabOf(result[5 * Size + x - 1])).magnitude;
                total += step;
                largest = Mathf.Max(largest, step);
            }
            Assert.That(largest, Is.LessThan(4f * total / (Size - 1)), "いちばん大きい変わり目が平均の 4 倍未満");
        }

        [Test]
        public void 影の種は島の基準の枠のずれで変わり_明るい所より暗いまま()
        {
            var source = MakeSource((x, y) => FromLab(x < Size * 6 / 10 ? LitLab : ShadeLab));
            var range = Everywhere("Range");
            var preset = IslandPreset();
            preset.slotColors.AddRange(new[] { Yellow, Color.green, Color.white });
            var labels = BuildLabelsRt(source, range, Everywhere("Full"), preset, Anchors(source, range, preset, Quad(0f, 1f)));

            var result = Offset(source, labels, preset);

            var lit = LabOf(result[5 * Size + 2]);
            var shade = LabOf(result[5 * Size + Size - 2]);
            var yellow = LabOf(Yellow.linear);
            Assert.That(shade.x, Is.LessThan(lit.x - 0.05f), "影は明るい所より暗い");
            float hueShade = Mathf.Atan2(shade.z, shade.y), hueYellow = Mathf.Atan2(yellow.z, yellow.y);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(hueShade * Mathf.Rad2Deg, hueYellow * Mathf.Rad2Deg)), Is.LessThan(15f), "影も基準の枠の黄色の色相");
        }

        [Test]
        public void 色味のある種を無彩色の枠の色へ寄せても_種より色の薄い所は反対の色味に振れない()
        {
            var purple = new Vector3(0.5f, 0.06f, -0.1f);
            var pale = new Vector3(0.5f, 0.02f, -0.033f);
            var source = MakeSource((x, y) => FromLab(x < Size / 2 ? purple : pale));
            var preset = Preset((FromLab(purple), 0));
            preset.slotColors.Add(new Color(0.5f, 0.5f, 0.5f, 1f));
            preset.referenceLightness = 0.5f;
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);

            var result = Offset(source, labels, preset);

            var shifted = LabOf(result[5 * Size + Size - 2]);
            Assert.That(new Vector2(shifted.y, shifted.z).magnitude, Is.LessThan(0.01f), "薄い紫もグレーになる（緑に振れない）");
        }

        [Test]
        public void 同じ島の中で狭い別の枠の種は_島の基準の枠の変え方で変わる()
        {
            // 青（9 割強・基準）と、島の一割に満たない赤が 1 つの島。赤は端にならないので、青の枠の変え方（青→水色）で変わり、黄色にはならない
            var source = MakeSource((x, y) => x < Size - 2 ? Blue : Red);
            var range = Everywhere("Range");
            var preset = Preset((Red, 0), (Blue, 1));
            preset.slotColors.Add(Yellow);
            preset.slotColors.Add(Cyan);
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, range, Everywhere("Full"), preset, Anchors(source, range, preset, Quad(0f, 1f)));

            var result = Offset(source, labels, preset);

            AssertLinear(result[5 * Size + 2], Cyan.linear, 0.02f, "基準の青は水色");
            var red = LabOf(result[5 * Size + Size - 1]);
            Assert.That((red - LabOf(Yellow.linear)).magnitude, Is.GreaterThan(0.1f), "赤も青の枠の変え方で変わり、黄色にはならない");
        }

        [Test]
        public void 島のもう一方の端が別の枠なら_端から基準まで2つの枠の色を明るさでなめらかにつなぐ()
        {
            var lightLab = new Vector3(0.6f, 0.06f, -0.04f);
            var darkLab = new Vector3(0.3f, 0.06f, -0.12f);
            var light = FromLab(lightLab);
            var dark = FromLab(darkLab);
            // 左 3 割が暗い色、右 4 割が明るい色（基準）、そのあいだは見た目の明るさ（Oklab）でなめらかに変わる
            int gradientStart = Size * 3 / 10, gradientEnd = Size * 6 / 10;
            var source = MakeSource((x, y) => FromLab(Vector3.Lerp(darkLab, lightLab, Mathf.Clamp01((x - gradientStart) / (float)(gradientEnd - gradientStart)))));
            var range = Everywhere("Range");
            var preset = Preset((light, 0), (dark, 1));
            preset.slotColors.Add(Yellow);
            preset.slotColors.Add(Cyan);
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, range, Everywhere("Full"), preset, Anchors(source, range, preset, Quad(0f, 1f)));

            var result = Offset(source, labels, preset);

            AssertLinear(result[5 * Size + Size - 2], Yellow.linear, 0.02f, "明るい端（基準）は黄色");
            AssertLinear(result[5 * Size + 2], Cyan.linear, 0.02f, "暗い端は水色");
            float total = 0f, largest = 0f;
            for (int x = gradientStart + 1; x <= gradientEnd; x++)
            {
                float step = (LabOf(result[5 * Size + x]) - LabOf(result[5 * Size + x - 1])).magnitude;
                total += step;
                largest = Mathf.Max(largest, step);
            }
            Assert.That(largest, Is.LessThan(2.5f * total / (gradientEnd - gradientStart)), "グラデーションの中で一か所だけ大きく変わらない");
        }

        [Test]
        public void 目標の明るさの差が元の差より大きく開く島は_つなぎ幅を広げて明るさが急に変わらない()
        {
            var lightLab = new Vector3(0.65f, 0.06f, -0.04f);
            var darkLab = new Vector3(0.5f, 0.06f, -0.12f);
            int gradientStart = Size * 3 / 10, gradientEnd = Size * 6 / 10;
            var source = MakeSource((x, y) => FromLab(Vector3.Lerp(darkLab, lightLab, Mathf.Clamp01((x - gradientStart) / (float)(gradientEnd - gradientStart)))));
            var range = Everywhere("Range");
            var preset = Preset((FromLab(lightLab), 0), (FromLab(darkLab), 1));
            // 元の明るさの差 0.15 に対して、目標は白とこげ茶で 0.69 開く
            preset.slotColors.Add(FromLab(new Vector3(0.96f, 0.005f, 0.01f)));
            preset.slotColors.Add(FromLab(new Vector3(0.27f, 0.005f, 0f)));
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, range, Everywhere("Full"), preset, Anchors(source, range, preset, Quad(0f, 1f)));

            var result = Offset(source, labels, preset);

            float sourceStep = (lightLab.x - darkLab.x) / (gradientEnd - gradientStart);
            float steepest = 0f;
            for (int x = 1; x < Size; x++)
            {
                steepest = Mathf.Max(steepest, Mathf.Abs(LabOf(result[5 * Size + x]).x - LabOf(result[5 * Size + x - 1]).x));
            }
            Assert.That(steepest / sourceStep, Is.LessThan(3.5f), "元の明るさの変わり方の数倍までに抑える");
        }

        [Test]
        public void 島の中で明るさが細かくまだらに揺れても_2つの枠の色にまだらに分かれない()
        {
            // 明るい色 3 列・暗い色 2 列の細い縞が 1 つの島に並ぶ（星空の柄のような細かい明暗）
            var lightLab = new Vector3(0.6f, 0.06f, -0.04f);
            var darkLab = new Vector3(0.3f, 0.06f, -0.12f);
            var source = MakeSource((x, y) => FromLab(x % 5 < 3 ? lightLab : darkLab));
            var range = Everywhere("Range");
            var preset = Preset((FromLab(lightLab), 0), (FromLab(darkLab), 1));
            preset.slotColors.Add(Yellow);
            preset.slotColors.Add(Cyan);
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, range, Everywhere("Full"), preset, Anchors(source, range, preset, Quad(0f, 1f)));

            var result = Offset(source, labels, preset);

            var yellow = LabOf(Yellow.linear);
            var cyan = LabOf(Cyan.linear);
            float split = new Vector2(yellow.y - cyan.y, yellow.z - cyan.z).magnitude;
            // 画素ごとの明るさで混ぜると、明るい縞はちょうど黄色、暗い縞はちょうど水色になる
            var lightStripe = LabOf(result[16 * Size + 15]);
            var darkStripe = LabOf(result[16 * Size + 18]);
            Assert.That(new Vector2(lightStripe.y - yellow.y, lightStripe.z - yellow.z).magnitude, Is.GreaterThan(0.2f * split), "明るい縞は黄色のままにならない");
            Assert.That(new Vector2(darkStripe.y - cyan.y, darkStripe.z - cyan.z).magnitude, Is.GreaterThan(0.2f * split), "暗い縞は水色のままにならない");
        }

        [Test]
        public void 境目のぼかしを0にすると_画素ごとの明るさで2つの枠の色に分かれる()
        {
            var lightLab = new Vector3(0.6f, 0.06f, -0.04f);
            var darkLab = new Vector3(0.3f, 0.06f, -0.12f);
            var source = MakeSource((x, y) => FromLab(x % 5 < 3 ? lightLab : darkLab));
            var range = Everywhere("Range");
            var preset = Preset((FromLab(lightLab), 0), (FromLab(darkLab), 1));
            preset.slotColors.Add(Yellow);
            preset.slotColors.Add(Cyan);
            preset.maxDistance = 10f;
            preset.boundaryBlur = 0f;
            var labels = BuildLabelsRt(source, range, Everywhere("Full"), preset, Anchors(source, range, preset, Quad(0f, 1f)));

            var result = Offset(source, labels, preset);

            AssertLinear(result[16 * Size + 15], Yellow.linear, 0.02f, "明るい縞は黄色");
            AssertLinear(result[16 * Size + 18], Cyan.linear, 0.02f, "暗い縞は水色");
        }

        [Test]
        public void 島の基準が無い所は_近い種の枠の色へ変わる()
        {
            var source = MakeSource((x, y) => x < Size * 6 / 10 ? Red : Blue);
            var preset = Preset((Red, 0), (Blue, 1));
            preset.slotColors.Add(Yellow);
            preset.slotColors.Add(Cyan);
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);

            var result = Offset(source, labels, preset);

            AssertLinear(result[5 * Size + Size - 2], Cyan.linear, 0.02f, "青の所は水色");
        }

        [Test]
        public void 範囲の外とどの種からも遠い画素は元のまま()
        {
            var green = new Color(0.05f, 0.8f, 0.1f, 1f);
            var source = MakeSource((x, y) => x < Size / 2 ? Red : green);
            var preset = Preset((Red, 0));
            preset.slotColors.Add(Yellow);
            var range = MakeMask((x, y) => x >= 8, "Range");
            var labels = BuildLabelsRt(source, range, Everywhere("Full"), preset);

            var result = Offset(source, labels, preset);

            AssertLinear(result[5 * Size + 2], Red, 0.005f, "範囲の外の赤");
            AssertLinear(result[5 * Size + Size - 2], green, 0.005f, "種から遠い緑");
            AssertLinear(result[5 * Size + 12], Yellow.linear, 0.02f, "範囲の中の赤は黄色");
        }

        /// <summary>左半分が濃い灰（種）、右半分がもっと暗い灰（同じ枠の陰影）の板を、to の色の枠で変える</summary>
        private Color[] OffsetShadeTo(Color seed, Color shade, Color to, float smudgeSuppression)
        {
            var source = MakeSource((x, y) => x < Size / 2 ? seed : shade);
            var preset = Preset((seed, 0));
            preset.slotColors.Add(to);
            preset.maxDistance = 10f;
            var labels = BuildLabelsRt(source, Everywhere("Range"), Everywhere("Full"), preset);
            preset.smudgeSuppression = smudgeSuppression;
            return Offset(source, labels, preset);
        }

        private static readonly Color DarkGray = new Color(0.18f, 0.18f, 0.18f, 1f);
        private static readonly Color DarkerGray = new Color(0.1f, 0.1f, 0.1f, 1f);
        private static readonly Color PaleBlue = new Color(0.62f, 0.68f, 0.8f, 1f);

        private static float LightnessGap(Color[] result) => LabOf(result[5 * Size + 2]).x - LabOf(result[5 * Size + Size - 2]).x;

        [Test]
        public void 黒ずみを抑えるは_既定で効く()
        {
            Assert.That(RecolorPresetEdit.CreateNew().smudgeSuppression, Is.EqualTo(1f));
        }

        [Test]
        public void 黒ずみを抑えると_暗い色を明るくした枠の陰影は元の絵の明るさの差くらいになる()
        {
            float original = LabOf(DarkGray.linear).x - LabOf(DarkerGray.linear).x;
            float spread = LightnessGap(OffsetShadeTo(DarkGray, DarkerGray, PaleBlue, 0f));
            float suppressed = LightnessGap(OffsetShadeTo(DarkGray, DarkerGray, PaleBlue, 1f));

            Assert.That(spread, Is.GreaterThan(original * 1.3f), "抑えないと陰影の差が広がる");
            Assert.That(suppressed, Is.EqualTo(original).Within(0.03f), "抑えると元の差くらい");
        }

        [Test]
        public void 黒ずみを抑えても_暗くする枠の陰影は変わらない()
        {
            var shade = new Color(PaleBlue.r * 0.4f, PaleBlue.g * 0.4f, PaleBlue.b * 0.4f, 1f);
            var plain = OffsetShadeTo(PaleBlue, shade, Navy, 0f);
            var suppressed = OffsetShadeTo(PaleBlue, shade, Navy, 1f);

            AssertLinear(suppressed[5 * Size + Size - 2], plain[5 * Size + Size - 2], 0.005f, "陰影の所");
            AssertLinear(suppressed[5 * Size + 2], plain[5 * Size + 2], 0.005f, "種の所");
        }

        private static readonly Color Navy = new Color(0.03f, 0.05f, 0.25f, 1f);
    }
}
