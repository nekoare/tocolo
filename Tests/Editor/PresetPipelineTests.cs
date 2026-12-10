using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.NDMF;
using Nekoare.ClickRecolor.Editor.Pipeline;
using Nekoare.ClickRecolor.Editor.Preset;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// プリセットの編集の運び役を PrepareJob → Run に通す GPU テスト。
    /// 同じテクスチャを使う 2 枚の四角形のうち、左（uv.x 0〜0.4）だけを範囲に入れる。
    /// 左は赤・青・緑の帯、すき間と右（uv.x 0.6〜1）は緑。種は赤と青で、緑はどの種からも遠い
    /// </summary>
    public class PresetPipelineTests
    {
        private const int Size = 64;
        private const int Row = Size / 2;
        private const int RedX = 4;
        private const int BlueX = 13;
        private const int InnerGreenX = 22;
        private const int OuterGreenX = 50;

        private static readonly Color Red = new Color(0.8f, 0.1f, 0.1f, 1f);
        private static readonly Color Blue = new Color(0.1f, 0.2f, 0.8f, 1f);
        private static readonly Color Green = new Color(0.1f, 0.8f, 0.2f, 1f);
        private static readonly Color Yellow = new Color(1f, 0.85f, 0f, 1f);
        private static readonly Color Cyan = new Color(0f, 0.8f, 0.8f, 1f);

        private readonly List<Object> _cleanup = new List<Object>();

        [SetUp]
        public void SetUp()
        {
            if (!SystemInfo.supportsComputeShaders
                || !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf)
                || !SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.R8))
            {
                Assert.Ignore("この環境はcompute shader（R8 / ARGBHalfへの書き込み）に対応していません");
            }
            Assert.That(RecolorPipeline.IsShiftAvailable, Is.True, "ColorShift.computeが読み込めません");
            Assert.That(PresetLabels.IsAvailable, Is.True, "PresetLabel.computeが読み込めません");
            MaskCache.ClearCache();
        }

        [TearDown]
        public void TearDown()
        {
            MaskCache.ClearCache();
            CoverageMask.ClearCache();
            ToolSession.Clear();
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T obj) where T : Object
        {
            _cleanup.Add(obj);
            return obj;
        }

        private Mesh MakeQuad(float uMin, float uMax)
        {
            var mesh = Track(new Mesh());
            mesh.vertices = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 1f, 0f) };
            mesh.uv = new[] { new Vector2(uMin, 0f), new Vector2(uMax, 0f), new Vector2(uMin, 1f), new Vector2(uMax, 1f) };
            mesh.triangles = new[] { 0, 1, 2, 2, 1, 3 };
            return mesh;
        }

        /// <summary>UV の u が離れた 2 枚の四角（島 2 つ）: 0〜uSplitA と uSplitB〜uMax</summary>
        private Mesh MakeTwoQuads(float uSplitA, float uSplitB, float uMax)
        {
            var mesh = Track(new Mesh());
            mesh.vertices = new[]
            {
                new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 1f, 0f),
                new Vector3(2f, 0f, 0f), new Vector3(3f, 0f, 0f), new Vector3(2f, 1f, 0f), new Vector3(3f, 1f, 0f),
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(uSplitA, 0f), new Vector2(0f, 1f), new Vector2(uSplitA, 1f),
                new Vector2(uSplitB, 0f), new Vector2(uMax, 0f), new Vector2(uSplitB, 1f), new Vector2(uMax, 1f),
            };
            mesh.triangles = new[] { 0, 1, 2, 2, 1, 3, 4, 5, 6, 6, 5, 7 };
            return mesh;
        }

        private static Color ColorAt(int x)
        {
            // 被覆は三角形の辺から 1px 広く塗られるので、範囲の右のすき間も、白や黒の種に近づかない緑にしておく
            if (x < 9) return Red;
            if (x < 18) return Blue;
            return Green;
        }

        private sealed class Setup
        {
            public Texture2D source;
            public ClickRecolor component;
            public RecolorPresetEdit preset;
            public GameObject inner;
            public List<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users;
        }

        private Setup MakeSetup()
        {
            var source = Track(new Texture2D(Size, Size, TextureFormat.RGBA32, false));
            var pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) pixels[y * Size + x] = ColorAt(x);
            source.SetPixels(pixels);
            source.Apply();

            var material = Track(new Material(Shader.Find("Standard")));
            material.SetTexture("_MainTex", source);
            var root = Track(new GameObject("Root"));
            var component = root.AddComponent<ClickRecolor>();
            // 島の中は島の基準の種の枠で変わるので、赤と青を別の島にして、枠ごとに別の色になるのを見る
            var inner = AddQuad(root, "Inner", MakeTwoQuads(8f / Size, 10f / Size, 0.4f), material);
            var outer = AddQuad(root, "Outer", MakeQuad(0.6f, 1f), material);

            var preset = RecolorPresetEdit.CreateNew();
            // 当てる編集の既定は上限なしなので、「枠なしの画素」を作れるよう上限を付ける
            preset.maxDistance = 0.141f;
            preset.name = "Inner";
            preset.targets.Add(inner.gameObject);
            preset.textures.Add(source);
            preset.seeds.Add(Lab(Red));
            preset.seedSlots.Add(0);
            preset.seeds.Add(Lab(Blue));
            preset.seedSlots.Add(1);
            preset.slotColors.Add(Yellow);
            preset.slotColors.Add(Cyan);
            component.presetEdits.Add(preset);

            return new Setup
            {
                source = source,
                component = component,
                preset = preset,
                inner = inner.gameObject,
                users = RecolorPreview.CollectUsers(new Renderer[] { inner, outer }, source),
            };
        }

        private static Renderer AddQuad(GameObject root, string name, Mesh mesh, Material material)
        {
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            return renderer;
        }

        /// <summary>sRGB の色を、作業 RT（線形）で読んだときの Oklab にする</summary>
        private static Vector3 Lab(Color srgb) => OklabConverter.LinearRGBToOklab(OklabConverter.SRGBToLinear(srgb));

        private static RecolorEdit CarrierOf(Setup s)
        {
            var carriers = PresetCarriers.CarriersOf(s.component);
            Assert.That(carriers.Count, Is.EqualTo(1), "前提: テクスチャ 1 枚ぶんの運び役");
            return carriers[0];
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

        private static float HueOf(Color linear)
        {
            var lab = OklabConverter.LinearRGBToOklab(new Vector3(linear.r, linear.g, linear.b));
            return Mathf.Atan2(lab.z, lab.y);
        }

        private static float HueOfSrgb(Color srgb) => OklabConverter.SRGBToOklch(srgb).z;

        private static float HueDifference(float a, float b) => Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, b * Mathf.Rad2Deg)) * Mathf.Deg2Rad;

        private static void AssertUnchanged(Color actual, Color srgb, string message)
        {
            var expected = srgb.linear;
            Assert.That(actual.r, Is.EqualTo(expected.r).Within(0.01f), message);
            Assert.That(actual.g, Is.EqualTo(expected.g).Within(0.01f), message);
            Assert.That(actual.b, Is.EqualTo(expected.b).Within(0.01f), message);
        }

        [Test]
        public void 運び役を通すと_枠ごとに別の色へ変わり_範囲の外と枠なしの画素は元のまま()
        {
            var s = MakeSetup();
            var job = RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users);
            Assert.That(job, Is.Not.Null);
            Assert.That(job.ShiftParts.Count, Is.EqualTo(2), "画素のある枠が 2 つ");

            var result = RecolorPipeline.Run(new PipelineInput { sourceAsset = s.source, workingSize = Size, jobs = new[] { job } });
            Assert.That(result, Is.Not.Null);
            try
            {
                var pixels = ReadLinear(result);
                Assert.That(HueDifference(HueOf(pixels[Row * Size + RedX]), HueOfSrgb(Yellow)), Is.LessThan(0.3f), "赤の所は枠 0 の黄色の色相");
                Assert.That(HueDifference(HueOf(pixels[Row * Size + BlueX]), HueOfSrgb(Cyan)), Is.LessThan(0.3f), "青の所は枠 1 の水色の色相");
                AssertUnchanged(pixels[Row * Size + InnerGreenX], Green, "範囲の中でも、どの種からも遠い緑は元のまま");
                AssertUnchanged(pixels[Row * Size + OuterGreenX], Green, "範囲の外の緑は元のまま");
            }
            finally
            {
                RecolorPipeline.DestroyWorkTexture(result);
            }
        }

        [Test]
        public void 無効にした運び役は_何も変えない()
        {
            var s = MakeSetup();
            s.preset.enabled = false;
            var job = RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users);

            var result = RecolorPipeline.Run(new PipelineInput { sourceAsset = s.source, workingSize = Size, jobs = new[] { job } });
            try
            {
                AssertUnchanged(ReadLinear(result)[Row * Size + RedX], Red, "赤のまま");
            }
            finally
            {
                RecolorPipeline.DestroyWorkTexture(result);
            }
        }

        [Test]
        public void 枠の色だけ変えたときは地図を作り直さず_種を変えたら作り直す()
        {
            var s = MakeSetup();
            var first = RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users);
            Assert.That(first, Is.Not.Null);

            s.preset.slotColors[0] = Color.magenta;
            var recolored = RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users);
            Assert.That(recolored.mask, Is.SameAs(first.mask), "色だけなら MaskCache に当たる");
            Assert.That(recolored.ShiftParts[0].labels, Is.SameAs(first.ShiftParts[0].labels));

            s.preset.seeds[0] = s.preset.seeds[0] + new Vector3(0.01f, 0f, 0f);
            var reseeded = RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users);
            Assert.That(reseeded, Is.Not.Null);
            Assert.That(reseeded.mask, Is.Not.SameAs(first.mask), "種が変われば作り直す");
        }

        [Test]
        public void 枠の色を変えると_地図を作り直さずに新しい色で塗る()
        {
            var s = MakeSetup();
            RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users);
            s.preset.slotColors[0] = Cyan;
            var job = RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users);

            var result = RecolorPipeline.Run(new PipelineInput { sourceAsset = s.source, workingSize = Size, jobs = new[] { job } });
            try
            {
                Assert.That(HueDifference(HueOf(ReadLinear(result)[Row * Size + RedX]), HueOfSrgb(Cyan)), Is.LessThan(0.3f));
            }
            finally
            {
                RecolorPipeline.DestroyWorkTexture(result);
            }
        }

        [Test]
        public void 範囲のRendererが見つからなければnull()
        {
            var s = MakeSetup();
            s.preset.targets.Clear();
            s.preset.targets.Add(Track(new GameObject("NoRenderer")));

            Assert.That(RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users), Is.Null);
        }

        [Test]
        public void どの枠にも画素が無ければnull()
        {
            var s = MakeSetup();
            s.preset.seeds[0] = Lab(Color.white);
            s.preset.seeds[1] = Lab(Color.black);

            Assert.That(RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users), Is.Null);
        }

        [Test]
        public void 画素の無い枠は部分に入れない()
        {
            var s = MakeSetup();
            s.preset.seeds[1] = Lab(Color.white);

            var job = RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users);

            Assert.That(job, Is.Not.Null);
            Assert.That(job.ShiftParts.Count, Is.EqualTo(1));
            Assert.That(job.ShiftParts[0].slot, Is.EqualTo(0));
        }

        [Test]
        public void 統計の共有と土台への付け替えに通しても落ちず_プリセットのジョブはそのまま()
        {
            var s = MakeSetup();
            var job = RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users);
            var baseTexture = Track(new Texture2D(Size, Size, TextureFormat.RGBA32, false));

            RecolorPipeline.ShareGroupStats(new[] { job, job });
            var rebased = RecolorPipeline.RebaseStats(new[] { job }, baseTexture, s.source, Size);

            Assert.That(rebased, Has.Count.EqualTo(1));
            Assert.That(rebased[0], Is.SameAs(job));
        }

        [Test]
        public void マスクだけ書き出しでは_枠に入る所だけ重みが付く()
        {
            var s = MakeSetup();
            var job = RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users);
            var accumulate = MaskTextures.Create(Size, Size, "PresetPipelineTests_Weights");
            try
            {
                Assert.That(RecolorPipeline.AccumulateWeights(accumulate, new[] { job }), Is.True);
                var weights = FloodFill.ReadR8(accumulate);
                Assert.That(weights[Row * Size + RedX], Is.EqualTo(255), "枠 0");
                Assert.That(weights[Row * Size + BlueX], Is.EqualTo(255), "枠 1");
                Assert.That(weights[Row * Size + InnerGreenX], Is.EqualTo(0), "枠なし");
                Assert.That(weights[Row * Size + OuterGreenX], Is.EqualTo(0), "範囲の外");
            }
            finally
            {
                MaskTextures.Destroy(accumulate);
            }
        }

        [Test]
        public void キャッシュを消すと地図も解放され_古いジョブは素通しになる()
        {
            var s = MakeSetup();
            var job = RecolorPipeline.PrepareJob(CarrierOf(s), s.source, Size, s.users);
            var labels = job.ShiftParts[0].labels;

            MaskCache.ClearCache();
            Assert.That(labels == null, Is.True, "地図も解放される");

            var result = RecolorPipeline.Run(new PipelineInput { sourceAsset = s.source, workingSize = Size, jobs = new[] { job } });
            try
            {
                AssertUnchanged(ReadLinear(result)[Row * Size + RedX], Red, "赤のまま");
            }
            finally
            {
                RecolorPipeline.DestroyWorkTexture(result);
            }
        }
    }
}
