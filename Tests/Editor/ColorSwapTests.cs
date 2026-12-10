using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// アバターの色をまとめて別の色へ変える処理のテスト。編集データだけを見るので、テクスチャは用意しない
    /// </summary>
    public class ColorSwapTests
    {
        private static readonly Color Red = Color.red;
        private static readonly Color Green = Color.green;
        private static readonly Color Blue = Color.blue;
        private static readonly Color White = Color.white;
        private static readonly Color Black = Color.black;
        /// <summary>陰影の暗さの自動の値が 0.6 になる色</summary>
        private static readonly Color DarkGray = new Color(0.25f, 0.25f, 0.25f);

        private GameObject _root;
        private ClickRecolor _component;
        private DarkEndCarry _carry;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("ColorSwapTests");
            _component = _root.AddComponent<ClickRecolor>();
            _component.edits = new List<RecolorEdit>();
            _carry = new DarkEndCarry();
        }

        [TearDown]
        public void TearDown()
        {
            ToolSession.BulkColorHex = null;
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
        }

        // 元の色は、テストで使うどの色とも 16 進が重ならない色にする（重なると「元の色のままの枠」になって対象から外れる）
        private RecolorEdit Add(Color target, Color? seed = null)
        {
            var edit = new RecolorEdit
            {
                id = RecolorEdit.NewId(), enabled = true, hasTarget = true,
                seedColor = seed ?? new Color(0.2f, 0.4f, 0.6f), targetColor = target,
            };
            _component.edits.Add(edit);
            return edit;
        }

        private static string Hex(Color color) => AvatarColors.Hex(color);

        private string[] Targets() => _component.edits.Select(e => Hex(e.targetColor)).ToArray();

        private static string[] Hexes(params Color[] colors) => colors.Select(Hex).ToArray();

        // ── まとめて変える ──

        [Test]
        public void まとめて変えると_色1_色2_途中の色のどこにあっても_その色の枠だけが変わる()
        {
            var single = Add(Red);
            var gradient = Add(Green);
            gradient.gradientEnabled = true;
            gradient.gradientColor = Red;
            gradient.gradientMidStops.Add(new RecolorGradientStop { position = 0.5f, color = Red });
            gradient.gradientMidStops.Add(new RecolorGradientStop { position = 0.7f, color = White });

            bool changed = ColorSwap.ReplaceColor(_component, Hex(Red), Blue, _carry);

            Assert.That(changed, Is.True);
            Assert.That(Hex(single.targetColor), Is.EqualTo(Hex(Blue)));
            Assert.That(Hex(gradient.gradientColor), Is.EqualTo(Hex(Blue)));
            Assert.That(Hex(gradient.gradientMidStops[0].color), Is.EqualTo(Hex(Blue)));
            Assert.That(Hex(gradient.targetColor), Is.EqualTo(Hex(Green)));
            Assert.That(Hex(gradient.gradientMidStops[1].color), Is.EqualTo(Hex(White)));
        }

        [Test]
        public void まとめて変える色が無ければ_何もしない()
        {
            Add(Red);

            Assert.That(ColorSwap.ReplaceColor(_component, Hex(Green), Blue, _carry), Is.False);
            Assert.That(ColorSwap.ReplaceColor(_component, null, Blue, _carry), Is.False);
            Assert.That(Targets(), Is.EqualTo(Hexes(Red)));
        }

        [Test]
        public void 同じ色へまとめて変えても_何もしない()
        {
            var edit = Add(Black);
            edit.darkEndRatio = 0.5f;

            Assert.That(ColorSwap.ReplaceColor(_component, Hex(Black), Black, _carry), Is.False);
            Assert.That(edit.darkEndRatio, Is.EqualTo(0.5f));
        }

        [Test]
        public void まとめて変えるのは_取り消し1回で押す前に戻る()
        {
            Add(Red);
            var gradient = Add(Green);
            gradient.gradientEnabled = true;
            gradient.gradientColor = Red;
            Undo.IncrementCurrentGroup();

            ColorSwap.ReplaceColor(_component, Hex(Red), Blue, _carry);
            Undo.PerformUndo();

            Assert.That(Targets(), Is.EqualTo(Hexes(Red, Green)));
            Assert.That(Hex(gradient.gradientColor), Is.EqualTo(Hex(Red)));
        }

        [Test]
        public void まとめて変える色が無ければ_取り消しを積まない()
        {
            Add(Red);
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("まとめて変える前");

            ColorSwap.ReplaceColor(_component, Hex(Green), Blue, _carry);

            Assert.That(Undo.GetCurrentGroupName(), Is.EqualTo("まとめて変える前"));
        }

        [Test]
        public void まとめて変えると_連結の全メンバーが変わる()
        {
            var head = Add(Red);
            var second = Add(Red);
            head.groupId = second.groupId = "group";

            ColorSwap.ReplaceColor(_component, Hex(Red), Blue, _carry);

            Assert.That(Targets(), Is.All.EqualTo(Hex(Blue)));
        }

        [Test]
        public void まとめて変えると_陰影の暗さは自動の値の差だけ動く()
        {
            var edit = Add(Black);
            edit.darkEndRatio = 0.5f;

            ColorSwap.ReplaceColor(_component, Hex(Black), DarkGray, _carry);

            Assert.That(edit.darkEndRatio, Is.EqualTo(0.8f).Within(1e-5f));
        }
    }
}
