using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// アバターで今使っている色（AvatarColors）のテスト。編集データだけから求めるので、テクスチャは用意しない
    /// </summary>
    public class AvatarColorsTests
    {
        private GameObject _root;
        private ClickRecolor _component;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("AvatarColorsTests");
            _component = _root.AddComponent<ClickRecolor>();
            _component.edits = new List<RecolorEdit>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        private static RecolorEdit Edit(Color target, Color? seed = null) => new RecolorEdit
        {
            id = RecolorEdit.NewId(), enabled = true, hasTarget = true,
            seedColor = seed ?? Color.gray, targetColor = target,
        };

        private RecolorEdit Add(RecolorEdit edit)
        {
            _component.edits.Add(edit);
            return edit;
        }

        private List<string> Hexes() => AvatarColors.Collect(_component).Select(e => AvatarColors.Hex(e.color)).ToList();

        [Test]
        public void コンポーネントが無ければ空を返す()
        {
            Assert.That(AvatarColors.Collect(null), Is.Empty);
        }

        [Test]
        public void 無効の編集の色は出ない()
        {
            Add(Edit(Color.red)).enabled = false;
            Add(Edit(Color.blue));

            Assert.That(Hexes(), Is.EqualTo(new[] { "0000FF" }));
        }

        [Test]
        public void 色を決めていない編集の色は出ない()
        {
            Add(Edit(Color.red)).hasTarget = false;
            Add(Edit(Color.blue));

            Assert.That(Hexes(), Is.EqualTo(new[] { "0000FF" }));
        }

        [Test]
        public void お手本に合わせる編集の色は出ない()
        {
            Add(Edit(Color.red)).matchEnabled = true;
            Add(Edit(Color.blue));

            Assert.That(Hexes(), Is.EqualTo(new[] { "0000FF" }));
        }

        [Test]
        public void グラデーションがOFFなら色2と途中の色は出ない()
        {
            var edit = Add(Edit(Color.red));
            edit.gradientEnabled = false;
            edit.gradientColor = Color.green;
            edit.gradientMidStops.Add(new RecolorGradientStop { position = 0.5f, color = Color.blue });

            Assert.That(Hexes(), Is.EqualTo(new[] { "FF0000" }));
        }

        [Test]
        public void グラデーションがONなら色1_途中の色_色2の順に出る()
        {
            var edit = Add(Edit(Color.red));
            edit.gradientEnabled = true;
            edit.gradientColor = Color.green;
            edit.gradientMidStops.Add(new RecolorGradientStop { position = 0.8f, color = new Color(1f, 1f, 0f) });
            edit.gradientMidStops.Add(new RecolorGradientStop { position = 0.3f, color = Color.blue });

            Assert.That(Hexes(), Is.EqualTo(new[] { "FF0000", "0000FF", "FFFF00", "00FF00" }));
        }

        [Test]
        public void 元の色のままの枠は出ない()
        {
            var edit = Add(Edit(Color.red, seed: Color.white));
            edit.gradientEnabled = true;
            edit.gradientColor = Color.white;

            Assert.That(Hexes(), Is.EqualTo(new[] { "FF0000" }));
        }

        [Test]
        public void 連結した編集は先頭のメンバーの色だけが出る()
        {
            var head = Add(Edit(Color.red));
            var second = Add(Edit(Color.red));
            var third = Add(Edit(Color.red));
            head.groupId = second.groupId = third.groupId = "group";
            second.gradientEnabled = true;
            second.gradientColor = Color.green;
            third.gradientEnabled = true;
            third.gradientColor = Color.blue;

            var entries = AvatarColors.Collect(_component);

            Assert.That(entries.Count, Is.EqualTo(1));
            Assert.That(AvatarColors.Hex(entries[0].color), Is.EqualTo("FF0000"));
            Assert.That(entries[0].slotCount, Is.EqualTo(1));
        }

        [Test]
        public void 同じ16進の色は1つにまとまり_枠の数を数える()
        {
            Add(Edit(new Color(1f, 0f, 0f)));
            Add(Edit(new Color(0.999f, 0f, 0f)));

            var entries = AvatarColors.Collect(_component);

            Assert.That(entries.Count, Is.EqualTo(1));
            Assert.That(entries[0].slotCount, Is.EqualTo(2));
        }

        [Test]
        public void 並びは編集一覧の順になる()
        {
            Add(Edit(Color.blue));
            Add(Edit(Color.red));
            Add(Edit(Color.green));

            Assert.That(Hexes(), Is.EqualTo(new[] { "0000FF", "FF0000", "00FF00" }));
        }

        [Test]
        public void 色が13あれば13色を返す()
        {
            for (int i = 0; i < 13; i++) Add(Edit(new Color32((byte)(i * 10), 0, 200, 255)));

            Assert.That(AvatarColors.Collect(_component).Count, Is.EqualTo(13));
        }

        [Test]
        public void 返す色のアルファは1()
        {
            Add(Edit(new Color(1f, 0f, 0f, 0.2f)));

            Assert.That(AvatarColors.Collect(_component)[0].color.a, Is.EqualTo(1f));
        }
    }
}
