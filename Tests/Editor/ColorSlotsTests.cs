using System;
using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 色の枠（どの編集の色 1・途中の色・色 2 か）の並びと書き込みのテスト。編集データだけを見るので、テクスチャは用意しない
    /// </summary>
    public class ColorSlotsTests
    {
        private static readonly Color Black = Color.black;
        /// <summary>陰影の暗さの自動の値が 0.9 になる色</summary>
        private static readonly Color MidGray = new Color(0.5f, 0.5f, 0.5f);
        /// <summary>陰影の暗さの自動の値が 0.6 になる色</summary>
        private static readonly Color DarkGray = new Color(0.25f, 0.25f, 0.25f);

        private GameObject _root;
        private ClickRecolor _component;
        private DarkEndCarry _carry;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("ColorSlotsTests");
            _component = _root.AddComponent<ClickRecolor>();
            _component.edits = new List<RecolorEdit>();
            _carry = new DarkEndCarry();
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
        }

        // 元の色は、テストで使うどの色とも 16 進が重ならない色にする（重なると「元の色のままの枠」になって並ばない）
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

        private RecolorEdit AddGradient(Color color1, Color color2, params (float position, Color color)[] mids)
        {
            var edit = Add(color1);
            edit.gradientEnabled = true;
            edit.gradientColor = color2;
            foreach (var mid in mids) edit.gradientMidStops.Add(new RecolorGradientStop { position = mid.position, color = mid.color });
            return edit;
        }

        private ColorSlot Slot(RecolorEdit head, ColorSlotKind kind, int midIndex = -1) =>
            ColorSlots.Collect(_component).First(s => ReferenceEquals(s.head, head) && s.kind == kind && s.midIndex == midIndex);

        private static Func<RecolorEdit, float?> Areas(params (RecolorEdit edit, float? area)[] areas) =>
            head => areas.First(a => ReferenceEquals(a.edit, head)).area;

        private List<string> GroupHexes(Func<RecolorEdit, float?> areaOfHead = null) =>
            ColorSlots.GroupByHex(_component, areaOfHead).Select(g => g.hex).ToList();

        // ── 並び ──

        [Test]
        public void 枠は編集一覧の順で_編集の中は色1_途中の色_色2の順に並ぶ()
        {
            var first = AddGradient(Color.red, Color.green, (0.7f, Color.yellow), (0.3f, Color.blue));
            var second = Add(Color.white);

            var slots = ColorSlots.Collect(_component);

            Assert.That(slots.Select(s => (s.head, s.kind, s.midIndex)), Is.EqualTo(new[]
            {
                (first, ColorSlotKind.Color1, -1),
                (first, ColorSlotKind.Mid, 1),
                (first, ColorSlotKind.Mid, 0),
                (first, ColorSlotKind.Color2, -1),
                (second, ColorSlotKind.Color1, -1),
            }));
        }

        [Test]
        public void 元の色のままの枠は並ばない()
        {
            var edit = Add(Color.red, seed: Color.white);
            edit.gradientEnabled = true;
            edit.gradientColor = Color.white;

            var slots = ColorSlots.Collect(_component);

            Assert.That(slots.Select(s => s.kind), Is.EqualTo(new[] { ColorSlotKind.Color1 }));
        }

        [Test]
        public void 連結は先頭の編集の枠だけが並ぶ()
        {
            var head = Add(Color.red);
            var second = Add(Color.red);
            var third = Add(Color.red);
            head.groupId = second.groupId = third.groupId = "group";

            var slots = ColorSlots.Collect(_component);

            Assert.That(slots.Count, Is.EqualTo(1));
            Assert.That(slots[0].head, Is.SameAs(head));
        }

        [Test]
        public void 集めた枠の色のアルファは1()
        {
            Add(new Color(1f, 0f, 0f, 0.2f));

            Assert.That(ColorSlots.Collect(_component)[0].color.a, Is.EqualTo(1f));
        }

        [Test]
        public void 同じ16進の枠は1つにまとまり_最初に出てきた順に並ぶ()
        {
            Add(Color.red);
            Add(Color.blue);
            Add(Color.red);

            var groups = ColorSlots.GroupByHex(_component);

            Assert.That(groups.Select(g => g.hex), Is.EqualTo(new[] { "FF0000", "0000FF" }));
            Assert.That(groups.Select(g => g.slots.Count), Is.EqualTo(new[] { 2, 1 }));
        }

        // ── 広さの順 ──

        [Test]
        public void 広さを渡すと_広い色が先に並ぶ()
        {
            var red = Add(Color.red);
            var blue = Add(Color.blue);

            var groups = ColorSlots.GroupByHex(_component, Areas((red, 1f), (blue, 5f)));

            Assert.That(groups.Select(g => g.hex), Is.EqualTo(new[] { "0000FF", "FF0000" }));
            Assert.That(groups.Select(g => g.area), Is.EqualTo(new[] { 5f, 1f }));
        }

        [Test]
        public void 同じ色の枠は_広さを足す()
        {
            var red1 = Add(Color.red);
            var blue = Add(Color.blue);
            var red2 = Add(Color.red);

            var groups = ColorSlots.GroupByHex(_component, Areas((red1, 1f), (blue, 3f), (red2, 3f)));

            Assert.That(groups.Select(g => g.hex), Is.EqualTo(new[] { "FF0000", "0000FF" }));
            Assert.That(groups[0].area, Is.EqualTo(4f));
        }

        [Test]
        public void グラデーションの編集は_広さを枠の数で分ける()
        {
            var gradient = AddGradient(Color.red, Color.blue);
            var green = Add(Color.green);

            var groups = ColorSlots.GroupByHex(_component, Areas((gradient, 6f), (green, 4f)));

            Assert.That(groups.Select(g => g.hex), Is.EqualTo(new[] { "00FF00", "FF0000", "0000FF" }));
            Assert.That(groups.Select(g => g.area), Is.EqualTo(new[] { 4f, 3f, 3f }));
        }

        [Test]
        public void 広さが分からない編集の色は_後ろに編集一覧の順で並ぶ()
        {
            var red = Add(Color.red);
            var blue = Add(Color.blue);
            var green = Add(Color.green);

            Assert.That(GroupHexes(Areas((red, null), (blue, null), (green, 2f))), Is.EqualTo(new[] { "00FF00", "FF0000", "0000FF" }));
        }

        [Test]
        public void 同じ広さなら_編集一覧の順のまま()
        {
            var red = Add(Color.red);
            var blue = Add(Color.blue);

            Assert.That(GroupHexes(Areas((red, 2f), (blue, 2f))), Is.EqualTo(new[] { "FF0000", "0000FF" }));
        }

        // ── 書き込み ──

        [Test]
        public void 色1に書くと_連結の全メンバーの色1が同じ色になる()
        {
            var head = Add(Color.red);
            var second = Add(Color.red);
            var third = Add(Color.red);
            head.groupId = second.groupId = third.groupId = "group";

            ColorSlots.Write(_component, Slot(head, ColorSlotKind.Color1), Color.blue, _carry);

            Assert.That(new[] { head, second, third }.Select(e => AvatarColors.Hex(e.targetColor)), Is.All.EqualTo("0000FF"));
        }

        [Test]
        public void 書く色のアルファは1()
        {
            var edit = Add(Color.red);

            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Color1), new Color(0f, 0f, 1f, 0.3f), _carry);

            Assert.That(edit.targetColor.a, Is.EqualTo(1f));
        }

        [Test]
        public void 途中の色に書くと_位置は変わらない()
        {
            var edit = AddGradient(Color.red, Color.green, (0.4f, Color.yellow));

            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Mid, 0), Color.blue, _carry);

            Assert.That(edit.gradientMidStops[0].position, Is.EqualTo(0.4f));
            Assert.That(AvatarColors.Hex(edit.gradientMidStops[0].color), Is.EqualTo("0000FF"));
        }

        [Test]
        public void 途中の色の数が少ないメンバーは_その枠を飛ばす()
        {
            var head = AddGradient(Color.red, Color.green, (0.3f, Color.yellow), (0.6f, Color.white));
            var member = AddGradient(Color.red, Color.green, (0.3f, Color.yellow));
            head.groupId = member.groupId = "group";

            Assert.DoesNotThrow(() => ColorSlots.Write(_component, Slot(head, ColorSlotKind.Mid, 1), Color.blue, _carry));

            Assert.That(AvatarColors.Hex(head.gradientMidStops[1].color), Is.EqualTo("0000FF"));
            Assert.That(AvatarColors.Hex(member.gradientMidStops[0].color), Is.EqualTo(AvatarColors.Hex(Color.yellow)));
        }

        // ── 陰影の暗さ ──

        [Test]
        public void 色1に書くと_陰影の暗さは自動の値の差だけ動く()
        {
            var edit = Add(Black);
            edit.darkEndRatio = 0.5f;

            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Color1), DarkGray, _carry);

            Assert.That(edit.darkEndRatio, Is.EqualTo(0.8f).Within(1e-5f));
        }

        [Test]
        public void 陰影の暗さは_0から1に収まる()
        {
            var up = Add(Black);
            up.darkEndRatio = 0.5f;
            var down = Add(MidGray);
            down.darkEndRatio = 0.5f;

            ColorSlots.Write(_component, Slot(up, ColorSlotKind.Color1), MidGray, _carry);
            ColorSlots.Write(_component, Slot(down, ColorSlotKind.Color1), Black, _carry);

            Assert.That(up.darkEndRatio, Is.EqualTo(1f));
            Assert.That(down.darkEndRatio, Is.EqualTo(0f));
        }

        [Test]
        public void 色2に書くと_色2の陰影の暗さだけが動く()
        {
            var edit = AddGradient(Color.red, Black);
            edit.darkEndRatio = 0.5f;
            edit.gradientDarkEndRatio = 0.5f;

            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Color2), DarkGray, _carry);

            Assert.That(edit.gradientDarkEndRatio, Is.EqualTo(0.8f).Within(1e-5f));
            Assert.That(edit.darkEndRatio, Is.EqualTo(0.5f));
        }

        [Test]
        public void 途中の色に書いても_陰影の暗さは動かない()
        {
            var edit = AddGradient(Color.red, Color.green, (0.4f, Black));
            edit.darkEndRatio = 0.5f;
            edit.gradientDarkEndRatio = 0.5f;

            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Mid, 0), MidGray, _carry);

            Assert.That(edit.darkEndRatio, Is.EqualTo(0.5f));
            Assert.That(edit.gradientDarkEndRatio, Is.EqualTo(0.5f));
        }

        [Test]
        public void 続けて書くと_切り詰める前の値から計算して元に戻る()
        {
            var edit = Add(MidGray);
            edit.darkEndRatio = 0.3f;

            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Color1), Black, _carry);
            Assert.That(edit.darkEndRatio, Is.EqualTo(0f), "0.3 − 0.6 は 0 に収まる");
            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Color1), MidGray, _carry);

            Assert.That(edit.darkEndRatio, Is.EqualTo(0.3f).Within(1e-5f));
        }

        [Test]
        public void あいだに陰影の暗さを手で変えたら_その値から計算する()
        {
            var edit = Add(MidGray);
            edit.darkEndRatio = 0.3f;

            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Color1), Black, _carry);
            edit.darkEndRatio = 0.2f;
            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Color1), MidGray, _carry);

            Assert.That(edit.darkEndRatio, Is.EqualTo(0.8f).Within(1e-5f));
        }

        [Test]
        public void あいだに色を手で変えたら_今の値から計算する()
        {
            var edit = Add(MidGray);
            edit.darkEndRatio = 0.3f;

            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Color1), Black, _carry);
            edit.targetColor = DarkGray;
            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Color1), MidGray, _carry);

            Assert.That(edit.darkEndRatio, Is.EqualTo(0.3f).Within(1e-5f), "切り詰めたあとの 0 に、0.9 − 0.6 を足す");
        }

        [Test]
        public void 控えが別の物なら_今の値から計算する()
        {
            var edit = Add(MidGray);
            edit.darkEndRatio = 0.3f;

            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Color1), Black, _carry);
            ColorSlots.Write(_component, Slot(edit, ColorSlotKind.Color1), MidGray, new DarkEndCarry());

            Assert.That(edit.darkEndRatio, Is.EqualTo(0.6f).Within(1e-5f));
        }
    }
}
