using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;
using Nekoare.ClickRecolor.Editor.Pipeline;

namespace Nekoare.ClickRecolor.Tests
{
    public class ToolSessionTests
    {
        private GameObject _go;

        [SetUp] public void SetUp() { ToolSession.Clear(); }
        [TearDown] public void TearDown() { ToolSession.Clear(); if (_go != null) Object.DestroyImmediate(_go); }

        [Test]
        public void 普通の編集を選ぶと_色バーの適用先は空に戻る()
        {
            _go = new GameObject("target");
            ToolSession.PresetTargets.Add(_go);
            ToolSession.PresetEditId = "preset";

            ToolSession.CurrentEditId = "normal";

            Assert.That(ToolSession.PresetTargets, Is.Empty);
            Assert.That(ToolSession.PresetEditId, Is.Null);
        }

        [Test]
        public void 普通の編集の選択を外しても_色バーの適用先は残る()
        {
            _go = new GameObject("target");
            ToolSession.PresetTargets.Add(_go);
            ToolSession.PresetEditId = "preset";

            ToolSession.CurrentEditId = null;

            Assert.That(ToolSession.PresetTargets, Is.EqualTo(new[] { _go }));
            Assert.That(ToolSession.PresetEditId, Is.EqualTo("preset"));
        }

        [Test]
        public void SetActiveRoot_は_TryGetActiveRoot_で取り出せる()
        {
            _go = new GameObject("avatar");

            ToolSession.SetActiveRoot(_go);

            Assert.That(ToolSession.TryGetActiveRoot(out var found), Is.True);
            Assert.That(found, Is.SameAs(_go));
        }

        [Test]
        public void SetActiveRoot_は_ClickRecolor_を付けない()
        {
            _go = new GameObject("avatar");

            ToolSession.SetActiveRoot(_go);

            Assert.That(_go.GetComponent<ClickRecolor>(), Is.Null);
        }

        [Test]
        public void SetActiveRoot_null_で解除される()
        {
            _go = new GameObject("avatar");
            ToolSession.SetActiveRoot(_go);

            ToolSession.SetActiveRoot(null);

            Assert.That(ToolSession.TryGetActiveRoot(out var found), Is.False);
            Assert.That(found, Is.Null);
        }

        [Test]
        public void 対象が破棄されたら_false()
        {
            _go = new GameObject("avatar");
            ToolSession.SetActiveRoot(_go);

            Object.DestroyImmediate(_go); _go = null;

            Assert.That(ToolSession.TryGetActiveRoot(out _), Is.False);
        }

        [Test]
        public void 既定のプリセットは島で_Mode_も島()
        {
            Assert.That(ToolSession.Preset, Is.EqualTo(RangePreset.Island));
            Assert.That(ToolSession.Mode, Is.EqualTo(SelectionMode.Island));

            ToolSession.Preset = RangePreset.SimilarColor;

            Assert.That(ToolSession.Mode, Is.EqualTo(SelectionMode.Color));
        }

        [Test]
        public void 箱の既定は片方だけONならその箱_両方ONなら画像の箱だけ()
        {
            var gradientOnly = new RecolorEdit { id = "g", gradientEnabled = true };
            var decalOnly = new RecolorEdit { id = "d", decalEnabled = true };
            var both = new RecolorEdit { id = "b", gradientEnabled = true, decalEnabled = true };
            var none = new RecolorEdit { id = "n" };

            Assert.That(ToolSession.ShowsGradientBox(gradientOnly), Is.True);
            Assert.That(ToolSession.ShowsDecalBox(decalOnly), Is.True);
            Assert.That(ToolSession.ShowsGradientBox(both), Is.False, "ギズモが重ならないよう画像の箱だけ");
            Assert.That(ToolSession.ShowsDecalBox(both), Is.True);
            Assert.That(ToolSession.ShowsGradientBox(none), Is.False);
            Assert.That(ToolSession.ShowsDecalBox(none), Is.False);
            Assert.That(ToolSession.ShowsGradientBox(null), Is.False);
        }

        [Test]
        public void 選んだ箱だけ出す_両方も両方なしも選べる()
        {
            var edit = new RecolorEdit { id = "b", gradientEnabled = true, decalEnabled = true };

            ToolSession.ChooseBoxes(edit, selection: false, gradient: true, decal: true);
            Assert.That(ToolSession.ShowsGradientBox(edit), Is.True);
            Assert.That(ToolSession.ShowsDecalBox(edit), Is.True);

            ToolSession.ChooseBoxes(edit, selection: false, gradient: false, decal: false);
            Assert.That(ToolSession.ShowsGradientBox(edit), Is.False);
            Assert.That(ToolSession.ShowsDecalBox(edit), Is.False);
        }

        [Test]
        public void 箱の選択は選んだ編集だけに効く()
        {
            var chosen = new RecolorEdit { id = "a", gradientEnabled = true, decalEnabled = true };
            var other = new RecolorEdit { id = "b", gradientEnabled = true, decalEnabled = true };

            ToolSession.ChooseBoxes(chosen, selection: false, gradient: true, decal: false);

            Assert.That(ToolSession.ShowsDecalBox(chosen), Is.False);
            Assert.That(ToolSession.ShowsGradientBox(other), Is.False, "別の編集は既定");
            Assert.That(ToolSession.ShowsDecalBox(other), Is.True);
        }

