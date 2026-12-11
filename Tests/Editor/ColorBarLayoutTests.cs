using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 色バーの幅の配分（ColorBarLayout）のテスト。数は色見本の枠の数
    /// </summary>
    public class ColorBarLayoutTests
    {
        [Test]
        public void 最近使った色は収まるならそのまま出す() => Assert.That(ColorBarLayout.FitRecent(30, 12), Is.EqualTo(12));

        [Test]
        public void 最近使った色は枠が足りなければ枠の数まで減らす() => Assert.That(ColorBarLayout.FitRecent(8, 12), Is.EqualTo(8));

        [Test]
        public void 最近使った色は4つまでしか減らさない() => Assert.That(ColorBarLayout.FitRecent(2, 12), Is.EqualTo(4));

        [Test]
        public void もともと少ない最近使った色は増やさない() => Assert.That(ColorBarLayout.FitRecent(1, 2), Is.EqualTo(2));

        [Test]
        public void 使える枠が負でも_最近使った色は下限の数を出す() => Assert.That(ColorBarLayout.FitRecent(-5, 12), Is.EqualTo(4));

        [Test]
        public void 幅に入る枠の数は_枠のあいだのすき間も数える()
        {
            // 枠は幅 30、すき間 2。2 枠は 62、3 枠は 94
            Assert.That(ColorBarLayout.SlotsIn(62f, 30f, 2f), Is.EqualTo(2));
            Assert.That(ColorBarLayout.SlotsIn(93f, 30f, 2f), Is.EqualTo(2));
            Assert.That(ColorBarLayout.SlotsIn(94f, 30f, 2f), Is.EqualTo(3));
        }

        [Test]
        public void 幅が負なら_入る枠は0()
        {
            Assert.That(ColorBarLayout.SlotsIn(-500f, 30f, 2f), Is.EqualTo(0));
            Assert.That(ColorBarLayout.SlotsIn(float.NegativeInfinity, 30f, 2f), Is.EqualTo(0));
        }

        [Test]
        public void 幅を測れないときは_いくらでも入る扱いにする()
        {
            Assert.That(ColorBarLayout.SlotsIn(float.PositiveInfinity, 30f, 2f), Is.EqualTo(ColorBarLayout.Unlimited));
            Assert.That(ColorBarLayout.SlotsIn(float.NaN, 30f, 2f), Is.EqualTo(ColorBarLayout.Unlimited));
            Assert.That(ColorBarLayout.SlotsIn(1e9f, 30f, 2f), Is.EqualTo(ColorBarLayout.Unlimited));
        }

        [Test]
        public void 窓を出す基準の枠は_拡大したバーでは画面に見えている大きさになる()
        {
            // バーを 1.5 倍にしていると、幅 60・高さ 16 のボタンは画面では 90x24 に見える
            var anchor = ColorBarLayout.PopupAnchor(new Rect(200f, 4f, 60f, 16f), new Vector2(500f, 300f), new Vector2(590f, 324f));

            Assert.That(anchor, Is.EqualTo(new Rect(200f, 4f, 90f, 24f)));
        }

        [Test]
        public void 窓を出す基準の枠は_縮小したバーでは小さくなる()
        {
            var anchor = ColorBarLayout.PopupAnchor(new Rect(200f, 4f, 60f, 16f), new Vector2(500f, 300f), new Vector2(530f, 308f));

            Assert.That(anchor, Is.EqualTo(new Rect(200f, 4f, 30f, 8f)));
        }

        [Test]
        public void Sceneが十分高ければ_最近使った色は履歴の上限まで出す()
        {
            Assert.That(ColorBarLayout.RecentLimit(1058f), Is.EqualTo(RecentColors.Capacity));
            Assert.That(ColorBarLayout.RecentLimit(900f), Is.EqualTo(RecentColors.Capacity));
        }

        [Test]
        public void Sceneが低ければ_最近使った色は8色まで()
        {
            Assert.That(ColorBarLayout.RecentLimit(740f), Is.EqualTo(8));
            Assert.That(ColorBarLayout.RecentLimit(400f), Is.EqualTo(8));
        }

        [Test]
        public void Sceneの高さが分からなければ_最近使った色は履歴の上限まで出す()
        {
            Assert.That(ColorBarLayout.RecentLimit(float.NaN), Is.EqualTo(RecentColors.Capacity));
            Assert.That(ColorBarLayout.RecentLimit(0f), Is.EqualTo(RecentColors.Capacity));
        }

        [Test]
        public void 見出しのボタンは_どれも同じ高さで見出しの行の縦の中央に並ぶ()
        {
            var header = new Rect(10f, 100f, 300f, 20f);

            var rect = ColorBarLayout.HeaderButton(header, 50f, 80f);

            Assert.That(rect.x, Is.EqualTo(50f));
            Assert.That(rect.width, Is.EqualTo(80f));
            Assert.That(rect.height, Is.EqualTo(ColorBarLayout.HeaderButtonHeight));
            Assert.That(rect.center.y, Is.EqualTo(header.center.y));
        }

        [Test]
        public void プルダウンの幅は_文字の幅に矢印の分の余裕を足す()
        {
            Assert.That(ColorBarLayout.PullDownWidth(40f), Is.GreaterThan(40f));
        }
    }
}
