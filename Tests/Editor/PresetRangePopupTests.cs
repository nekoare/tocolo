using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>色バーの［新しいプリセット］（PresetRangePopup.StartNew）</summary>
    public class PresetRangePopupTests
    {
        private GameObject _root;
        private GameObject _cardigan;
        private ClickRecolor _component;
        private RecolorPresetEdit _applied;

        [SetUp]
        public void SetUp()
        {
            ToolSession.Clear();
            _root = new GameObject("Root");
            _component = _root.AddComponent<ClickRecolor>();
            _cardigan = new GameObject("Cardigan");
            _cardigan.transform.SetParent(_root.transform, false);
            _applied = RecolorPresetEdit.CreateNew();
            _applied.targets.Add(_cardigan);
            _component.presetEdits.Add(_applied);
            ToolSession.PresetTargets.Add(_cardigan);
            ToolSession.PresetEditId = _applied.id;
            ToolSession.CurrentPresetId = _applied.id;
        }

        [TearDown]
        public void TearDown()
        {
            ToolSession.Clear();
            Object.DestroyImmediate(_root);
        }

        [Test]
        public void 新しいプリセットを押すと_適用先が空になり次は別のプリセットとして当たる()
        {
            PresetRangePopup.StartNew();

            Assert.That(ToolSession.PresetTargets, Is.Empty);
            Assert.That(ToolSession.PresetEditId, Is.Null, "前に当てた編集を差し替える先として覚えていない");
            Assert.That(ToolSession.CurrentPresetId, Is.Null, "パネルも前のプリセットの調整を出さない");
        }

        [Test]
        public void 新しいプリセットを押しても_当てたプリセットの色は残る()
        {
            PresetRangePopup.StartNew();

            Assert.That(_component.presetEdits, Is.EqualTo(new[] { _applied }));
            Assert.That(_applied.targets, Is.EqualTo(new[] { _cardigan }));
        }
    }
}
