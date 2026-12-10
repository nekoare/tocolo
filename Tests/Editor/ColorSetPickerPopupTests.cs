using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// プリセットを選ぶ窓の、色の帯の割り方（ColorSetPickerPopup.BandEdges）のテスト。値は帯の左端からの位置
    /// </summary>
    public class ColorSetPickerPopupTests
    {
        [Test]
        public void 広い順に並んだ帯は_左の色ほど幅を広く取る()
        {
            var edges = ColorSetPickerPopup.BandEdges(4, 100f, widestFirst: true);

            Assert.That(edges, Is.EqualTo(new[] { 0f, 46f, 74f, 90f, 100f }));
        }

        [Test]
        public void 広い順でない帯は_同じ幅に割る()
        {
            Assert.That(ColorSetPickerPopup.BandEdges(4, 100f, widestFirst: false), Is.EqualTo(new[] { 0f, 25f, 50f, 75f, 100f }));
            Assert.That(ColorSetPickerPopup.BandEdges(3, 100f, widestFirst: false), Is.EqualTo(new[] { 0f, 33f, 67f, 100f }));
        }

        [Test]
        public void 幅が半端でも_右端は帯の幅ちょうどで終わる()
        {
            var edges = ColorSetPickerPopup.BandEdges(4, 98.6f, widestFirst: true);

            Assert.That(edges[0], Is.EqualTo(0f));
            Assert.That(edges[4], Is.EqualTo(98.6f));
        }

        [Test]
        public void 色が1つなら_帯の幅をぜんぶ使う()
        {
            Assert.That(ColorSetPickerPopup.BandEdges(1, 100f, widestFirst: true), Is.EqualTo(new[] { 0f, 100f }));
            Assert.That(ColorSetPickerPopup.BandEdges(1, 100f, widestFirst: false), Is.EqualTo(new[] { 0f, 100f }));
        }

        [Test]
        public void 色が無ければ_左端だけを返す()
        {
            Assert.That(ColorSetPickerPopup.BandEdges(0, 100f, widestFirst: true), Is.EqualTo(new[] { 0f }));
        }
    }
}
