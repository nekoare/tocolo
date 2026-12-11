using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>編集一覧のプリセットの編集の行（有効の切り替え・外す）</summary>
    public class PresetEditRowsTests
    {
        private GameObject _root;
        private ClickRecolor _component;
        private RecolorPresetEdit _a;
        private RecolorPresetEdit _b;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Avatar");
            _component = _root.AddComponent<ClickRecolor>();
            _a = RecolorPresetEdit.CreateNew();
            _a.name = "A";
            _b = RecolorPresetEdit.CreateNew();
            _b.name = "B";
            _component.presetEdits.Add(_a);
            _component.presetEdits.Add(_b);
            Undo.IncrementCurrentGroup();
        }

        [TearDown]
        public void TearDown()
        {
            Undo.ClearUndo(_component);
            Object.DestroyImmediate(_root);
        }

        [Test]
        public void チェックを外すとその編集だけ無効になり_取り消すと戻る()
        {
            Assert.That(PresetEditRows.SetEnabled(_component, _a.id, false), Is.True);

            Assert.That(_component.presetEdits[0].enabled, Is.False);
            Assert.That(_component.presetEdits[1].enabled, Is.True);

            Undo.PerformUndo();
            Assert.That(_component.presetEdits[0].enabled, Is.True);
        }

        [Test]
        public void 外すとその編集だけ一覧から消え_取り消すと戻る()
        {
            Assert.That(PresetEditRows.Remove(_component, _a.id), Is.True);

            Assert.That(_component.presetEdits.Count, Is.EqualTo(1));
            Assert.That(_component.presetEdits[0].id, Is.EqualTo(_b.id));

            Undo.PerformUndo();
            Assert.That(_component.presetEdits.Count, Is.EqualTo(2));
            Assert.That(_component.presetEdits[0].id, Is.EqualTo(_a.id));
        }

        [Test]
        public void 見つからない編集には何もしない()
        {
            Assert.That(PresetEditRows.SetEnabled(_component, "missing", false), Is.False);
            Assert.That(PresetEditRows.Remove(_component, "missing"), Is.False);
            Assert.That(PresetEditRows.SetEnabled(null, _a.id, false), Is.False);
            Assert.That(_component.presetEdits.Count, Is.EqualTo(2));
        }

        [Test]
        public void 同じ値のチェックは書き換えない()
        {
            Assert.That(PresetEditRows.SetEnabled(_component, _a.id, true), Is.False);
        }

        [Test]
        public void 調整を書き込むとその編集だけ変わり_取り消すと戻る()
        {
            var adjust = new PresetAdjust { strength = 0.5f, brightness = 0.1f, saturation = 1.5f, gamma = 0.8f, shadowDepth = 1.3f, smudgeSuppression = 0.6f };

            Assert.That(PresetEditRows.SetAdjust(_component, _a.id, adjust), Is.True);

            Assert.That(PresetAdjust.Of(_component.presetEdits[0]), Is.EqualTo(adjust));
            Assert.That(PresetAdjust.Of(_component.presetEdits[1]), Is.EqualTo(PresetAdjust.Default));
            Undo.PerformUndo();
            Assert.That(PresetAdjust.Of(_component.presetEdits[0]), Is.EqualTo(PresetAdjust.Default));
        }

        [Test]
        public void 調整の値は範囲に収めて書く()
        {
            PresetEditRows.SetAdjust(_component, _a.id,
                new PresetAdjust { strength = 2f, brightness = -1f, saturation = 5f, gamma = 0f, shadowDepth = -1f, smudgeSuppression = 3f });

            var a = _component.presetEdits[0];
            Assert.That(a.strength, Is.EqualTo(1f));
            Assert.That(a.brightness, Is.EqualTo(-0.5f));
            Assert.That(a.saturation, Is.EqualTo(2f));
            Assert.That(a.gamma, Is.EqualTo(0.1f));
            Assert.That(a.smudgeSuppression, Is.EqualTo(1f));
            Assert.That(a.shadowDepth, Is.EqualTo(0f));
        }

        [Test]
        public void 作ったばかりのプリセットの編集の調整は_どれも色を変えない値()
        {
            var fresh = PresetAdjust.Of(RecolorPresetEdit.CreateNew());

            Assert.That(fresh.strength, Is.EqualTo(1f));
            Assert.That(fresh.brightness, Is.EqualTo(0f));
            Assert.That(fresh.saturation, Is.EqualTo(1f));
            Assert.That(fresh.gamma, Is.EqualTo(1f));
            Assert.That(fresh.shadowDepth, Is.EqualTo(1f));
            Assert.That(fresh.IsDefault, Is.True);
        }

        [Test]
        public void 同じ調整は書き換えない()
        {
            Assert.That(PresetEditRows.SetAdjust(_component, _a.id, PresetAdjust.Default), Is.False);
        }
    }
}
