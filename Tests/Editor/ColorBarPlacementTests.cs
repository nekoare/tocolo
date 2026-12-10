using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 色バーの、覚えた位置が無いときの置き場所（RecolorSceneTool.DefaultColorBarPosition）のテスト
    /// </summary>
    public class ColorBarPlacementTests
    {
        private static readonly Vector2 Bar = new Vector2(600f, 74f);

        [Test]
        public void 覚えた位置が無ければ左下に置く()
        {
            var pos = RecolorSceneTool.DefaultColorBarPosition(new Vector2(1500f, 800f), Bar, null);

            Assert.That(pos, Is.EqualTo(new Vector2(12f, 714f)));
        }

        [Test]
        public void 操作の小窓と重なるなら_そのすぐ上に置く()
        {
            var pos = RecolorSceneTool.DefaultColorBarPosition(new Vector2(700f, 800f), Bar, new Rect(440f, 680f, 248f, 108f));

            Assert.That(pos, Is.EqualTo(new Vector2(12f, 600f)));
        }

        [Test]
        public void 操作の小窓と重ならなければ_下端のまま()
        {
            var pos = RecolorSceneTool.DefaultColorBarPosition(new Vector2(1500f, 800f), Bar, new Rect(1240f, 680f, 248f, 108f));

            Assert.That(pos, Is.EqualTo(new Vector2(12f, 714f)));
        }

        [Test]
        public void Sceneが低くてもツールバーより上へは行かない()
        {
            var pos = RecolorSceneTool.DefaultColorBarPosition(new Vector2(700f, 150f), Bar, new Rect(440f, 60f, 248f, 80f));

            Assert.That(pos.y, Is.EqualTo(ToolPanelOverlay.TopMargin));
        }

        // 以下は置き直しと「ユーザーが動かした」の判定（RecolorSceneTool.StepColorBar）

        private static readonly Vector2 View = new Vector2(900f, 800f);
        private static readonly Rect Hint = new Rect(600f, 680f, 288f, 108f);

        private static RecolorSceneTool.ColorBarPlacement Placed(Vector2 applied) =>
            new RecolorSceneTool.ColorBarPlacement { placed = true, applied = applied, viewSize = View };

        [Test]
        public void 色見本が増えて操作の小窓に届いたら_そのすぐ上へ置き直す()
        {
            // 幅 300 のときは左下（12, 714）で「操作」に届かない。幅 600 になると届く
            var state = Placed(new Vector2(12f, 714f));

            var step = RecolorSceneTool.StepColorBar(state, new Vector2(12f, 714f), null, View, new Vector2(600f, 74f), Hint, null);

            Assert.That(step.place, Is.True);
            Assert.That(step.target, Is.EqualTo(new Vector2(12f, 600f)));
            Assert.That(step.save, Is.False);
        }

        [Test]
        public void はみ出しを寄せ直した位置は_ユーザーが動かした位置として覚えない()
        {
            var saved = new Vector2(500f, 714f);
            var state = Placed(saved);
            // 幅が 600 に増え、拡大縮小の部品が右のはみ出しを寄せた
            var kept = new Vector2(292f, 714f);

            var step = RecolorSceneTool.StepColorBar(state, kept, kept, View, new Vector2(600f, 74f), null, saved);

            Assert.That(step.save, Is.False);
            Assert.That(step.target, Is.EqualTo(new Vector2(288f, 714f)));
        }

        [Test]
        public void ユーザーが動かした位置は覚える()
        {
            var state = Placed(new Vector2(12f, 714f));
            var moved = new Vector2(200f, 300f);

            var step = RecolorSceneTool.StepColorBar(state, moved, null, View, new Vector2(300f, 74f), Hint, null);

            Assert.That(step.save, Is.True);
            Assert.That(step.target, Is.EqualTo(moved));
            Assert.That(step.place, Is.False);
        }

        [Test]
        public void Sceneの大きさが変わった直後の位置のずれは覚えず_置き直す()
        {
            var state = Placed(new Vector2(12f, 714f));
            var lower = new Vector2(900f, 600f);

            var step = RecolorSceneTool.StepColorBar(state, new Vector2(12f, 714f), null, lower, new Vector2(300f, 74f), null, null);

            Assert.That(step.save, Is.False);
            Assert.That(step.place, Is.True);
            Assert.That(step.target, Is.EqualTo(new Vector2(12f, 514f)));
        }

        [Test]
        public void まだ置いていないときは_今の位置を覚えずに置く()
        {
            var state = default(RecolorSceneTool.ColorBarPlacement);

            var step = RecolorSceneTool.StepColorBar(state, new Vector2(333f, 333f), null, View, new Vector2(300f, 74f), null, null);

            Assert.That(step.save, Is.False);
            Assert.That(step.place, Is.True);
            Assert.That(step.target, Is.EqualTo(new Vector2(12f, 714f)));
        }

        [Test]
        public void 覚えた位置をSceneに収めるために詰めても_覚え直さない()
        {
            var saved = new Vector2(800f, 700f);
            var clamped = new Vector2(588f, 700f);
            var state = Placed(clamped);

            var step = RecolorSceneTool.StepColorBar(state, clamped, null, View, new Vector2(300f, 74f), null, saved);

            Assert.That(step.save, Is.False);
            Assert.That(step.place, Is.False);
            Assert.That(step.target, Is.EqualTo(clamped));
        }
    }
}
