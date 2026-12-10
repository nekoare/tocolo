using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>オーバーレイの倍率（OverlayScaler）のうち、Scene ビューの大きさで決まる最初の倍率</summary>
    public class OverlayScalerTests
    {
        [Test]
        public void 自分で倍率を変えていなければ_Sceneが十分高いと1倍()
        {
            Assert.That(OverlayScaler.ScaleFor(null, 1058f), Is.EqualTo(1f));
            Assert.That(OverlayScaler.ScaleFor(null, 900f), Is.EqualTo(1f));
        }

        [Test]
        public void 自分で倍率を変えていなければ_Sceneが低いほど小さく出し_下限で止まる()
        {
            float fhd = OverlayScaler.ScaleFor(null, 740f);
            Assert.That(fhd, Is.LessThan(1f));
            Assert.That(fhd, Is.GreaterThan(OverlayScaler.ScaleFor(null, 600f)).Or.EqualTo(OverlayScaler.MinAutoScale));
            Assert.That(OverlayScaler.ScaleFor(null, 300f), Is.EqualTo(OverlayScaler.MinAutoScale));
        }

        [Test]
        public void Sceneの高さが分からなければ1倍()
        {
            Assert.That(OverlayScaler.ScaleFor(null, float.NaN), Is.EqualTo(1f));
            Assert.That(OverlayScaler.ScaleFor(null, 0f), Is.EqualTo(1f));
        }

        [Test]
        public void 自分で変えた倍率は_Sceneの高さに関係なくそのまま()
        {
            Assert.That(OverlayScaler.ScaleFor(1.2f, 600f), Is.EqualTo(1.2f));
            Assert.That(OverlayScaler.ScaleFor(0.6f, 1400f), Is.EqualTo(0.6f));
        }
    }
}
