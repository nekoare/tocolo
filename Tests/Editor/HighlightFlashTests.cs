using Nekoare.ClickRecolor.Editor.NDMF;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// クリックで選んだ直後だけ出すハイライト（ToolSession.BeginHighlightFlash）のテスト。
    /// 小窓「表示切替」の［選択範囲］の設定（EditorPrefs）はテストの後に元へ戻す
    /// </summary>
    public class HighlightFlashTests
    {
        private bool _savedHighlightEnabled;
        private string _savedEditId;

        [SetUp]
        public void SetUp()
        {
            _savedHighlightEnabled = ToolSession.HighlightEnabled;
            _savedEditId = ToolSession.CurrentEditId;
        }

        [TearDown]
        public void TearDown()
        {
            ToolSession.HideHighlight();
            ToolSession.HighlightEnabled = _savedHighlightEnabled;
            ToolSession.CurrentEditId = _savedEditId;
            ToolSession.HideHighlight();
        }

        [Test]
        public void 選択範囲がOFFでもクリックの直後はハイライトを出す()
        {
            ToolSession.HighlightEnabled = false;
            ToolSession.CurrentEditId = "flash-test";
            Assert.That(RecolorPreview.Highlight.Value.enabled, Is.False, "前提: OFF ならふだんは出ない");

            ToolSession.BeginHighlightFlash();
            ToolSession.PublishHighlight();

            Assert.That(RecolorPreview.Highlight.Value.enabled, Is.True);
            Assert.That(RecolorPreview.Highlight.Value.Contains("flash-test"), Is.True);
        }

        [Test]
        public void ツールを抜けたらクリックの直後でもハイライトを消す()
        {
            ToolSession.HighlightEnabled = false;
            ToolSession.CurrentEditId = "flash-test";
            ToolSession.BeginHighlightFlash();
            ToolSession.PublishHighlight();

            ToolSession.HideHighlight();
            // 消した後に別の所から publish されても、もう出さない
            ToolSession.PublishHighlight();

            Assert.That(RecolorPreview.Highlight.Value.enabled, Is.False);
        }

        [Test]
        public void 選択範囲がONなら今までどおり出し続ける()
        {
            ToolSession.HighlightEnabled = true;
            ToolSession.CurrentEditId = "flash-test";

            ToolSession.BeginHighlightFlash();
            ToolSession.PublishHighlight();

            Assert.That(RecolorPreview.Highlight.Value.enabled, Is.True);
        }
    }
}
