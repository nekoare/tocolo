using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>配色を作る窓で、最近使った色・お気に入りの色を足す・枠に入れる（PresetMakerColors）</summary>
    public class PresetMakerColorsTests
    {
        private static readonly Color Red = new Color(1f, 0f, 0f, 1f);
        private static readonly Color Green = new Color(0f, 1f, 0f, 1f);
        private static readonly Color Blue = new Color(0f, 0f, 1f, 1f);

        [Test]
        public void 色を押すと_末尾に固定なしで足される()
        {
            var colors = new List<Color> { Red, Green };
            var locked = new List<bool> { true, false };

            bool added = PresetMakerColors.Append(colors, locked, Blue);

            Assert.That(added, Is.True);
            Assert.That(colors, Is.EqualTo(new[] { Red, Green, Blue }));
            Assert.That(locked, Is.EqualTo(new[] { true, false, false }));
        }

        [Test]
        public void 色が上限まであれば_足さない()
        {
            var colors = new List<Color>();
            var locked = new List<bool>();
            for (int i = 0; i < UserColorSets.MaxColors; i++)
            {
                colors.Add(new Color(i / 20f, 0f, 0f, 1f));
                locked.Add(false);
            }

            Assert.That(PresetMakerColors.CanAppend(colors, Blue), Is.False);
            Assert.That(PresetMakerColors.Append(colors, locked, Blue), Is.False);
            Assert.That(colors.Count, Is.EqualTo(UserColorSets.MaxColors));
            Assert.That(locked.Count, Is.EqualTo(UserColorSets.MaxColors));
        }

        [Test]
        public void 同じ色がもうあれば_足さない()
        {
            var colors = new List<Color> { Red, Green };
            var locked = new List<bool> { false, false };
            // 見た目が同じ色（カラーコードが同じ）なら、わずかな差は同じ色として扱う
            var almostRed = new Color(1f, 0.0001f, 0f, 1f);

            Assert.That(PresetMakerColors.CanAppend(colors, almostRed), Is.False);
            Assert.That(PresetMakerColors.Append(colors, locked, almostRed), Is.False);
            Assert.That(colors, Is.EqualTo(new[] { Red, Green }));
        }

        [Test]
        public void 枠に落とすと_その枠の色だけ置き換わり固定はそのまま()
        {
            var colors = new List<Color> { Red, Green };
            var locked = new List<bool> { true, false };

            bool replaced = PresetMakerColors.Replace(colors, 0, Blue);

            Assert.That(replaced, Is.True);
            Assert.That(colors, Is.EqualTo(new[] { Blue, Green }));
            Assert.That(locked, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void 足した色と置き換えた色は_不透明にする()
        {
            var colors = new List<Color> { Red };
            var locked = new List<bool> { false };

            PresetMakerColors.Append(colors, locked, new Color(0f, 0f, 1f, 0.3f));
            PresetMakerColors.Replace(colors, 0, new Color(0f, 1f, 0f, 0.5f));

            Assert.That(colors[0].a, Is.EqualTo(1f));
            Assert.That(colors[1].a, Is.EqualTo(1f));
        }

        [Test]
        public void 枠の外には_置き換えない()
        {
            var colors = new List<Color> { Red, Green };

            Assert.That(PresetMakerColors.Replace(colors, 2, Blue), Is.False);
            Assert.That(PresetMakerColors.Replace(colors, -1, Blue), Is.False);
            Assert.That(colors, Is.EqualTo(new[] { Red, Green }));
        }
    }
}
