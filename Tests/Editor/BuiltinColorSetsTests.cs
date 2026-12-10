using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 用意したセット（BuiltinColorSets）の表のテスト
    /// </summary>
    public class BuiltinColorSetsTests
    {
        private static string Sequence(ColorSet set) => string.Join(" ", set.colors.Select(AvatarColors.Hex));

        [Test]
        public void 用意したセットが1つ以上ある()
        {
            Assert.That(BuiltinColorSets.All.Count, Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void どのセットも1色から12色()
        {
            foreach (var set in BuiltinColorSets.All)
            {
                Assert.That(set.colors.Count, Is.InRange(1, 12), set.id);
            }
        }

        [Test]
        public void セットの中に同じ16進の色が無い()
        {
            foreach (var set in BuiltinColorSets.All)
            {
                var hexes = set.colors.Select(AvatarColors.Hex).ToList();
                Assert.That(hexes.Distinct().Count(), Is.EqualTo(hexes.Count), set.id);
            }
        }

        [Test]
        public void 色の並びが同じセットが2つ無い()
        {
            var seen = new Dictionary<string, string>();
            foreach (var set in BuiltinColorSets.All)
            {
                string sequence = Sequence(set);
                Assert.That(seen.ContainsKey(sequence), Is.False, set.id + " と " + (seen.TryGetValue(sequence, out var other) ? other : ""));
                seen[sequence] = set.id;
            }
        }

        [Test]
        public void idは重ならず_builtinで始まる()
        {
            var ids = BuiltinColorSets.All.Select(s => s.id).ToList();
            Assert.That(ids.Distinct().Count(), Is.EqualTo(ids.Count));
            foreach (var set in BuiltinColorSets.All)
            {
                Assert.That(set.id, Does.StartWith("builtin."));
                Assert.That(set.kind, Is.EqualTo(ColorSetKind.Builtin));
                Assert.That(set.CanEdit, Is.False);
            }
        }

        [Test]
        public void Find_はidでセットを返し_無いidはnull()
        {
            Assert.That(BuiltinColorSets.Find("builtin.ichigomilk").id, Is.EqualTo("builtin.ichigomilk"));
            Assert.That(BuiltinColorSets.Find("x"), Is.Null);
            Assert.That(BuiltinColorSets.Find(null), Is.Null);
        }

        [Test]
        public void Default_は先頭のセット()
        {
            Assert.That(BuiltinColorSets.Default, Is.SameAs(BuiltinColorSets.All[0]));
        }
    }
}
