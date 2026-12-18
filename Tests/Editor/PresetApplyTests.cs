using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.Pipeline;
using Nekoare.ClickRecolor.Editor.Preset;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// プリセットを当てる処理（PresetApply）の GPU テスト。
    /// 板のテクスチャは左 6 割が赤・右 4 割が青（赤のほうが広い）
    /// </summary>
    public class PresetApplyTests
    {
        private const int Size = 64;
        private const int RedWidth = 38;
        private const string SetId = "set-a";

        private static readonly Color Red = new Color(0.8f, 0.1f, 0.1f, 1f);
        private static readonly Color Blue = new Color(0.1f, 0.2f, 0.8f, 1f);
        private static readonly Color Yellow = new Color(1f, 0.85f, 0f, 1f);
        private static readonly Color Cyan = new Color(0f, 0.8f, 0.8f, 1f);
        private static readonly Color Magenta = new Color(0.9f, 0f, 0.7f, 1f);
        private static readonly Color[] Colors = { Yellow, Cyan, Magenta };

        private readonly List<Object> _cleanup = new List<Object>();
        private Texture2D _texture;
        private Material _material;
        private GameObject _root;
        private ClickRecolor _component;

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
            for (int y = 0; y < Size; y++) for (int x = 0; x < Size; x++) pixels[y * Size + x] = x < RedWidth ? Red : Blue;
            _texture.SetPixels(pixels);
            _texture.Apply();

            _material = Track(new Material(Shader.Find("Standard")));
            _material.SetTexture("_MainTex", _texture);
            _root = Track(new GameObject("Root"));
            _component = _root.AddComponent<ClickRecolor>();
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

        private GameObject AddPlate(string name)
        {
            var mesh = Track(new Mesh());
            mesh.vertices = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 1f, 0f) };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
            mesh.triangles = new[] { 0, 1, 2, 2, 1, 3 };
            var child = new GameObject(name);
            child.transform.SetParent(_root.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            child.AddComponent<MeshRenderer>().sharedMaterial = _material;
            return child;
        }

        private RecolorPresetEdit Apply(IReadOnlyList<GameObject> targets, string setId = SetId, IReadOnlyList<Color> colors = null)
            => PresetApply.Apply(_component, targets, colors ?? Colors, setId, 0f);

        private static Vector3 Lab(Color srgb) => OklabConverter.LinearRGBToOklab(OklabConverter.SRGBToLinear(srgb));

        [Test]
        public void 二色の板に当てると_種が2つできて明るさの近いプリセットの色が付く()
        {
            var plate = AddPlate("Plate");

            var preset = Apply(new[] { plate });

            Assert.That(preset, Is.Not.Null);
            Assert.That(_component.presetEdits, Is.EqualTo(new[] { preset }));
            Assert.That(preset.seeds.Count, Is.EqualTo(2));
            Assert.That(PresetSplit.Distance(preset.seeds[0], Lab(Red), 1f, 1f), Is.LessThan(0.02f), "広い赤が先");
            Assert.That(PresetSplit.Distance(preset.seeds[1], Lab(Blue), 1f, 1f), Is.LessThan(0.02f));
            Assert.That(preset.seedSlots, Is.EqualTo(new[] { 0, 1 }));
            // 赤（L 0.54）と青（L 0.43）に、明るさの順を崩さずにいちばん近い水色（0.77）と赤紫（0.62）が付く。いちばん明るい黄色は使わない
            Assert.That(preset.slotColors, Is.EqualTo(new[] { Cyan, Magenta }));
            Assert.That(preset.textures, Is.EqualTo(new[] { _texture }));
            Assert.That(preset.targets, Is.EqualTo(new[] { plate }));
            Assert.That(preset.name, Is.EqualTo("Plate"));
            Assert.That(preset.sourceSetId, Is.EqualTo(SetId));
            Assert.That(preset.rotation, Is.EqualTo(0));
            Assert.That(preset.enabled, Is.True);
        }

        [Test]
        public void 当てた編集は_種を選んだときと同じ色の測り方を覚える()
        {
            // 地図を作る側（GPU）は覚えた測り方で画素を振り分けるので、種を選んだ値と食い違うと範囲がずれる
            var preset = Apply(new[] { AddPlate("Plate") });

            Assert.That(preset.lightnessWeight, Is.EqualTo(RecolorPresetEdit.DefaultLightnessWeight));
            Assert.That(preset.chromaWeight, Is.EqualTo(RecolorPresetEdit.DefaultChromaWeight));
            Assert.That(preset.maxDistance, Is.EqualTo(RecolorPresetEdit.DefaultMaxDistance));
        }

        [Test]
        public void 作ったばかりの編集も_当てるときと同じ色の測り方を持つ()
        {
            // コードから作った編集や、測り方の欄が無い古いファイルから読んだ編集が、当てた編集と別の範囲にならないように
            var fresh = RecolorPresetEdit.CreateNew();

            Assert.That(fresh.lightnessWeight, Is.EqualTo(RecolorPresetEdit.DefaultLightnessWeight));
            Assert.That(fresh.chromaWeight, Is.EqualTo(RecolorPresetEdit.DefaultChromaWeight));
            Assert.That(fresh.maxDistance, Is.EqualTo(RecolorPresetEdit.DefaultMaxDistance));
        }

        [Test]
        public void 当てた編集は_範囲の画素の明るさの中央値を明るさの基準として覚える()
        {
            // 赤が 6 割なので中央値は赤の明るさ
            var preset = Apply(new[] { AddPlate("Plate") });

            Assert.That(preset.referenceLightness, Is.EqualTo(Lab(Red).x).Within(0.01f));
        }

        [Test]
        public void 当てた編集は_種ごとの広さと配色の色とまとめる値を覚える()
        {
            var preset = PresetApply.Apply(_component, new[] { AddPlate("Plate") }, Colors, SetId, 0.05f);

            Assert.That(preset.seedAreas.Count, Is.EqualTo(preset.seeds.Count));
            Assert.That(preset.seedAreas[0], Is.GreaterThan(preset.seedAreas[1]), "赤（6 割）が青より広い");
            Assert.That(preset.sourceColors, Is.EqualTo(Colors));
            Assert.That(preset.mergeDistance, Is.EqualTo(0.05f));
        }

        [Test]
        public void まとめる値を大きくして分け直すと_覚えた種が1つの枠にまとまる()
        {
            var preset = Apply(new[] { AddPlate("Plate") });

            Assert.That(PresetApply.Regroup(_component, preset, 1f), Is.True);

            Assert.That(preset.seedSlots, Is.EqualTo(new[] { 0, 0 }));
            Assert.That(preset.slotColors.Count, Is.EqualTo(1));
            Assert.That(preset.mergeDistance, Is.EqualTo(1f));
        }

        [Test]
        public void 分け直して元の値に戻すと_ずらした色の当てはめも元どおり()
        {
            var plate = AddPlate("Plate");
            Apply(new[] { plate });
            var preset = Apply(new[] { plate });
            var before = preset.slotColors.ToList();

            PresetApply.Regroup(_component, preset, 1f);
            PresetApply.Regroup(_component, preset, 0f);

            Assert.That(preset.slotColors, Is.EqualTo(before));
            Assert.That(preset.rotation, Is.EqualTo(1));
        }

        [Test]
        public void 当てた編集には_当てたときの境目のぼかしが残る()
        {
            var preset = PresetApply.Apply(_component, new[] { AddPlate("Plate") }, Colors, SetId, 0f, 0.07f);

            Assert.That(preset.boundaryBlur, Is.EqualTo(0.07f));
        }

        [Test]
        public void 境目のぼかしを変えると_編集の値だけ変わり枠と色はそのまま()
        {
            var preset = Apply(new[] { AddPlate("Plate") });
            var slots = preset.seedSlots.ToList();
            var colors = preset.slotColors.ToList();

            Assert.That(PresetApply.SetBoundaryBlur(_component, preset, 0.08f), Is.True);

            Assert.That(preset.boundaryBlur, Is.EqualTo(0.08f));
            Assert.That(preset.seedSlots, Is.EqualTo(slots));
            Assert.That(preset.slotColors, Is.EqualTo(colors));
        }

        [Test]
        public void 境目のぼかしは_0から上限までに収める()
        {
            var preset = Apply(new[] { AddPlate("Plate") });

            PresetApply.SetBoundaryBlur(_component, preset, 5f);
            Assert.That(preset.boundaryBlur, Is.EqualTo(RecolorPresetEdit.MaxBoundaryBlur));
            PresetApply.SetBoundaryBlur(_component, preset, -1f);
            Assert.That(preset.boundaryBlur, Is.EqualTo(0f));
        }

        [Test]
        public void 広さや配色を覚えていない編集は_分け直さない()
        {
            var preset = Apply(new[] { AddPlate("Plate") });
            preset.seedAreas.Clear();
            preset.sourceColors.Clear();

            Assert.That(PresetApply.Regroup(_component, preset, 1f), Is.False);
            Assert.That(preset.seedSlots, Is.EqualTo(new[] { 0, 1 }));
        }

        private GameObject AddGreenPlate(string name)
        {
            var green = Track(new Texture2D(Size, Size, TextureFormat.RGBA32, false));
            var pixels = new Color[Size * Size];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color(0.1f, 0.8f, 0.2f, 1f);
            green.SetPixels(pixels);
            green.Apply();
            var material = Track(new Material(Shader.Find("Standard")));
            material.SetTexture("_MainTex", green);
            var plate = AddPlate(name);
            plate.GetComponent<MeshRenderer>().sharedMaterial = material;
            return plate;
        }

        [Test]
        public void 除外リストにあるRendererは_当てるときに範囲から外れ_その色は種にならない()
        {
            var plate = AddPlate("Plate");
            var excluded = AddGreenPlate("Excluded");
            _component.excludedRenderers.Add(excluded.GetComponent<Renderer>());

            var preset = Apply(new[] { _root });

            Assert.That(preset.excludedRenderers, Is.EqualTo(new[] { excluded.GetComponent<Renderer>() }));
            Assert.That(PresetCarriers.RangeRenderers(preset), Is.EqualTo(new[] { plate.GetComponent<Renderer>() }));
            Assert.That(preset.textures, Is.EqualTo(new[] { _texture }), "緑のテクスチャは対象にしない");
            Assert.That(preset.seeds.Count, Is.EqualTo(2), "赤と青だけ");
        }

        [Test]
        public void 当てたあとに除外リストを変えても_範囲のRendererは当て直すまで変わらない()
        {
            var plate = AddPlate("Plate");
            var excluded = AddGreenPlate("Excluded");
            _component.excludedRenderers.Add(excluded.GetComponent<Renderer>());
            var preset = Apply(new[] { _root });

            _component.excludedRenderers.Clear();
            _component.excludedRenderers.Add(plate.GetComponent<Renderer>());

            Assert.That(PresetCarriers.RangeRenderers(preset), Is.EqualTo(new[] { plate.GetComponent<Renderer>() }));
        }

        [Test]
        public void 同じ範囲に当て直すと_編集は増えずに書き換わる()
        {
            var plate = AddPlate("Plate");
            var first = Apply(new[] { plate });

            var second = Apply(new[] { plate }, "set-b", new[] { Magenta, Yellow });

            Assert.That(second, Is.SameAs(first));
            Assert.That(_component.presetEdits.Count, Is.EqualTo(1));
            Assert.That(second.slotColors, Is.EqualTo(new[] { Yellow, Magenta }), "明るい赤に明るい黄色");
            Assert.That(second.sourceSetId, Is.EqualTo("set-b"));
        }

        [Test]
        public void 同じ色にする組を足すと_2つの種が同じ枠になり_取り消し1回で戻る()
        {
            var preset = Apply(new[] { AddPlate("Plate") });
            Assume.That(preset.seedSlots, Is.EqualTo(new[] { 0, 1 }));
            Undo.IncrementCurrentGroup();

            Assert.That(PresetJoins.Add(_component, preset, 1, 0), Is.True);

            Assert.That(preset.seedSlots[0], Is.EqualTo(preset.seedSlots[1]));
            Assert.That(preset.joins.Count, Is.EqualTo(1));
            Assert.That(PresetSplit.Distance(preset.joins[0].from, Lab(Blue), 1f, 1f), Is.LessThan(0.02f), "移す所は青");
            Assert.That(PresetSplit.Distance(preset.joins[0].to, Lab(Red), 1f, 1f), Is.LessThan(0.02f), "合わせる先は赤");

            Undo.PerformUndo();
            Assert.That(_component.presetEdits[0].joins, Is.Empty);
            Assert.That(_component.presetEdits[0].seedSlots, Is.EqualTo(new[] { 0, 1 }));
        }

        [Test]
        public void クリックした所の種は_その画素の色の種になる()
        {
            // 左 6 割が赤・右が青の板（三角形 0 が左下、1 が右上）
            var plate = AddPlate("Plate");
            var preset = Apply(new[] { plate });
            var renderer = plate.GetComponent<Renderer>();

            Assert.That(PresetJoins.SeedAt(preset, renderer, 0, 0, new Vector2(0.2f, 0.5f), _texture), Is.EqualTo(0), "赤");
            Assert.That(PresetJoins.SeedAt(preset, renderer, 0, 1, new Vector2(0.9f, 0.5f), _texture), Is.EqualTo(1), "青");
        }

        [Test]
        public void 範囲の外のRendererをクリックしても_種は無い()
        {
            var preset = Apply(new[] { AddPlate("A") });
            var other = AddPlate("B").GetComponent<Renderer>();

            Assert.That(PresetJoins.SeedAt(preset, other, 0, 0, new Vector2(0.2f, 0.5f), _texture), Is.EqualTo(-1));
        }

        [Test]
        public void 同じ範囲に当て直しても_同じ色にする組は残って効く()
        {
            var plate = AddPlate("Plate");
            var preset = Apply(new[] { plate });
            PresetJoins.Add(_component, preset, 1, 0);

            var again = Apply(new[] { plate }, "set-b", new[] { Magenta, Yellow });

            Assert.That(again.joins.Count, Is.EqualTo(1));
            Assert.That(again.seedSlots[0], Is.EqualTo(again.seedSlots[1]));
        }

        [Test]
        public void どの種からも遠い色も_いちばん近い種の枠に入る()
        {
            // 範囲が広いと種の数が足りず、面積の小さい色に種ができないことがある。そうした色も元の色のまま残さない
            var preset = Apply(new[] { AddPlate("Plate") });
            var green = Lab(new Color(0.1f, 0.8f, 0.2f, 1f));
            Assume.That(PresetSplit.Nearest(green, preset.seeds, preset.lightnessWeight, preset.chromaWeight, PresetSplit.NearDistance), Is.EqualTo(-1),
                "緑は赤と青のどちらからも遠い");

            Assert.That(PresetSplit.Nearest(green, preset.seeds, preset.lightnessWeight, preset.chromaWeight, preset.maxDistance), Is.Not.EqualTo(-1));
        }

        [Test]
        public void 同じ色にする組は_覚えた色に近い種が無ければ効かない()
        {
            var preset = Apply(new[] { AddPlate("Plate") });
            preset.joins.Add(new RecolorPresetJoin { from = Lab(new Color(0.1f, 0.8f, 0.2f, 1f)), to = Lab(Red) });

            Assert.That(PresetJoins.Resolve(preset), Is.EqualTo(new[] { (-1, -1) }));
        }

        [Test]
        public void 衣装の明るさは_当てた編集があればその種の明るさを広い順に返す()
        {
            var plate = AddPlate("Plate");
            var preset = Apply(new[] { plate });
            preset.seeds = new List<Vector3> { new Vector3(0.2f, 0f, 0f), new Vector3(0.8f, 0f, 0f) };
            preset.seedAreas = new List<float> { 10f, 90f };

            var lightness = PresetApply.CostumeLightness(_component, new[] { plate });

            Assert.That(lightness, Is.EqualTo(new[] { 0.8f, 0.2f }), "テクスチャを読まず、覚えた種を使う");
        }

        [Test]
        public void 衣装の明るさは_編集が無くても範囲の色から求め_編集は増えない()
        {
            var plate = AddPlate("Plate");

            var lightness = PresetApply.CostumeLightness(_component, new[] { plate });

            Assert.That(lightness.Count, Is.EqualTo(2));
            Assert.That(lightness[0], Is.EqualTo(Lab(Red).x).Within(0.02f), "広い赤が先");
            Assert.That(lightness[1], Is.EqualTo(Lab(Blue).x).Within(0.02f));
            Assert.That(_component.presetEdits == null || _component.presetEdits.Count == 0, Is.True);
        }

        [Test]
        public void 衣装の明るさは_範囲が空ならnull()
        {
            Assert.That(PresetApply.CostumeLightness(_component, new GameObject[0]), Is.Null);
        }

        [Test]
        public void 適用先の一覧には_当てたとき除外リストにあったメッシュを並べない()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            _component.excludedRenderers.Add(b.GetComponent<Renderer>());
            var preset = Apply(new[] { a, b });

            Assert.That(PresetApply.ListedRenderers(preset), Is.EqualTo(new[] { a.GetComponent<Renderer>() }));
        }

        [Test]
        public void 当てたあとで除外リストに足したメッシュは_色が掛かったままなので一覧に残る()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var preset = Apply(new[] { a, b });
            _component.excludedRenderers.Add(b.GetComponent<Renderer>());

            Assert.That(PresetApply.ListedRenderers(preset), Is.EqualTo(new[] { a.GetComponent<Renderer>(), b.GetComponent<Renderer>() }));
        }

        [Test]
        public void 適用先の一覧には_チェックを外したメッシュも並ぶ()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var preset = Apply(new[] { a, b });
            PresetApply.SetRendererOn(_component, preset, b.GetComponent<Renderer>(), false);

            Assert.That(PresetApply.ListedRenderers(preset), Is.EqualTo(new[] { a.GetComponent<Renderer>(), b.GetComponent<Renderer>() }));
        }

        [Test]
        public void メッシュを外すと_その編集の範囲から外れ_取り消し1回で戻る()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var preset = Apply(new[] { a, b });
            var rendererB = b.GetComponent<Renderer>();
            Undo.IncrementCurrentGroup();

            Assert.That(PresetApply.SetRendererOn(_component, preset, rendererB, false), Is.True);

            Assert.That(PresetCarriers.RangeRenderers(preset), Is.EqualTo(new[] { a.GetComponent<Renderer>() }));
            Assert.That(PresetApply.IsRendererOn(preset, rendererB), Is.False);
            Assert.That(_component.presetEdits.Count, Is.EqualTo(1), "編集は増えない");

            Undo.PerformUndo();
            Assert.That(PresetCarriers.RangeRenderers(_component.presetEdits[0]).Count, Is.EqualTo(2));
        }

        [Test]
        public void 外したメッシュを戻すと_範囲に戻る()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var preset = Apply(new[] { a, b });
            var rendererB = b.GetComponent<Renderer>();
            PresetApply.SetRendererOn(_component, preset, rendererB, false);

            Assert.That(PresetApply.SetRendererOn(_component, preset, rendererB, true), Is.True);

            Assert.That(PresetCarriers.RangeRenderers(preset).Count, Is.EqualTo(2));
            Assert.That(PresetApply.IsRendererOn(preset, rendererB), Is.True);
        }

        [Test]
        public void 適用先から一部を外すと_残りの物で当て直し_ずれと調整はそのまま()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var preset = Apply(new[] { a, b });
            preset.rotation = 1;
            preset.strength = 0.5f;
            string id = preset.id;

            Assert.That(PresetApply.SetRange(_component, id, new[] { a }), Is.True);

            Assert.That(_component.presetEdits.Count, Is.EqualTo(1), "差し替えで、編集は増えない");
            var after = _component.presetEdits[0];
            Assert.That(after.id, Is.EqualTo(id));
            Assert.That(after.targets, Is.EqualTo(new[] { a }));
            Assert.That(after.rotation, Is.EqualTo(1));
            Assert.That(after.strength, Is.EqualTo(0.5f));
        }

        [Test]
        public void 適用先を空にすると_そのプリセットの編集が消え_取り消し1回で戻る()
        {
            var keep = Apply(new[] { AddPlate("Other") }, "set-b", new[] { Magenta, Yellow });
            var preset = Apply(new[] { AddPlate("A") });
            Undo.IncrementCurrentGroup();

            Assert.That(PresetApply.SetRange(_component, preset.id, new GameObject[0]), Is.True);

            Assert.That(_component.presetEdits.Select(p => p.id), Is.EqualTo(new[] { keep.id }));
            Undo.PerformUndo();
            Assert.That(_component.presetEdits.Count, Is.EqualTo(2));
        }

        [Test]
        public void 残りが除外リストの物だけになると_そのプリセットの編集が消える()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var preset = Apply(new[] { a, b });
            _component.excludedRenderers.Add(b.GetComponent<Renderer>());

            Assert.That(PresetApply.SetRange(_component, preset.id, new[] { b }), Is.True);

            Assert.That(_component.presetEdits, Is.Empty);
        }

        [Test]
        public void 当てた編集が無ければ_適用先を変えても何も変えない()
        {
            var preset = Apply(new[] { AddPlate("A") });

            Assert.That(PresetApply.SetRange(_component, "missing", new GameObject[0]), Is.False);
            Assert.That(PresetApply.SetRange(_component, null, new GameObject[0]), Is.False);
            Assert.That(_component.presetEdits, Is.EqualTo(new[] { preset }));
        }

        [Test]
        public void 外したメッシュは_同じ範囲に当て直しても外れたまま()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            Apply(new[] { a, b });
            PresetApply.SetRendererOn(_component, _component.presetEdits[0], b.GetComponent<Renderer>(), false);

            var again = Apply(new[] { a, b }, "set-b", new[] { Magenta, Yellow });

            Assert.That(PresetCarriers.RangeRenderers(again), Is.EqualTo(new[] { a.GetComponent<Renderer>() }));
        }

        [Test]
        public void メッシュを外しても_色の当てはめのずれはそのまま()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            Apply(new[] { a, b });
            var preset = Apply(new[] { a, b });
            Assume.That(preset.rotation, Is.EqualTo(1));

            PresetApply.SetRendererOn(_component, preset, b.GetComponent<Renderer>(), false);

            Assert.That(preset.rotation, Is.EqualTo(1));
            Assert.That(preset.slotColors, Is.EqualTo(new[] { Magenta, Yellow }));
        }

        [Test]
        public void メッシュを外しても_ほかのメッシュの色の分け方と色は変わらない()
        {
            var a = AddPlate("A");
            var green = AddGreenPlate("Green");
            var preset = Apply(new[] { a, green });
            var seeds = preset.seeds.ToList();
            var seedSlots = preset.seedSlots.ToList();
            var slotColors = preset.slotColors.ToList();
            Assume.That(seeds.Count, Is.EqualTo(3), "赤・青・緑の 3 つ");

            Assert.That(PresetApply.SetRendererOn(_component, preset, green.GetComponent<Renderer>(), false), Is.True);

            Assert.That(preset.seeds, Is.EqualTo(seeds));
            Assert.That(preset.seedSlots, Is.EqualTo(seedSlots));
            Assert.That(preset.slotColors, Is.EqualTo(slotColors));
            Assert.That(PresetCarriers.RangeRenderers(preset), Is.EqualTo(new[] { a.GetComponent<Renderer>() }));
            Assert.That(preset.textures, Is.EqualTo(new[] { _texture }), "外したメッシュにしか無いテクスチャは運ばない");
        }

        [Test]
        public void 外したメッシュを戻すと_最初に当てたときと同じ分け方に戻る()
        {
            var a = AddPlate("A");
            var green = AddGreenPlate("Green");
            var preset = Apply(new[] { a, green });
            var seeds = preset.seeds.ToList();
            var seedSlots = preset.seedSlots.ToList();
            var textures = preset.textures.ToList();
            PresetApply.SetRendererOn(_component, preset, green.GetComponent<Renderer>(), false);

            Assert.That(PresetApply.SetRendererOn(_component, preset, green.GetComponent<Renderer>(), true), Is.True);

            Assert.That(preset.seeds, Is.EqualTo(seeds));
            Assert.That(preset.seedSlots, Is.EqualTo(seedSlots));
            Assert.That(preset.textures, Is.EqualTo(textures));
        }

        [Test]
        public void 最後の1つのメッシュは外せない()
        {
            var a = AddPlate("A");
            var preset = Apply(new[] { a });

            Assert.That(PresetApply.SetRendererOn(_component, preset, a.GetComponent<Renderer>(), false), Is.False);
            Assert.That(PresetCarriers.RangeRenderers(preset).Count, Is.EqualTo(1));
        }

        [Test]
        public void 同じ色にする組を外すと_元の枠に戻る()
        {
            var preset = Apply(new[] { AddPlate("Plate") });
            PresetJoins.Add(_component, preset, 1, 0);

            Assert.That(PresetJoins.Remove(_component, preset, 0), Is.True);

            Assert.That(preset.joins, Is.Empty);
            Assert.That(preset.seedSlots, Is.EqualTo(new[] { 0, 1 }));
        }

        [Test]
        public void 同じ所を移し直すと_組は増えずに置き換わる()
        {
            var preset = Apply(new[] { AddPlate("Plate") });
            PresetJoins.Add(_component, preset, 1, 0);

            PresetJoins.Add(_component, preset, 1, 0);

            Assert.That(preset.joins.Count, Is.EqualTo(1));
        }

        [Test]
        public void 同じ種どうしは_同じ色にする組にしない()
        {
            var preset = Apply(new[] { AddPlate("Plate") });

            Assert.That(PresetJoins.Add(_component, preset, 0, 0), Is.False);
            Assert.That(preset.joins, Is.Empty);
        }

        [Test]
        public void 同じプリセットを続けて当てると_色の当てはめが1つずつずれる()
        {
            var plate = AddPlate("Plate");
            Apply(new[] { plate });

            var second = Apply(new[] { plate });
            Assert.That(second.rotation, Is.EqualTo(1));
            Assert.That(second.slotColors, Is.EqualTo(new[] { Magenta, Yellow }), "それぞれプリセットの次の色");

            var third = Apply(new[] { plate });
            Assert.That(third.slotColors, Is.EqualTo(new[] { Yellow, Cyan }));

            var fourth = Apply(new[] { plate });
            Assert.That(fourth.slotColors, Is.EqualTo(new[] { Cyan, Magenta }), "一周したら最初に戻る");
        }

        [Test]
        public void 範囲を変えて当てるときに前の編集を渡すと_編集を増やさず新しい範囲に差し替える()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var first = Apply(new[] { a });

            var replaced = PresetApply.Apply(_component, new[] { a, b }, Colors, SetId, 0f, replaceId: first.id);

            Assert.That(_component.presetEdits, Is.EqualTo(new[] { replaced }));
            Assert.That(replaced.id, Is.EqualTo(first.id));
            Assert.That(replaced.targets, Is.EquivalentTo(new[] { a, b }));
        }

        [Test]
        public void 前の編集を渡さずに範囲を変えて当てると_別の編集として足す()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var first = Apply(new[] { a });

            var second = Apply(new[] { b });

            Assert.That(_component.presetEdits, Is.EqualTo(new[] { first, second }));
        }

        [Test]
        public void 前の編集を渡しても_新しい範囲と1つも重ならなければ_差し替えずに別の編集として足す()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var onA = Apply(new[] { a });

            var onB = PresetApply.Apply(_component, new[] { b }, Colors, SetId, 0f, replaceId: onA.id);

            Assert.That(_component.presetEdits, Is.EqualTo(new[] { onA, onB }));
            Assert.That(onA.targets, Is.EqualTo(new[] { a }), "前の編集はそのまま残る");
        }

        [Test]
        public void 前の編集の範囲の親や子を範囲に入れたときは_重なるので差し替える()
        {
            var parent = new GameObject("Parent");
            parent.transform.SetParent(_component.transform);
            var a = AddPlate("A");
            a.transform.SetParent(parent.transform);
            var first = Apply(new[] { a });

            var replaced = PresetApply.Apply(_component, new[] { parent }, Colors, SetId, 0f, replaceId: first.id);

            Assert.That(_component.presetEdits, Is.EqualTo(new[] { replaced }));
            Assert.That(replaced.id, Is.EqualTo(first.id));
        }

        [Test]
        public void 範囲を変えて差し替えるときは_当てはめ方をずらさない()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var first = Apply(new[] { a });

            var replaced = PresetApply.Apply(_component, new[] { a, b }, Colors, SetId, 0f, replaceId: first.id);

            Assert.That(replaced.rotation, Is.EqualTo(0));
        }

        [Test]
        public void 同じ範囲の編集があれば_渡した前の編集より同じ範囲の方を書き換える()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var onA = Apply(new[] { a });
            var onB = Apply(new[] { b });

            var result = PresetApply.Apply(_component, new[] { b }, Colors, SetId, 0f, replaceId: onA.id);

            Assert.That(result, Is.SameAs(onB));
            Assert.That(_component.presetEdits, Is.EqualTo(new[] { onA, onB }));
        }

        [Test]
        public void プリセットを選び直して当てると_ずれた当てはめ方は最初に戻る()
        {
            var plate = AddPlate("Plate");
            Apply(new[] { plate });
            var rotated = Apply(new[] { plate });
            var first = rotated.slotColors.ToList();
            Assume.That(rotated.rotation, Is.EqualTo(1));

            var reselected = PresetApply.Apply(_component, new[] { plate }, Colors, SetId, 0f, rotate: false);

            Assert.That(reselected.rotation, Is.EqualTo(0));
            Assert.That(reselected.slotColors, Is.Not.EqualTo(first));
            Assert.That(reselected.slotColors, Is.EqualTo(new[] { Cyan, Magenta }), "最初に当てたときと同じ");
        }

        [Test]
        public void パネルの色見本は_バーと同じくプリセットの並びをずれの分だけ回して出す()
        {
            var preset = new RecolorPresetEdit
            {
                sourceSetId = SetId,
                sourceColors = new List<Color> { Yellow, Cyan, Magenta },
                slotColors = new List<Color> { Magenta, Cyan },
                rotation = 1,
            };

            Assert.That(PresetApply.ShownColors(preset), Is.EqualTo(new[] { Cyan, Magenta, Yellow }));
        }

        [Test]
        public void プリセットの色を覚えていない編集は_パネルに枠の色を出す()
        {
            var preset = new RecolorPresetEdit { slotColors = new List<Color> { Magenta, Cyan } };

            Assert.That(PresetApply.ShownColors(preset), Is.EqualTo(new[] { Magenta, Cyan }));
        }

        [Test]
        public void 色見本の並びは_範囲の編集の当てはめ方のずれだけ回る()
        {
            var plate = AddPlate("Plate");
            Apply(new[] { plate });
            var preset = Apply(new[] { plate });

            Assert.That(PresetApply.ShownOrder(Colors, preset, SetId), Is.EqualTo(new[] { Cyan, Magenta, Yellow }));
            Assert.That(PresetApply.ShownOrder(Colors, preset, "set-b"), Is.EqualTo(Colors), "別のプリセットはそのまま");
            Assert.That(PresetApply.ShownOrder(Colors, null, SetId), Is.EqualTo(Colors), "範囲の編集が無ければそのまま");
        }

        [Test]
        public void 色見本の2色を入れ替えると_その2色だけが入れ替わる()
        {
            var plate = AddPlate("Plate");
            var preset = Apply(new[] { plate });

            Assert.That(PresetApply.SwapColors(_component, preset, 1, 2), Is.True);

            Assert.That(preset.slotColors, Is.EqualTo(new[] { Magenta, Cyan }));
            Assert.That(PresetApply.ShownOrder(Colors, preset, SetId), Is.EqualTo(new[] { Yellow, Magenta, Cyan }));
        }

        [Test]
        public void 使われていない色と入れ替えると_もう一方の色の場所は変わらない()
        {
            var preset = Apply(new[] { AddPlate("Plate") });

            PresetApply.SwapColors(_component, preset, 0, 1);

            Assert.That(preset.slotColors, Is.EqualTo(new[] { Yellow, Magenta }));
        }

        [Test]
        public void 入れ替えた2色は_ずらしても_分け直しても_メッシュを外して戻しても残る()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var preset = Apply(new[] { a, b });
            PresetApply.SwapColors(_component, preset, 1, 2);

            Apply(new[] { a, b });
            Assert.That(preset.rotation, Is.EqualTo(1));
            Assert.That(PresetApply.ShownColors(preset), Is.EqualTo(new[] { Magenta, Cyan, Yellow }));
            var before = preset.slotColors.ToList();

            PresetApply.Regroup(_component, preset, 1f);
            PresetApply.Regroup(_component, preset, 0f);
            PresetApply.SetRendererOn(_component, preset, b.GetComponent<Renderer>(), false);
            PresetApply.SetRendererOn(_component, preset, b.GetComponent<Renderer>(), true);

            Assert.That(preset.slotColors, Is.EqualTo(before));
        }

        [Test]
        public void 適用先を外して別の配色と同じ適用先になっても_入れ替えた2色は残る()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var preset = Apply(new[] { a, b });
            PresetApply.SwapColors(_component, preset, 1, 2);
            var shown = PresetApply.ShownColors(preset);
            PresetApply.Apply(_component, new[] { a }, Colors, "other", 0f, rotate: false);

            Assert.That(PresetApply.SetRange(_component, preset.id, new[] { a }), Is.True);

            Assert.That(PresetApply.ShownColors(PresetApply.FindForRange(_component, new[] { a })), Is.EqualTo(shown));
        }

        [Test]
        public void 配色を選び直すと_入れ替えた2色は元に戻る()
        {
            var plate = AddPlate("Plate");
            PresetApply.SwapColors(_component, Apply(new[] { plate }), 1, 2);

            var reselected = PresetApply.Apply(_component, new[] { plate }, Colors, SetId, 0f, rotate: false);

            Assert.That(reselected.slotColors, Is.EqualTo(new[] { Cyan, Magenta }));
        }

        [Test]
        public void 同じidでも色が変わったプリセットは_ずらさずに当て直す()
        {
            var plate = AddPlate("Plate");
            Apply(new[] { plate });
            Apply(new[] { plate });

            var changed = Apply(new[] { plate }, SetId, new[] { Magenta, Cyan });

            Assert.That(changed.rotation, Is.EqualTo(0));
            Assert.That(changed.slotColors, Is.EqualTo(new[] { Cyan, Magenta }));
        }

        [Test]
        public void 別の範囲に当てると_編集が増え_名前は先頭の名前と残りの数になる()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var c = AddPlate("C");
            Apply(new[] { a });

            var both = Apply(new[] { b, c });

            Assert.That(_component.presetEdits.Count, Is.EqualTo(2));
            Assert.That(both.name, Is.EqualTo("B +1"));
            Assert.That(both.rotation, Is.EqualTo(0), "別の範囲の編集のずれは引き継がない");
        }

        [Test]
        public void 並びが違っても同じ物の範囲なら_同じ範囲として書き換える()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var first = Apply(new[] { a, b });

            var second = Apply(new[] { b, a });

            Assert.That(second, Is.SameAs(first));
            Assert.That(_component.presetEdits.Count, Is.EqualTo(1));
        }

        [Test]
        public void Rendererの無い範囲には当てられず_何も変えない()
        {
            var empty = Track(new GameObject("Empty"));

            Assert.That(PresetApply.CanApply(null, new[] { empty }), Is.False);
            Assert.That(Apply(new[] { empty }), Is.Null);
            Assert.That(_component.presetEdits, Is.Empty);
        }

        [Test]
        public void メインテクスチャのあるRendererの範囲は当てられる()
        {
            Assert.That(PresetApply.CanApply(null, new[] { AddPlate("Plate") }), Is.True);
            Assert.That(PresetApply.CanApply(null, new GameObject[0]), Is.False);
            Assert.That(PresetApply.CanApply(null, null), Is.False);
        }

        [Test]
        public void プリセットの色が空なら_何も変えない()
        {
            Assert.That(Apply(new[] { AddPlate("Plate") }, SetId, new Color[0]), Is.Null);
            Assert.That(_component.presetEdits, Is.Empty);
        }

        [Test]
        public void 当てたのは_取り消し1回で当てる前に戻る()
        {
            var plate = AddPlate("Plate");
            Undo.IncrementCurrentGroup();

            Apply(new[] { plate });
            Assert.That(_component.presetEdits.Count, Is.EqualTo(1), "前提");
            Undo.PerformUndo();

            Assert.That(_component.presetEdits, Is.Empty);
        }

        [Test]
        public void 前の配色と一部重なる物に別の配色を当てると_前の配色ではそのメッシュだけOFFになる()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var first = Apply(new[] { a, b });

            var second = Apply(new[] { a });

            Assert.That(_component.presetEdits, Is.EqualTo(new[] { first, second }));
            Assert.That(PresetApply.IsRendererOn(first, a.GetComponent<Renderer>()), Is.False, "重なったメッシュは後の配色に任せる");
            Assert.That(PresetApply.IsRendererOn(first, b.GetComponent<Renderer>()), Is.True);
            Assert.That(PresetApply.IsRendererOn(second, a.GetComponent<Renderer>()), Is.True);
        }

        [Test]
        public void 親に当てた配色の子に別の配色を当てると_親の配色ではその子のメッシュだけOFFになる()
        {
            var parent = new GameObject("Parent");
            parent.transform.SetParent(_root.transform, false);
            var a = AddPlate("A");
            var b = AddPlate("B");
            a.transform.SetParent(parent.transform, false);
            b.transform.SetParent(parent.transform, false);
            var onParent = Apply(new[] { parent });

            Apply(new[] { a });

            Assert.That(PresetApply.IsRendererOn(onParent, a.GetComponent<Renderer>()), Is.False);
            Assert.That(PresetApply.IsRendererOn(onParent, b.GetComponent<Renderer>()), Is.True);
        }

        [Test]
        public void 前の配色のメッシュが全部重なると_前の配色の編集は消える()
        {
            var parent = new GameObject("Parent");
            parent.transform.SetParent(_root.transform, false);
            var a = AddPlate("A");
            a.transform.SetParent(parent.transform, false);
            Apply(new[] { a });

            var onParent = Apply(new[] { parent });

            Assert.That(_component.presetEdits, Is.EqualTo(new[] { onParent }));
        }

        [Test]
        public void 重ならない物に別の配色を当てても_前の配色のメッシュはOFFにならない()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var first = Apply(new[] { a });

            Apply(new[] { b });

            Assert.That(PresetApply.IsRendererOn(first, a.GetComponent<Renderer>()), Is.True);
            Assert.That(first.offRenderers ?? new List<Renderer>(), Is.Empty);
        }

        [Test]
        public void 重ねて当てたのを取り消すと_前の配色のメッシュも1回でONに戻る()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var firstId = Apply(new[] { a, b }).id;
            Undo.IncrementCurrentGroup();

            Apply(new[] { a });
            Undo.PerformUndo();

            Assert.That(_component.presetEdits.Count, Is.EqualTo(1));
            Assert.That(_component.presetEdits[0].id, Is.EqualTo(firstId));
            Assert.That(PresetApply.IsRendererOn(_component.presetEdits[0], a.GetComponent<Renderer>()), Is.True);
        }

        [Test]
        public void 前の配色でOFFになったメッシュをONに戻すと_後の配色ではそのメッシュがOFFになる()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var c = AddPlate("C");
            var first = Apply(new[] { a, b });
            var second = Apply(new[] { a, c });

            Assert.That(PresetApply.SetRendererOn(_component, first, a.GetComponent<Renderer>(), true), Is.True);

            Assert.That(PresetApply.IsRendererOn(first, a.GetComponent<Renderer>()), Is.True);
            Assert.That(PresetApply.IsRendererOn(second, a.GetComponent<Renderer>()), Is.False, "最後に操作した方を優先する");
            Assert.That(PresetApply.IsRendererOn(second, c.GetComponent<Renderer>()), Is.True);
        }

        [Test]
        public void 当てたときに無効のメッシュは_チェックを外して色を読まない()
        {
            var shown = AddPlate("Shown");
            var hidden = AddPlate("Hidden");
            hidden.SetActive(false);

            var preset = Apply(new[] { shown, hidden });

            var renderer = hidden.GetComponent<Renderer>();
            Assert.That(preset.offRenderers, Is.EqualTo(new[] { renderer }));
            Assert.That(preset.excludedRenderers, Does.Contain(renderer));
        }

        [Test]
        public void 当てたときにRendererを切ってあるメッシュも_チェックを外す()
        {
            var shown = AddPlate("Shown");
            var hidden = AddPlate("Hidden");
            hidden.GetComponent<Renderer>().enabled = false;

            var preset = Apply(new[] { shown, hidden });

            Assert.That(preset.offRenderers, Is.EqualTo(new[] { hidden.GetComponent<Renderer>() }));
        }

        [Test]
        public void 当てたときに目のアイコンで隠したメッシュも_チェックを外す()
        {
            var shown = AddPlate("Shown");
            var hidden = AddPlate("Hidden");
            SceneVisibilityManager.instance.Hide(hidden, false);
            try
            {
                var preset = Apply(new[] { shown, hidden });

                Assert.That(preset.offRenderers, Is.EqualTo(new[] { hidden.GetComponent<Renderer>() }));
            }
            finally
            {
                SceneVisibilityManager.instance.Show(hidden, false);
            }
        }

        [Test]
        public void 適用先のメッシュが全部見えていないときは_全部に当てる()
        {
            var hidden = AddPlate("Hidden");
            hidden.SetActive(false);

            var preset = Apply(new[] { hidden });

            Assert.That(preset, Is.Not.Null);
            Assert.That(preset.offRenderers, Is.Empty);
        }

        [Test]
        public void 当て直しても_前から適用先にあるメッシュのチェックは見え方で変えない()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var first = Apply(new[] { a, b });
            b.SetActive(false);

            var again = Apply(new[] { a, b });

            Assert.That(again, Is.SameAs(first));
            Assert.That(again.offRenderers, Is.Empty);
        }

        [Test]
        public void 適用先に足した物のうち_見えていないメッシュだけチェックを外す()
        {
            var a = AddPlate("A");
            var b = AddPlate("B");
            var c = AddPlate("C");
            var first = Apply(new[] { a });
            c.SetActive(false);

            var widened = PresetApply.Apply(_component, new[] { a, b, c }, Colors, SetId, 0f, replaceId: first.id);

            Assert.That(widened, Is.SameAs(first));
            Assert.That(widened.offRenderers, Is.EqualTo(new[] { c.GetComponent<Renderer>() }));
        }

        [Test]
        public void プレビューで隠れている物は_有効でも見えていない() =>
            Assert.That(PresetVisibility.IsVisible(activeInHierarchy: true, enabled: true, hiddenInScene: false, shownInPreview: false), Is.False);

        [Test]
        public void プレビューで出ている物は_無効でも見えている() =>
            Assert.That(PresetVisibility.IsVisible(activeInHierarchy: false, enabled: false, hiddenInScene: false, shownInPreview: true), Is.True);

        [Test]
        public void 目のアイコンで隠した物は_プレビューで出ていても見えていない() =>
            Assert.That(PresetVisibility.IsVisible(activeInHierarchy: true, enabled: true, hiddenInScene: true, shownInPreview: true), Is.False);
    }
}
