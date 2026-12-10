using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 近い色をまとめるしきい値の範囲のテスト。保存（EditorPrefs）は使っている人の設定を書き換えるので触らない
    /// </summary>
    public class SimilarColorMergeTests
    {
        [TestCase(0f, 0f)]
        [TestCase(0.04f, 0.04f)]
        [TestCase(-1f, 0f)]
        [TestCase(5f, SimilarColorMerge.Max)]
        public void しきい値は_0から上限までに収まる(float value, float expected)
        {
            Assert.That(SimilarColorMerge.Clamp(value), Is.EqualTo(expected));
        }

        [Test]
        public void 数でない値は_最初の値になる()
        {
            Assert.That(SimilarColorMerge.Clamp(float.NaN), Is.EqualTo(SimilarColorMerge.Default));
        }
    }
}
