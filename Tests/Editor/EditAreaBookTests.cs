using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 編集ごとの広さの控えのテスト。測った値は、測り残しが無くなったときにまとめて公開する
    /// （1 つ測るたびに公開すると、測っている間じゅう色見本の並びが動く）
    /// </summary>
    public class EditAreaBookTests
    {
        private EditAreaBook _book;

        [SetUp]
        public void SetUp() => _book = new EditAreaBook();

        private static List<(string editId, int shapeKey)> Edits(params (string editId, int shapeKey)[] edits) =>
            new List<(string, int)>(edits);

        /// <summary>a（範囲 1）と b（範囲 1）を 2 と 3 で測り終えた状態にする</summary>
        private void MeasureAandB()
        {
            _book.Sync(Edits(("a", 1), ("b", 1)));
            _book.Store("a", 1, 2f);
            _book.Store("b", 1, 3f);
        }

        [Test]
        public void 測り終えるまで_広さは公開しない()
        {
            _book.Sync(Edits(("a", 1), ("b", 1)));

            bool changedAfterFirst = _book.Store("a", 1, 2f);
            Assert.That(_book.AreaOf("a"), Is.Null);
            Assert.That(changedAfterFirst, Is.False);
            Assert.That(_book.NextPending(), Is.Not.Null);

            bool changedAfterLast = _book.Store("b", 1, 3f);
            Assert.That(_book.AreaOf("a"), Is.EqualTo(2f));
            Assert.That(_book.AreaOf("b"), Is.EqualTo(3f));
            Assert.That(changedAfterLast, Is.True);
            Assert.That(_book.NextPending(), Is.Null);
        }

        [Test]
        public void 測る順は_渡した並びの順()
        {
            _book.Sync(Edits(("b", 1), ("a", 1)));

            Assert.That(_book.NextPending(), Is.EqualTo("b"));
            _book.Store("b", 1, 1f);
            Assert.That(_book.NextPending(), Is.EqualTo("a"));
            _book.Store("a", 1, 1f);
            Assert.That(_book.NextPending(), Is.Null);
        }

        [Test]
        public void 範囲が変わった編集は_測り直すまで前の値のまま()
        {
            MeasureAandB();

            bool changed = _book.Sync(Edits(("a", 2), ("b", 1)));

            Assert.That(changed, Is.False);
            Assert.That(_book.AreaOf("a"), Is.EqualTo(2f));
            Assert.That(_book.NextPending(), Is.EqualTo("a"));
        }

        [Test]
        public void 測り直すと_新しい値になる()
        {
            MeasureAandB();
            _book.Sync(Edits(("a", 2), ("b", 1)));

            bool changed = _book.Store("a", 2, 7f);

            Assert.That(changed, Is.True);
            Assert.That(_book.AreaOf("a"), Is.EqualTo(7f));
            Assert.That(_book.AreaOf("b"), Is.EqualTo(3f));
        }

        [Test]
        public void 同じ値を測り直しても_変わったと伝えない()
        {
            MeasureAandB();
            _book.Sync(Edits(("a", 2), ("b", 1)));

            Assert.That(_book.Store("a", 2, 2f), Is.False);
        }

        [Test]
        public void 測っている間に範囲がまた変わったら_その結果は使わない()
        {
            MeasureAandB();
            _book.Sync(Edits(("a", 2), ("b", 1)));
            _book.Sync(Edits(("a", 3), ("b", 1)));

            bool changed = _book.Store("a", 2, 7f);

            Assert.That(changed, Is.False);
            Assert.That(_book.AreaOf("a"), Is.EqualTo(2f));
            Assert.That(_book.NextPending(), Is.EqualTo("a"));
        }

        [Test]
        public void 新しく増えた編集は_測り終えるまで広さが無く_ほかは前の値のまま()
        {
            MeasureAandB();

            _book.Sync(Edits(("a", 1), ("b", 1), ("c", 1)));

            Assert.That(_book.AreaOf("c"), Is.Null);
            Assert.That(_book.AreaOf("a"), Is.EqualTo(2f));
            Assert.That(_book.NextPending(), Is.EqualTo("c"));

            Assert.That(_book.Store("c", 1, 4f), Is.True);
            Assert.That(_book.AreaOf("c"), Is.EqualTo(4f));
        }

        [Test]
        public void 無くなった編集の値は捨てる()
        {
            MeasureAandB();

            bool changed = _book.Sync(Edits(("b", 1)));

            Assert.That(changed, Is.True);
            Assert.That(_book.AreaOf("a"), Is.Null);
            Assert.That(_book.AreaOf("b"), Is.EqualTo(3f));
        }

        [Test]
        public void 測り残しの編集が無くなったら_残りを公開する()
        {
            _book.Sync(Edits(("a", 1), ("b", 1)));
            _book.Store("a", 1, 2f);

            bool changed = _book.Sync(Edits(("a", 1)));

            Assert.That(changed, Is.True);
            Assert.That(_book.AreaOf("a"), Is.EqualTo(2f));
            Assert.That(_book.NextPending(), Is.Null);
        }
    }
}
