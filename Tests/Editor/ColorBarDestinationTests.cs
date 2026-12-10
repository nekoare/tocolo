using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 色バーの色見本を押したとき、色がどこに入るか（ColorBarDestination）のテスト
    /// </summary>
    public class ColorBarDestinationTests
    {
        [Test]
        public void 編集が無ければ入れられない()
        {
            var destination = ColorBarDestination.Resolve(null, GradientTarget.Start);

            Assert.That(destination.kind, Is.EqualTo(ColorBarDestinationKind.NoEdit));
            Assert.That(destination.CanApply, Is.False);
        }

        [Test]
        public void お手本に合わせる編集には入れられない()
        {
            var edit = new RecolorEdit { matchEnabled = true };

            var destination = ColorBarDestination.Resolve(edit, GradientTarget.Start);

            Assert.That(destination.kind, Is.EqualTo(ColorBarDestinationKind.MatchMode));
            Assert.That(destination.CanApply, Is.False);
        }

        [Test]
        public void 色1を触っていれば色1に入る()
        {
            var destination = ColorBarDestination.Resolve(new RecolorEdit(), GradientTarget.Start);

            Assert.That(destination.kind, Is.EqualTo(ColorBarDestinationKind.Color1));
            Assert.That(destination.CanApply, Is.True);
        }

        [Test]
        public void 色2を触っていれば色2に入る()
        {
            var destination = ColorBarDestination.Resolve(new RecolorEdit(), GradientTarget.End);

            Assert.That(destination.kind, Is.EqualTo(ColorBarDestinationKind.Color2));
            Assert.That(destination.CanApply, Is.True);
        }

        [Test]
        public void 途中の色を触っていれば途中の色に入る()
        {
            var destination = ColorBarDestination.Resolve(new RecolorEdit(), GradientTarget.Mid(1));

            Assert.That(destination.kind, Is.EqualTo(ColorBarDestinationKind.Mid));
            Assert.That(destination.CanApply, Is.True);
        }
    }
}
