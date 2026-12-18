using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.Pipeline;
using Nekoare.ClickRecolor.Editor.Preset;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>プリセットの編集の運び役（テクスチャごとの保存しない RecolorEdit）と、その畳み込みのテスト</summary>
    public class PresetCarriersTests
    {
        private readonly List<Object> _cleanup = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T obj) where T : Object
        {
            _cleanup.Add(obj);
            return obj;
        }

        private Texture2D NewTexture() => Track(new Texture2D(4, 4));

        private (ClickRecolor component, RecolorPresetEdit preset) MakeComponent(params Texture2D[] textures)
        {
            var component = Track(new GameObject("Root")).AddComponent<ClickRecolor>();
            var preset = RecolorPresetEdit.CreateNew();
            preset.name = "髪";
            preset.textures.AddRange(textures);
            preset.seeds.Add(new Vector3(0.5f, 0.1f, 0f));
            preset.seedSlots.Add(0);
            preset.slotColors.Add(Color.red);
            component.presetEdits.Add(preset);
            return (component, preset);
        }

        [Test]
        public void 運び役はテクスチャごとに1つで_プリセットの印と元テクスチャを持つ()
        {
            var a = NewTexture();
            var b = NewTexture();
            var (component, preset) = MakeComponent(a, b);

            var carriers = PresetCarriers.CarriersOf(component);

            Assert.That(carriers.Count, Is.EqualTo(2));
            Assert.That(carriers[0].sourceTexture, Is.SameAs(a));
            Assert.That(carriers[1].sourceTexture, Is.SameAs(b));
            foreach (var carrier in carriers)
            {
                Assert.That(carrier.preset, Is.SameAs(preset));
                Assert.That(carrier.hasTarget, Is.True);
                Assert.That(carrier.id, Is.EqualTo(preset.id + "@" + carrier.sourceTexture.GetInstanceID()));
            }
        }

        [Test]
        public void 色合わせのお手本の色には_配色が先_普通の編集が後で入る()
        {
            var texture = NewTexture();
            var (component, _) = MakeComponent(texture, NewTexture());
            var edit = new RecolorEdit { id = "edit", sourceTexture = texture, hasTarget = true };
            component.edits.Add(edit);

            var edits = MatchReference.ReferenceEdits(component.transform, texture, out var owners);

            Assert.That(edits, Is.EqualTo(new[] { PresetCarriers.CarriersOf(component)[0], edit }));
            Assert.That(owners, Is.EqualTo(new[] { component, component }));
        }

        [Test]
        public void 色合わせのお手本の色には_無効にした配色は入らない()
        {
            var texture = NewTexture();
            var (component, preset) = MakeComponent(texture);
            preset.enabled = false;

            Assert.That(MatchReference.ReferenceEdits(component.transform, texture, out _), Is.Empty);
        }

        [Test]
        public void 同じプリセットとテクスチャには同じ運び役を返し_有効と名前は今の値に合わせる()
        {
            var a = NewTexture();
            var (component, preset) = MakeComponent(a);
            var first = PresetCarriers.CarriersOf(component)[0];

            preset.enabled = false;
            preset.name = "前髪";
            preset.slotColors[0] = Color.blue;
            var second = PresetCarriers.CarriersOf(component)[0];

            Assert.That(second, Is.SameAs(first));
            Assert.That(second.enabled, Is.False);
            Assert.That(second.name, Is.EqualTo("前髪"));
            Assert.That(second.targetColor, Is.EqualTo(Color.blue));
        }

        [Test]
        public void 消えたテクスチャと重複したテクスチャは飛ばす()
        {
            var a = NewTexture();
            var gone = NewTexture();
            var (component, _) = MakeComponent(a, gone, a, null);
            Object.DestroyImmediate(gone);

            var carriers = PresetCarriers.CarriersOf(component);

            Assert.That(carriers.Count, Is.EqualTo(1));
            Assert.That(carriers[0].sourceTexture, Is.SameAs(a));
        }

        [Test]
        public void 編集の並びは運び役が先で_普通の編集が後()
        {
            var (component, _) = MakeComponent(NewTexture());
            var edit = RecolorEdit.CreateNew();
            component.edits.Add(edit);

            var edits = PresetCarriers.EditsOf(component).ToList();

            Assert.That(edits.Count, Is.EqualTo(2));
            Assert.That(edits[0].preset, Is.Not.Null);
            Assert.That(edits[1], Is.SameAs(edit));
        }

        [Test]
        public void 普通の編集の一覧がnullでも_運び役は並ぶ()
        {
            var (component, _) = MakeComponent(NewTexture());
            component.edits = null;

            Assert.That(PresetCarriers.EditsOf(component).Count(), Is.EqualTo(1));
        }

        [Test]
        public void 枠の色の設定は枠の色を目標にし_ほかは既定値()
        {
            var (component, preset) = MakeComponent(NewTexture());
            preset.slotColors.Add(Color.green);
            var carrier = PresetCarriers.CarriersOf(component)[0];

            var slotEdit = PresetCarriers.SlotEdit(carrier, 1);

            var defaults = new RecolorEdit();
            Assert.That(slotEdit.targetColor, Is.EqualTo(Color.green));
            Assert.That(slotEdit.hasTarget, Is.True);
            Assert.That(slotEdit.darkEndRatio, Is.EqualTo(defaults.darkEndRatio));
            Assert.That(slotEdit.strength, Is.EqualTo(defaults.strength));
            Assert.That(slotEdit.gradientEnabled, Is.False);
            Assert.That(PresetCarriers.SlotEdit(carrier, 2), Is.Null, "色の無い枠");
            Assert.That(PresetCarriers.SlotEdit(carrier, -1), Is.Null);
        }

        [Test]
        public void 範囲のRendererは子と無効な物も含み_重複しない()
        {
            var parent = Track(new GameObject("Parent"));
            var parentRenderer = parent.AddComponent<MeshRenderer>();
            var child = new GameObject("Child");
            child.transform.SetParent(parent.transform, false);
            var childRenderer = child.AddComponent<SkinnedMeshRenderer>();
            child.SetActive(false);
            var preset = RecolorPresetEdit.CreateNew();
            preset.targets.Add(parent);
            preset.targets.Add(child);
            preset.targets.Add(null);

            var renderers = PresetCarriers.RangeRenderers(preset);

            Assert.That(renderers, Is.EquivalentTo(new Renderer[] { parentRenderer, childRenderer }));
        }

        [Test]
        public void 境目のぼかしで_全部の畳み込みは変わり形の畳み込みは変わらない()
        {
            var preset = RecolorPresetEdit.CreateNew();
            preset.seeds.Add(new Vector3(0.5f, 0.1f, 0f));
            preset.seedSlots.Add(0);
            preset.slotColors.Add(Color.red);
            int shape = PresetCarriers.ShapeHash(17, preset);
            int all = PresetCarriers.AllHash(17, preset);

            preset.boundaryBlur = 0.08f;

            Assert.That(PresetCarriers.ShapeHash(17, preset), Is.EqualTo(shape));
            Assert.That(PresetCarriers.AllHash(17, preset), Is.Not.EqualTo(all));
        }

        [Test]
        public void 形の畳み込みは色で変わらず_全部の畳み込みは色と有効で変わる()
        {
            var preset = RecolorPresetEdit.CreateNew();
            preset.seeds.Add(new Vector3(0.5f, 0.1f, 0f));
            preset.seedSlots.Add(0);
            preset.slotColors.Add(Color.red);
            int shape = PresetCarriers.ShapeHash(17, preset);
            int all = PresetCarriers.AllHash(17, preset);

            preset.slotColors[0] = Color.blue;
            Assert.That(PresetCarriers.ShapeHash(17, preset), Is.EqualTo(shape));
            int recolored = PresetCarriers.AllHash(17, preset);
            Assert.That(recolored, Is.Not.EqualTo(all));

            preset.enabled = false;
            Assert.That(PresetCarriers.AllHash(17, preset), Is.Not.EqualTo(recolored));

            preset.seedSlots[0] = 1;
            Assert.That(PresetCarriers.ShapeHash(17, preset), Is.Not.EqualTo(shape));
        }

        [Test]
        public void 運び役の編集ハッシュは_枠の色で見た目だけが変わる()
        {
            var (component, preset) = MakeComponent(NewTexture());
            var carrier = PresetCarriers.CarriersOf(component)[0];
            int shape = EditHash.Shape(17, carrier);
            int all = EditHash.All(17, carrier);

            preset.slotColors[0] = Color.green;
            Assert.That(EditHash.Shape(17, carrier), Is.EqualTo(shape));
            Assert.That(EditHash.All(17, carrier), Is.Not.EqualTo(all));

            preset.seeds[0] = new Vector3(0.6f, 0f, 0f);
            Assert.That(EditHash.Shape(17, carrier), Is.Not.EqualTo(shape));
        }

        [Test]
        public void 運び役は種のRendererが無い扱いにならない()
        {
            var (component, _) = MakeComponent(NewTexture());
            var carrier = PresetCarriers.CarriersOf(component)[0];

            Assert.That(carrier.seedRenderer, Is.Null);
            Assert.That(RecolorPipeline.NeedsSeedRenderer(carrier), Is.False);
            Assert.That(RecolorPipeline.IsSeedMissing(carrier), Is.False);
        }
    }
}