        [Test]
        public void 箱の中の箱は既定でグラデーションも画像もOFFのときだけ出す()
        {
            var boxOnly = new RecolorEdit { id = "s", mode = SelectionMode.Box };
            var boxAndGradient = new RecolorEdit { id = "sg", mode = SelectionMode.Box, gradientEnabled = true };
            var wholeTexture = new RecolorEdit { id = "w", mode = SelectionMode.Box, wholeTexture = true };
            var island = new RecolorEdit { id = "i", mode = SelectionMode.Island };

            Assert.That(ToolSession.ShowsSelectionBox(boxOnly), Is.True);
            Assert.That(ToolSession.ShowsSelectionBox(boxAndGradient), Is.False, "ギズモが重ならないようグラデーションの箱だけ");
            Assert.That(ToolSession.ShowsGradientBox(boxAndGradient), Is.True);
            Assert.That(ToolSession.HasSelectionBox(wholeTexture), Is.False, "テクスチャ全体に広げている間は箱を使わない");
            Assert.That(ToolSession.ShowsSelectionBox(wholeTexture), Is.False);
            Assert.That(ToolSession.HasSelectionBox(island), Is.False);

            ToolSession.ChooseBoxes(boxAndGradient, selection: true, gradient: true, decal: false);
            Assert.That(ToolSession.ShowsSelectionBox(boxAndGradient), Is.True, "小窓で選べば一緒に出せる");
            Assert.That(ToolSession.ShowsGradientBox(boxAndGradient), Is.True);
        }

        [Test]
        public void 箱の中から別のモードに変えたら箱の選択は既定に戻る()
        {
            var edit = new RecolorEdit { id = "a", mode = SelectionMode.Box, gradientEnabled = true };
            ToolSession.ChooseBoxes(edit, selection: true, gradient: false, decal: false);

            edit.mode = SelectionMode.Island;

            Assert.That(ToolSession.ShowsGradientBox(edit), Is.True, "残ったグラデーションの箱は隠したままにしない");
        }

        [Test]
        public void ONOFFが選んだときと変わったら箱の選択は既定に戻る()
        {
            // グラデーションだけ ON → 画像も ON にした（画像の箱だけ）→ Undo で画像が OFF に戻った
            var edit = new RecolorEdit { id = "a", gradientEnabled = true, decalEnabled = true };
            ToolSession.ChooseBoxes(edit, selection: false, gradient: false, decal: true);

            edit.decalEnabled = false;

            Assert.That(ToolSession.ShowsGradientBox(edit), Is.True, "残ったグラデーションの箱は隠したままにしない");

            // Redo で戻れば選択も戻る
            edit.decalEnabled = true;
            Assert.That(ToolSession.ShowsGradientBox(edit), Is.False);
            Assert.That(ToolSession.ShowsDecalBox(edit), Is.True);
        }

        [Test]
        public void 範囲の外へ出た印はそのドラッグの間だけ立ち_同じドラッグの呼び直しでは消えない()
        {
            var edit = RecolorEdit.CreateNew();
            BoxDragState.RequestDecalFullCopy();
            Assert.That(BoxDragState.DecalNeedsFullCopy, Is.False, "ドラッグしていなければ立たない");

            BoxDragState.BeginDecal(edit, overlay: true);
            BoxDragState.RequestDecalFullCopy();
            BoxDragState.BeginDecal(edit, overlay: true);
            Assert.That(BoxDragState.DecalNeedsFullCopy, Is.True, "同じドラッグの呼び直しでは消えない");

            BoxDragState.EndDecal();
            Assert.That(BoxDragState.DecalNeedsFullCopy, Is.False);
            BoxDragState.BeginDecal(edit, overlay: true);
            Assert.That(BoxDragState.DecalNeedsFullCopy, Is.False, "次のドラッグは立っていない状態で始まる");
        }

        [Test]
        public void 重ね貼りのドラッグ中は箱を動かしても置き方のハッシュは変わらず_範囲の外へ出た印で変わる()
        {
            var edit = RecolorEdit.CreateNew();
            edit.decalEnabled = true;
            BoxDragState.BeginDecal(edit, overlay: true);
            int before = EditHash.Placement(17, edit);

            edit.decalBoxPosition += Vector3.right;
            Assert.That(EditHash.Placement(17, edit), Is.EqualTo(before));

            BoxDragState.RequestDecalFullCopy();
            Assert.That(EditHash.Placement(17, edit), Is.Not.EqualTo(before));
        }

        [Test]
        public void なぞって調整の道具とスポイトは同時に持たない()
        {
            ToolSession.Brush = BrushMode.Add;
            ToolSession.EyedropperActive = true;
            Assert.That(ToolSession.Brush, Is.EqualTo(BrushMode.None), "スポイトを持ったら道具を置く");

            ToolSession.Brush = BrushMode.Remove;
            Assert.That(ToolSession.EyedropperActive, Is.False, "道具を持ったらスポイトをやめる");
        }

        private static Event EscapeKeyDown() => new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape };

        [Test]
        public void スポイトは_Escでやめられる()
        {
            ToolSession.EyedropperActive = true;
            var e = EscapeKeyDown();

            bool dropped = ToolSession.DropPickToolsOnEscape(e);

            Assert.That(dropped, Is.True);
            Assert.That(ToolSession.EyedropperActive, Is.False);
            Assert.That(e.type, Is.EqualTo(EventType.Used), "ツールの終了に使われないよう、Esc はここで使い切る");
        }

        [Test]
        public void 持っている物が無ければ_Escを使わない()
        {
            var e = EscapeKeyDown();

            Assert.That(ToolSession.DropPickToolsOnEscape(e), Is.False);
            Assert.That(e.type, Is.EqualTo(EventType.KeyDown));
        }

    }
}
