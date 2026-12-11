using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.NDMF;
using Nekoare.ClickRecolor.Editor.Pipeline;
using Nekoare.ClickRecolor.Editor.Preset;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>「同じ色にする」の島の上書きを足す・外す（左の島が赤・右の島が青の、UV が離れた 2 つの四角）</summary>
    public class PresetIslandJoinEditsTests
    {
        private const int Size = 32;
        private static readonly Color Red = new Color(0.8f, 0.1f, 0.1f, 1f);
        private static readonly Color Blue = new Color(0.1f, 0.2f, 0.8f, 1f);
        private static readonly Color[] Colors = { new Color(1f, 0.9f, 0.1f), new Color(0.1f, 0.9f, 0.9f), new Color(0.9f, 0.1f, 0.9f) };
        // 三角形 0・1 が左の島（赤）、2・3 が右の島（青）
        private const int LeftTriangle = 0;
        private const int LeftOtherTriangle = 1;
        private const int RightTriangle = 2;
        private const int RightUpperTriangle = 3;
        private const int AccentRow = 26;
        private const int AccentCheckRow = 29;

        private readonly List<Object> _cleanup = new List<Object>();
        private Texture2D _texture;
        private GameObject _root;
        private ClickRecolor _component;
        private GameObject _part;
        private Renderer _renderer;

        [SetUp]
        public void SetUp()
        {
            if (!SystemInfo.supportsComputeShaders
                || !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf)
                || !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.R8))
            {
                Assert.Ignore("この環境はcompute shader（R8 / ARGBHalfへの書き込み）に対応していません");
            }

            _texture = Track(new Texture2D(Size, Size, TextureFormat.RGBA32, false));
            var pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) pixels[y * Size + x] = x < Size / 2 ? Red : Blue;
            _texture.SetPixels(pixels);
            _texture.Apply();

            var material = Track(new Material(Shader.Find("Standard")));
            material.SetTexture("_MainTex", _texture);
            _root = Track(new GameObject("Root"));
            _component = _root.AddComponent<ClickRecolor>();

            var mesh = Track(new Mesh());
            mesh.vertices = new[]
            {
                new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 1f, 0f),
                new Vector3(2f, 0f, 0f), new Vector3(3f, 0f, 0f), new Vector3(2f, 1f, 0f), new Vector3(3f, 1f, 0f),
            };
            mesh.uv = new[]
            {
                new Vector2(0.05f, 0.05f), new Vector2(0.4f, 0.05f), new Vector2(0.05f, 0.95f), new Vector2(0.4f, 0.95f),
                new Vector2(0.6f, 0.05f), new Vector2(0.95f, 0.05f), new Vector2(0.6f, 0.95f), new Vector2(0.95f, 0.95f),
            };
            mesh.triangles = new[] { 0, 1, 2, 2, 1, 3, 4, 5, 6, 6, 5, 7 };
            _part = new GameObject("Part");
            _part.transform.SetParent(_root.transform, false);
            _part.AddComponent<MeshFilter>().sharedMesh = mesh;
            _renderer = _part.AddComponent<MeshRenderer>();
            _renderer.sharedMaterial = material;
        }

        [TearDown]
        public void TearDown()
        {
            MaskCache.ClearCache();
            CoverageMask.ClearCache();
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T obj) where T : Object
        {
            _cleanup.Add(obj);
            return obj;
        }

        private RecolorPresetEdit ApplyPreset() => PresetApply.Apply(_component, new[] { _part }, Colors, "test", 0f);

        private static Vector3 Lab(Color srgb) => OklabConverter.LinearRGBToOklab(OklabConverter.SRGBToLinear(srgb));

        /// <summary>三角形 triangle の uv（省略すると三角形の真ん中）をクリックしたときの島</summary>
        private PresetJoins.IslandInfo Island(RecolorPresetEdit preset, int triangle, Vector2? uv = null)
        {
            Assert.That(PresetJoins.TryGetIsland(preset, _renderer, 0, triangle, uv ?? TriangleCenter(triangle), _texture, out var island), Is.True);
            return island;
        }

        private Vector2 TriangleCenter(int triangle)
        {
            var mesh = _part.GetComponent<MeshFilter>().sharedMesh;
            var triangles = mesh.triangles;
            var uvs = mesh.uv;
            return (uvs[triangles[triangle * 3]] + uvs[triangles[triangle * 3 + 1]] + uvs[triangles[triangle * 3 + 2]]) / 3f;
        }

        [Test]
        public void 島を引くと_その島の基準の種と島の番号が分かる()
        {
            var preset = ApplyPreset();

            var left = Island(preset, LeftTriangle);
            var right = Island(preset, RightTriangle);

            Assert.That(PresetSplit.Distance(preset.seeds[left.anchor], Lab(Red), 1f, 1f), Is.LessThan(0.02f), "左は赤");
            Assert.That(PresetSplit.Distance(preset.seeds[right.anchor], Lab(Blue), 1f, 1f), Is.LessThan(0.02f), "右は青");
            Assert.That(left.chart, Is.Not.EqualTo(right.chart));
            Assert.That(Island(preset, LeftOtherTriangle).chart, Is.EqualTo(left.chart));
        }

        [Test]
        public void 範囲の外のRendererでは島を引けない()
        {
            var preset = PresetApply.Apply(_component, new[] { _part }, Colors, "test", 0f);
            var other = Track(new GameObject("Other")).AddComponent<MeshRenderer>();

            Assert.That(PresetJoins.TryGetIsland(preset, other, 0, 0, new Vector2(0.2f, 0.5f), _texture, out _), Is.False);
        }

        [Test]
        public void 別の島へ同じ色にすると_1つ目の島の上書きが足され_取り消し1回で消える()
        {
            var preset = ApplyPreset();
            var slots = new List<int>(preset.seedSlots);
            Undo.IncrementCurrentGroup();

            Assert.That(PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), Island(preset, RightTriangle)), Is.EqualTo(PresetJoins.IslandJoinResult.Added));

            Assert.That(preset.islandJoins.Count, Is.EqualTo(1));
            var join = preset.islandJoins[0];
            Assert.That(join.renderer, Is.EqualTo(_renderer));
            Assert.That(join.triangle, Is.EqualTo(LeftTriangle));
            Assert.That(PresetSplit.Distance(join.fromAnchor, Lab(Red), 1f, 1f), Is.LessThan(0.02f));
            Assert.That(PresetSplit.Distance(join.toAnchor, Lab(Blue), 1f, 1f), Is.LessThan(0.02f));
            Assert.That(preset.seedSlots, Is.EqualTo(slots), "枠は分け直さない");

            Undo.PerformUndo();
            Assert.That(_component.presetEdits[0].islandJoins, Is.Empty);
        }

        [Test]
        public void 同じ島どうしでは_上書きを足さない()
        {
            var preset = ApplyPreset();

            Assert.That(PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), Island(preset, LeftOtherTriangle)), Is.EqualTo(PresetJoins.IslandJoinResult.SameIsland));
            Assert.That(preset.islandJoins, Is.Empty);
        }

        [Test]
        public void 同じ1つ目の島に足し直すと_前の上書きと置き換わる()
        {
            var preset = ApplyPreset();
            PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), Island(preset, RightTriangle));

            PresetJoins.AddIsland(_component, preset, Island(preset, LeftOtherTriangle), Island(preset, RightTriangle));

            Assert.That(preset.islandJoins.Count, Is.EqualTo(1));
            Assert.That(preset.islandJoins[0].triangle, Is.EqualTo(LeftOtherTriangle));
        }

        [Test]
        public void 上書きを外すと消え_取り消し1回で戻る()
        {
            var preset = ApplyPreset();
            PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), Island(preset, RightTriangle));
            Undo.IncrementCurrentGroup();

            Assert.That(PresetJoins.RemoveIsland(_component, preset, 0), Is.True);
            Assert.That(preset.islandJoins, Is.Empty);

            Undo.PerformUndo();
            Assert.That(_component.presetEdits[0].islandJoins.Count, Is.EqualTo(1));
        }

        private const int Row = 24;
        private const int LowRow = 4;
        private const int LeftX = 6;
        private const int RightX = 25;

        private Color[] Render() => RenderEdits(PresetCarrier());

        private RecolorEdit PresetCarrier()
        {
            var carriers = PresetCarriers.CarriersOf(_component);
            Assert.That(carriers.Count, Is.EqualTo(1), "前提: テクスチャ 1 枚ぶんの運び役");
            return carriers[0];
        }

        private Color[] RenderEdits(params RecolorEdit[] edits)
        {
            var users = RecolorPreview.CollectUsers(new[] { _renderer }, _texture);
            var jobs = edits.Select(e => RecolorPipeline.PrepareJob(e, _texture, Size, users)).ToArray();
            Assert.That(jobs, Has.None.Null);
            var result = RecolorPipeline.Run(new PipelineInput { sourceAsset = _texture, workingSize = Size, jobs = jobs });
            try
            {
                var tex = new Texture2D(result.width, result.height, TextureFormat.RGBAHalf, false, true);
                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = result;
                    tex.ReadPixels(new Rect(0, 0, result.width, result.height), 0, 0, false);
                    tex.Apply(false);
                    return tex.GetPixels();
                }
                finally
                {
                    RenderTexture.active = previous;
                    Object.DestroyImmediate(tex);
                }
            }
            finally
            {
                RecolorPipeline.DestroyWorkTexture(result);
            }
        }

        private static Vector3 LabOfLinear(Color linear) => OklabConverter.LinearRGBToOklab(new Vector3(linear.r, linear.g, linear.b));

        private static float Gap(Color a, Color b) => (LabOfLinear(a) - LabOfLinear(b)).magnitude;

        [Test]
        public void 上書きが無ければ_2つの島は別の色になる()
        {
            ApplyPreset();

            var pixels = Render();

            Assert.That(Gap(pixels[Row * Size + LeftX], pixels[Row * Size + RightX]), Is.GreaterThan(0.1f));
        }

        [Test]
        public void 島の上書きを足すと_1つ目の島が2つ目の島と同じ色になり_2つ目の島は変わらない()
        {
            var preset = ApplyPreset();
            var before = Render();

            PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), Island(preset, RightTriangle));
            MaskCache.ClearCache();
            var after = Render();

            Assert.That(Gap(after[Row * Size + LeftX], after[Row * Size + RightX]), Is.LessThan(0.02f), "左の島は右の島の色");
            Assert.That(Gap(after[Row * Size + RightX], before[Row * Size + RightX]), Is.LessThan(0.005f), "右の島はそのまま");
        }

        [Test]
        public void 島の上書きを外すと_元の色に戻る()
        {
            var preset = ApplyPreset();
            var before = Render();
            PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), Island(preset, RightTriangle));
            Render();

            PresetJoins.RemoveIsland(_component, preset, 0);
            var after = Render();

            Assert.That(Gap(after[Row * Size + LeftX], before[Row * Size + LeftX]), Is.LessThan(0.005f));
        }

        [Test]
        public void 変更先の島が2色のグラデーションなら_1つ目の島の明るい所と暗い所が変更先の明るい所と暗い所の色になる()
        {
            // 左の島: 上 6 割が明るい黄・下が暗い紫。右の島: 上が明るい水色・下が暗い青（右は枠の違う 2 色なのでつながる）
            var leftTop = new Color(0.9f, 0.8f, 0.3f);
            var leftBottom = new Color(0.35f, 0.1f, 0.4f);
            var rightTop = new Color(0.3f, 0.8f, 0.85f);
            var rightBottom = new Color(0.1f, 0.15f, 0.6f);
            var pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    pixels[y * Size + x] = x < Size / 2 ? (y >= 13 ? leftTop : leftBottom) : (y >= 13 ? rightTop : rightBottom);
            _texture.SetPixels(pixels);
            _texture.Apply();

            var preset = RecolorPresetEdit.CreateNew();
            preset.targets.Add(_part);
            preset.textures.Add(_texture);
            foreach (var c in new[] { leftTop, leftBottom, rightTop, rightBottom }) preset.seeds.Add(Lab(c));
            preset.seedSlots.AddRange(new[] { 0, 1, 2, 3 });
            preset.slotColors.AddRange(new[] { new Color(1f, 0.9f, 0.1f), new Color(0.5f, 0.1f, 0.1f), new Color(0.6f, 1f, 0.6f), new Color(0.1f, 0.3f, 0.1f) });
            preset.sourceColors.AddRange(preset.slotColors);
            preset.boundaryBlur = 0f;
            _component.presetEdits.Add(preset);
            var right = Island(preset, RightTriangle);
            Assume.That(right.farEnd, Is.GreaterThanOrEqualTo(0), "前提: 右の島は 2 色でつながる");

            Assert.That(PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), right), Is.EqualTo(PresetJoins.IslandJoinResult.Added));
            var after = Render();

            Assert.That(Gap(after[Row * Size + LeftX], after[Row * Size + RightX]), Is.LessThan(0.03f), "明るい所どうし");
            Assert.That(Gap(after[LowRow * Size + LeftX], after[LowRow * Size + RightX]), Is.LessThan(0.03f), "暗い所どうし");
        }

        [Test]
        public void 変更先は_クリックした所の色で決まり_島のいちばん広い色にはならない()
        {
            // 右の島: ほとんどが青・上の一部が黄緑。黄緑の所をクリックする
            var accent = new Color(0.6f, 0.9f, 0.2f);
            var pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    pixels[y * Size + x] = x < Size / 2 ? Red : (y >= AccentRow ? accent : Blue);
            _texture.SetPixels(pixels);
            _texture.Apply();
            var preset = ApplyPreset();
            int accentSeed = Enumerable.Range(0, preset.seeds.Count).OrderBy(i => (preset.seeds[i] - Lab(accent)).magnitude).First();
            var to = Island(preset, RightUpperTriangle, new Vector2(0.9f, 0.92f));

            Assert.That(to.clicked, Is.EqualTo(accentSeed), "クリックした所の種");
            Assert.That(to.anchor, Is.Not.EqualTo(accentSeed), "前提: 島の基準は広い青");
            PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), to);
            var after = Render();

            Assert.That(Gap(after[Row * Size + LeftX], after[AccentCheckRow * Size + RightX]), Is.LessThan(0.03f), "左の島は右の島の黄緑の所の色");
        }

        [Test]
        public void 変更する島もクリックした所の色を基準にし_その所が変更先の色になる()
        {
            // 左の島: ほとんどが赤・上の一部が黄緑。黄緑の所をクリックして、右の青にそろえる
            var accent = new Color(0.6f, 0.9f, 0.2f);
            var pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    pixels[y * Size + x] = x >= Size / 2 ? Blue : (y >= AccentRow ? accent : Red);
            _texture.SetPixels(pixels);
            _texture.Apply();
            var preset = ApplyPreset();
            int accentSeed = Enumerable.Range(0, preset.seeds.Count).OrderBy(i => (preset.seeds[i] - Lab(accent)).magnitude).First();
            var from = Island(preset, LeftOtherTriangle, new Vector2(0.1f, 0.92f));

            Assert.That(from.anchor, Is.Not.EqualTo(accentSeed), "前提: 島の基準は広い赤");
            PresetJoins.AddIsland(_component, preset, from, Island(preset, RightTriangle));
            var after = Render();

            Assert.That(Gap(after[AccentCheckRow * Size + LeftX], after[Row * Size + RightX]), Is.LessThan(0.03f), "左の黄緑の所は右の青");
        }

        [Test]
        public void 変更する島の影の所をクリックすると_影の所が変更先の色になる()
        {
            // 左の島: 下が赤・上が同じ赤の暗い所（影）。島の基準は明るい赤になる。暗い所をクリックして右の青にそろえる
            var shade = new Color(Red.r * 0.3f, Red.g * 0.3f, Red.b * 0.3f, 1f);
            var pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    pixels[y * Size + x] = x >= Size / 2 ? Blue : (y >= Size / 2 ? shade : Red);
            _texture.SetPixels(pixels);
            _texture.Apply();
            var preset = ApplyPreset();
            int shadeSeed = Enumerable.Range(0, preset.seeds.Count).OrderBy(i => (preset.seeds[i] - Lab(shade)).magnitude).First();
            var from = Island(preset, LeftOtherTriangle, new Vector2(0.1f, 0.92f));

            Assert.That(from.anchor, Is.Not.EqualTo(shadeSeed), "前提: 島の基準は明るい赤");
            PresetJoins.AddIsland(_component, preset, from, Island(preset, RightTriangle));
            var after = Render();

            Assert.That(Gap(after[Row * Size + LeftX], after[Row * Size + RightX]), Is.LessThan(0.03f), "左の暗い所は右の青");
        }

        [Test]
        public void 変更先の影の所をクリックすると_影の所に見えている色になる()
        {
            // 右の島: 下が青・上が同じ青の暗い所（影）。島の基準は明るい青になる。暗い所をクリックして左の赤をそろえる
            var shade = new Color(Blue.r * 0.3f, Blue.g * 0.3f, Blue.b * 0.3f, 1f);
            var pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    pixels[y * Size + x] = x < Size / 2 ? Red : (y >= Size / 2 ? shade : Blue);
            _texture.SetPixels(pixels);
            _texture.Apply();
            var preset = ApplyPreset();
            int shadeSeed = Enumerable.Range(0, preset.seeds.Count).OrderBy(i => (preset.seeds[i] - Lab(shade)).magnitude).First();
            var to = Island(preset, RightUpperTriangle, new Vector2(0.9f, 0.92f));

            Assert.That(to.anchor, Is.Not.EqualTo(shadeSeed), "前提: 島の基準は明るい青");
            PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), to);
            var after = Render();

            Assert.That(Gap(after[Row * Size + LeftX], after[Row * Size + RightX]), Is.LessThan(0.03f), "左の島は右の暗い所に見えている色");
        }

        [Test]
        public void 配色の上に重ねた普通の編集は_配色が無いときと同じ色になる()
        {
            ApplyPreset();
            var normal = new RecolorEdit
            {
                id = "normal",
                enabled = true,
                sourceTexture = _texture,
                hasTarget = true,
                targetColor = new Color(0.2f, 0.8f, 0.3f),
                mode = SelectionMode.Box,
                wholeTexture = true,
                seedRenderer = _renderer,
            };
            var alone = RenderEdits(normal);
            var stacked = RenderEdits(PresetCarrier(), normal);

            Assert.That(Gap(stacked[Row * Size + LeftX], alone[Row * Size + LeftX]), Is.LessThan(0.01f), "左");
            Assert.That(Gap(stacked[Row * Size + RightX], alone[Row * Size + RightX]), Is.LessThan(0.01f), "右");
        }

        [Test]
        public void 配色の上に重ねた普通の編集の不透明度を下げると_配色の色と混ざり元の色は出ない()
        {
            ApplyPreset();
            RecolorEdit Normal(float strength) => new RecolorEdit
            {
                id = "normal",
                enabled = true,
                sourceTexture = _texture,
                hasTarget = true,
                targetColor = new Color(0.2f, 0.8f, 0.3f),
                mode = SelectionMode.Box,
                wholeTexture = true,
                seedRenderer = _renderer,
                strength = strength,
            };
            var presetOnly = Render();
            var full = RenderEdits(PresetCarrier(), Normal(1f));
            var half = RenderEdits(PresetCarrier(), Normal(0.5f));

            int i = Row * Size + LeftX;
            var expected = Color.Lerp(presetOnly[i], full[i], 0.5f);
            Assert.That(Gap(half[i], expected), Is.LessThan(0.01f), "配色の色と普通の編集の色の中間");
        }

        [Test]
        public void 島の中に色相の違う色が混ざっていると_その開きを島の上書きに覚える()
        {
            // 左の島: 上がピンク・下が青寄りの紫（同じくらいの明るさ）
            var pink = new Color(0.75f, 0.45f, 0.55f);
            var violet = new Color(0.5f, 0.45f, 0.75f);
            var pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    pixels[y * Size + x] = x < Size / 2 ? (y >= 16 ? pink : violet) : Blue;
            _texture.SetPixels(pixels);
            _texture.Apply();
            var preset = ApplyPreset();
            var from = Island(preset, LeftTriangle);

            Assert.That(from.chromaFloor, Is.GreaterThan(PresetSplit.ChromaFloor), "色の開きで床が上がる");
            PresetJoins.AddIsland(_component, preset, from, Island(preset, RightTriangle));
            Assert.That(preset.islandJoins[0].chromaFloor, Is.EqualTo(from.chromaFloor));
        }

        [Test]
        public void 上書きが上限まであると_新しい島には足さない()
        {
            var preset = ApplyPreset();
            for (int i = 0; i < RecolorPresetEdit.MaxIslandJoins; i++) preset.islandJoins.Add(new RecolorPresetIslandJoin());

            Assert.That(PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), Island(preset, RightTriangle)),
                Is.EqualTo(PresetJoins.IslandJoinResult.Full));
            Assert.That(preset.islandJoins.Count, Is.EqualTo(RecolorPresetEdit.MaxIslandJoins));
        }

        [Test]
        public void 上書きが上限まであっても_同じ1つ目の島なら置き換えられる()
        {
            var preset = ApplyPreset();
            for (int i = 0; i < RecolorPresetEdit.MaxIslandJoins - 1; i++) preset.islandJoins.Add(new RecolorPresetIslandJoin());
            PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), Island(preset, RightTriangle));

            Assert.That(PresetJoins.AddIsland(_component, preset, Island(preset, LeftOtherTriangle), Island(preset, RightTriangle)),
                Is.EqualTo(PresetJoins.IslandJoinResult.Added));
            Assert.That(preset.islandJoins.Count, Is.EqualTo(RecolorPresetEdit.MaxIslandJoins));
        }

        [Test]
        public void 一覧に出す変更先の色は_変更先の種の枠の色()
        {
            var preset = ApplyPreset();
            var right = Island(preset, RightTriangle);
            PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), right);

            Assert.That(PresetJoins.IslandTargetColor(preset, preset.islandJoins[0], out var color), Is.True);
            Assert.That(color, Is.EqualTo(preset.slotColors[preset.seedSlots[right.anchor]]));
        }

        [Test]
        public void 適用先から外れたメッシュの上書きは_効いていないと分かる()
        {
            var preset = ApplyPreset();
            PresetJoins.AddIsland(_component, preset, Island(preset, LeftTriangle), Island(preset, RightTriangle));
            preset.excludedRenderers.Add(_renderer);

            Assert.That(PresetJoins.IslandTargetColor(preset, preset.islandJoins[0], out _), Is.False);
        }
    }
}
