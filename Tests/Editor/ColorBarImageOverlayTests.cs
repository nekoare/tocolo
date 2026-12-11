using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>色バーの上に出す小窓「画像」の置き場所のテスト（位置と大きさは Scene ビューの中の px）</summary>
    public class ColorBarImageOverlayTests
    {
        private static readonly Vector2 View = new Vector2(1200f, 800f);
        private static readonly Vector2 Panel = new Vector2(260f, 250f);

        [Test]
        public void 色バーの上に_左端をそろえて置く()
        {
            var position = ColorBarImageOverlay.PositionAbove(new Rect(100f, 600f, 500f, 70f), Panel, View);

            Assert.That(position, Is.EqualTo(new Vector2(100f, 600f - 250f - ColorBarImageOverlay.Gap)));
        }

        [Test]
        public void 上に入らなければ_色バーの下に置く()
        {
            var position = ColorBarImageOverlay.PositionAbove(new Rect(100f, 50f, 500f, 70f), Panel, View);

            Assert.That(position, Is.EqualTo(new Vector2(100f, 120f + ColorBarImageOverlay.Gap)));
        }

        [Test]
        public void 右へはみ出すなら_Sceneの中へ寄せる()
        {
            var position = ColorBarImageOverlay.PositionAbove(new Rect(1100f, 600f, 90f, 70f), Panel, View);

            Assert.That(position.x, Is.EqualTo(1200f - 260f));
        }

        [Test]
        public void 色バーが左へはみ出していても_Sceneの左端より外へは置かない()
        {
            var position = ColorBarImageOverlay.PositionAbove(new Rect(-30f, 600f, 500f, 70f), Panel, View);

            Assert.That(position.x, Is.EqualTo(0f));
        }
    }
}
