using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 色バー・小窓「画像」から色を入れたとき（ColorBarOverlay.Apply）のテスト。
    /// 最近使った色に入るので、EditorUserSettings の元の値を TearDown で戻す
    /// </summary>
    public class ColorBarApplyTests
    {
        private GameObject _root;
        private string _originalRecent;

        [SetUp]
        public void SetUp()
        {
            ToolSession.Clear();
            _originalRecent = EditorUserSettings.GetConfigValue(RecentColors.ConfigKey);
            _root = new GameObject("ColorBarApplyTests");
            ToolSession.SetActiveRoot(_root);
        }

        [TearDown]
        public void TearDown()
        {
            ToolSession.Clear();
            EditorUserSettings.SetConfigValue(RecentColors.ConfigKey, _originalRecent ?? string.Empty);
            if (_root != null)
            {
                foreach (var c in _root.GetComponents<Component>()) if (c != null) Undo.ClearUndo(c);
                Object.DestroyImmediate(_root);
            }
        }

        private RecolorEdit AddSelectedEdit()
        {
            var component = _root.AddComponent<ClickRecolor>();
            var edit = RecolorEdit.CreateNew();
            component.AddEdit(edit);
            ToolSession.CurrentEditId = edit.id;
            return edit;
        }

        [Test]
        public void 色を入れるとスポイトを終える()
        {
            var edit = AddSelectedEdit();
            ToolSession.EyedropperActive = true;

            ColorBarOverlay.Apply(Color.blue);

            Assert.That(edit.targetColor, Is.EqualTo(Color.blue), "色は入る");
            Assert.That(ToolSession.EyedropperActive, Is.False, "ほかの取り方で色を決めたので、スポイトは要らなくなる");
        }

        [Test]
        public void 編集を選んでいなくて色を入れられないときはスポイトを続ける()
        {
            ToolSession.EyedropperActive = true;

            ColorBarOverlay.Apply(Color.blue);

            Assert.That(ToolSession.EyedropperActive, Is.True);
        }
    }
}
