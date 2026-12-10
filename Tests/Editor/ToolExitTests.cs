using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// ツールの終了（［終了する］・Esc・Inspector の停止ボタンが呼ぶ Deactivate）のテスト
    /// </summary>
    public class ToolExitTests
    {
        private Tool _toolBefore;

        [SetUp]
        public void SetUp()
        {
            _toolBefore = Tools.current;
        }

        [TearDown]
        public void TearDown()
        {
            if (RecolorSceneTool.IsActive) Tools.current = Tool.Move;
            if (_toolBefore != Tool.Custom && _toolBefore != Tool.None) Tools.current = _toolBefore;
        }

        [Test]
        public void 移動ツールから起動して終了できる()
        {
            Tools.current = Tool.Move;
            ToolManager.SetActiveTool<RecolorSceneTool>();

            RecolorSceneTool.Deactivate();

            Assert.That(RecolorSceneTool.IsActive, Is.False);
        }

        [Test]
        public void 手のひらツールへ抜けてから起動し直しても終了できる()
        {
            Tools.current = Tool.Move;
            ToolManager.SetActiveTool<RecolorSceneTool>();
            Tools.current = Tool.View;
            ToolManager.SetActiveTool<RecolorSceneTool>();

            RecolorSceneTool.Deactivate();

            Assert.That(RecolorSceneTool.IsActive, Is.False);
        }

        [Test]
        public void 終了すると移動や回転など最後に使った操作ツールに戻る()
        {
            Tools.current = Tool.Rotate;
            ToolManager.SetActiveTool<RecolorSceneTool>();
            Tools.current = Tool.View;
            ToolManager.SetActiveTool<RecolorSceneTool>();

            RecolorSceneTool.Deactivate();

            Assert.That(Tools.current, Is.EqualTo(Tool.Rotate));
        }
    }
}
