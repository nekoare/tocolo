using System.Linq;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 選んでいるセットの解決（ColorSetSelection.Resolve）のテスト
    /// </summary>
    public class ColorSetSelectionTests
    {
        private static UserColorSets Empty() => UserColorSets.Parse(string.Empty, out _);

        [Test]
        public void 用意したセットのidなら_そのセット()
        {
            Assert.That(ColorSetSelection.Resolve("builtin.chocomint", Empty()).id, Is.EqualTo("builtin.chocomint"));
        }

        [Test]
        public void お気に入りを選んでいた場合は_用意したセットの先頭になる()
        {
            var user = Empty();
            user.AddFavorite(new Color32(1, 2, 3, 255));

            Assert.That(ColorSetSelection.Resolve(UserColorSets.FavoritesId, user), Is.SameAs(BuiltinColorSets.Default));
        }

        [Test]
        public void お気に入りから当てた編集を選んでも_セットは今のまま()
        {
            var user = Empty();
            user.AddFavorite(new Color32(1, 2, 3, 255));

            Assert.That(ColorSetSelection.IdForEdit(UserColorSets.FavoritesId, "builtin.chocomint", user), Is.EqualTo("builtin.chocomint"));
        }

        [Test]
        public void 自分のセットのidなら_そのセット()
        {
            var user = Empty();
            user.AddSet(new Color[] { new Color32(1, 2, 3, 255), new Color32(4, 5, 6, 255) }, out string id);

            var resolved = ColorSetSelection.Resolve(id, user);

            Assert.That(resolved.id, Is.EqualTo(id));
            Assert.That(resolved.colors.Select(AvatarColors.Hex), Is.EqualTo(new[] { "010203", "040506" }));
        }

        [Test]
        public void 編集を選んだときは_その編集のもとになったセットを選ぶ()
        {
            Assert.That(ColorSetSelection.IdForEdit("builtin.chocomint", "builtin.other", Empty()), Is.EqualTo("builtin.chocomint"));
        }

        [TestCase("user.gone")]
        [TestCase(null)]
        public void 編集のもとになったセットが消されていれば_今の選択のまま(string sourceSetId)
        {
            Assert.That(ColorSetSelection.IdForEdit(sourceSetId, "builtin.chocomint", Empty()), Is.EqualTo("builtin.chocomint"));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("user.gone")]
        [TestCase("builtin.gone")]
        public void idが無いか_消されたセットなら_用意したセットの先頭(string id)
        {
            Assert.That(ColorSetSelection.Resolve(id, Empty()), Is.SameAs(BuiltinColorSets.Default));
            Assert.That(ColorSetSelection.Resolve(id, null), Is.SameAs(BuiltinColorSets.Default));
        }
    }
}
