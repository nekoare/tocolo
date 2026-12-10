using Nekoare.ClickRecolor.Editor.Inspector;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>編集一覧の件数と［すべて削除］に、プリセットの編集も入ること</summary>
    public class EditListPresetTests
    {
        private GameObject _root;
        private ClickRecolor _component;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Avatar");
            _component = _root.AddComponent<ClickRecolor>();
            Undo.IncrementCurrentGroup();
        }

        [TearDown]
        public void TearDown()
        {
            Undo.ClearUndo(_component);
            Object.DestroyImmediate(_root);
        }

        private RecolorEdit AddDecidedEdit()
        {
            var edit = RecolorEdit.CreateNew();
            edit.hasTarget = true;
            _component.edits.Add(edit);
            return edit;
        }

        private RecolorPresetEdit AddPreset(bool enabled = true)
        {
            var preset = RecolorPresetEdit.CreateNew();
            preset.enabled = enabled;
            _component.presetEdits.Add(preset);
            return preset;
        }

        [Test]
        public void 件数はプリセットの編集を有効無効を問わず1行1件と数える()
        {
            AddPreset(enabled: true);
            AddPreset(enabled: false);
            _component.presetEdits.Add(null);

            Assert.That(EditListOverlay.CountDecided(_component), Is.EqualTo(2));
        }

        [Test]
        public void 件数は普通の編集とプリセットの編集を合わせて数える()
        {
            AddDecidedEdit();
            AddPreset();

            Assert.That(EditListOverlay.CountDecided(_component), Is.EqualTo(2));
        }

        [Test]
        public void プリセットの編集しか無いときは一覧が空という案内を出さない()
        {
            AddPreset();

            Assert.That(ClickRecolorEditor.ShowsEmptyNotice(_component), Is.False);
        }

        [Test]
        public void 編集が何も無ければ一覧が空という案内を出す()
        {
            _component.presetEdits.Add(null);

            Assert.That(ClickRecolorEditor.ShowsEmptyNotice(_component), Is.True);
        }

        [Test]
        public void プリセットの編集しか無くてもすべて削除を押せる()
        {
            AddPreset();

            Assert.That(ClickRecolorEditor.CanDeleteAll(_component), Is.True);
        }

        [Test]
        public void 決まりの名前の編集はクリックしたパーツの名前で出す()
        {
            var edit = AddDecidedEdit();
            edit.name = "編集3";
            var part = new GameObject("Hair", typeof(MeshRenderer));
            part.transform.SetParent(_root.transform);
            edit.seedRenderer = part.GetComponent<MeshRenderer>();

            Assert.That(EditRowInfo.DisplayName(edit), Is.EqualTo("Hair"));
        }

        [Test]
        public void 自分で付けた名前はパーツの名前より優先して出す()
        {
            var edit = AddDecidedEdit();
            edit.name = "前髪の先";
            var part = new GameObject("Hair", typeof(MeshRenderer));
            part.transform.SetParent(_root.transform);
            edit.seedRenderer = part.GetComponent<MeshRenderer>();

            Assert.That(EditRowInfo.DisplayName(edit), Is.EqualTo("前髪の先"));
        }

        [Test]
        public void パーツが見つからない編集は保存している名前を出す()
        {
            var edit = AddDecidedEdit();
            edit.name = "編集3";

            Assert.That(EditRowInfo.DisplayName(edit), Is.EqualTo("編集3"));
        }

        [Test]
        public void プリセットの編集は適用先の先頭の名前とほかの数で出す()
        {
            var preset = AddPreset();
            preset.name = "old";
            foreach (var n in new[] { "Hair", "Body", "Cloth" })
            {
                var go = new GameObject(n);
                go.transform.SetParent(_root.transform);
                preset.targets.Add(go);
            }

            string shown = EditRowInfo.PresetName(preset);

            Assert.That(shown, Does.StartWith("Hair"));
            Assert.That(shown, Does.Contain("2"));
            Assert.That(shown, Does.Not.Contain("old"));
        }

        [Test]
        public void 適用先が1つのプリセットの編集はその名前だけを出す()
        {
            var preset = AddPreset();
            var go = new GameObject("Hair");
            go.transform.SetParent(_root.transform);
            preset.targets.Add(go);

            Assert.That(EditRowInfo.PresetName(preset), Is.EqualTo("Hair"));
        }

        [Test]
        public void 編集が何も無ければすべて削除は押せない()
        {
            Assert.That(ClickRecolorEditor.CanDeleteAll(_component), Is.False);
        }

        [Test]
        public void すべて削除は普通の編集とプリセットの編集を両方消し_取り消し1回で両方戻る()
        {
            var edit = AddDecidedEdit();
            var preset = AddPreset();
            Undo.IncrementCurrentGroup();

            ClickRecolorEditor.DeleteAll(_component);

            Assert.That(_component.edits, Is.Empty);
            Assert.That(_component.presetEdits, Is.Empty);

            Undo.PerformUndo();
            Assert.That(_component.edits.Count, Is.EqualTo(1));
            Assert.That(_component.edits[0].id, Is.EqualTo(edit.id));
            Assert.That(_component.presetEdits.Count, Is.EqualTo(1));
            Assert.That(_component.presetEdits[0].id, Is.EqualTo(preset.id));
        }
    }
}
