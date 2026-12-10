using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 自分のセットとお気に入りの中身（UserColorSets）のテスト。保存先（EditorPrefs）には触らない
    /// </summary>
    public class UserColorSetsTests
    {
        private static readonly Color Red = new Color32(255, 0, 0, 255);
        private static readonly Color Green = new Color32(0, 255, 0, 255);
        private static readonly Color Blue = new Color32(0, 0, 255, 255);

        private static UserColorSets Empty() => UserColorSets.Parse(string.Empty, out _);

        private static List<Color> Distinct(int count, byte blue = 200)
        {
            var list = new List<Color>();
            for (int i = 0; i < count; i++) list.Add(new Color32((byte)(i * 10), 0, blue, 255));
            return list;
        }

        private static List<string> Hexes(ColorSet set) => set.colors.Select(AvatarColors.Hex).ToList();

        [Test]
        public void 自分のセットを置き換えると_idと並びの位置はそのままで色だけ変わる()
        {
            var sets = Empty();
            sets.AddSet(new[] { Red }, out string first);
            sets.AddSet(new[] { Green }, out string second);

            Assert.That(sets.ReplaceSet(first, new[] { Blue, Green, Red }), Is.True);

            Assert.That(sets.Sets.Select(s => s.id), Is.EqualTo(new[] { first, second }));
            Assert.That(Hexes(sets.Sets[0]), Is.EqualTo(new[] { "0000FF", "00FF00", "FF0000" }));
        }

        [Test]
        public void 置き換えは重複を除き12色で切る()
        {
            var sets = Empty();
            sets.AddSet(new[] { Red }, out string id);
            var colors = new List<Color> { Blue, Blue };
            colors.AddRange(Distinct(20));

            sets.ReplaceSet(id, colors);

            Assert.That(sets.Find(id).colors.Count, Is.EqualTo(UserColorSets.MaxColors));
            Assert.That(Hexes(sets.Find(id)).Count(h => h == "0000FF"), Is.EqualTo(1));
        }

        [Test]
        public void 無いidやお気に入りや空の色では置き換えない()
        {
            var sets = Empty();
            sets.AddSet(new[] { Red }, out string id);

            Assert.That(sets.ReplaceSet("user.none", new[] { Blue }), Is.False);
            Assert.That(sets.ReplaceSet(UserColorSets.FavoritesId, new[] { Blue }), Is.False);
            Assert.That(sets.ReplaceSet(id, new Color[0]), Is.False);
            Assert.That(Hexes(sets.Find(id)), Is.EqualTo(new[] { "FF0000" }));
            Assert.That(sets.Favorites.colors, Is.Empty);
        }

        [Test]
        public void 同じ色の別のセットがあれば置き換えない_自分と同じ色なら置き換える()
        {
            var sets = Empty();
            sets.AddSet(new[] { Red }, out string first);
            sets.AddSet(new[] { Green }, out string second);

            Assert.That(sets.ReplaceSet(second, new[] { Red }), Is.False);
            Assert.That(sets.ReplaceSet(second, new[] { Green }), Is.True);
        }

        [Test]
        public void 空のデータは_お気に入りが空でセットも無い()
        {
            foreach (var raw in new[] { string.Empty, null })
            {
                var sets = UserColorSets.Parse(raw, out bool readable);

                Assert.That(readable, Is.True);
                Assert.That(sets.Favorites.colors.Count, Is.EqualTo(0));
                Assert.That(sets.Favorites.kind, Is.EqualTo(ColorSetKind.Favorites));
                Assert.That(sets.Favorites.id, Is.EqualTo(UserColorSets.FavoritesId));
                Assert.That(sets.Sets.Count, Is.EqualTo(0));
            }
        }

        [Test]
        public void 保存して読み直すと同じ内容になる()
        {
            var sets = Empty();
            sets.AddFavorite(Red);
            sets.AddFavorite(Blue);
            sets.AddSet(new[] { Red, Green }, out string first);
            sets.AddSet(new[] { Blue, Green, Red }, out string second);

            var loaded = UserColorSets.Parse(sets.Serialize(), out bool readable);

            Assert.That(readable, Is.True);
            Assert.That(Hexes(loaded.Favorites), Is.EqualTo(new[] { "FF0000", "0000FF" }));
            Assert.That(loaded.Sets.Select(s => s.id), Is.EqualTo(new[] { first, second }));
            Assert.That(Hexes(loaded.Sets[0]), Is.EqualTo(new[] { "FF0000", "00FF00" }));
            Assert.That(Hexes(loaded.Sets[1]), Is.EqualTo(new[] { "0000FF", "00FF00", "FF0000" }));
            Assert.That(loaded.Sets[0].kind, Is.EqualTo(ColorSetKind.User));
        }

        [TestCase("{broken")]
        [TestCase("123")]
        [TestCase("[]")]
        public void 壊れたデータは空として読み_読めなかったと伝える(string raw)
        {
            UserColorSets sets = null;
            bool readable = true;

            Assert.DoesNotThrow(() => sets = UserColorSets.Parse(raw, out readable));

            Assert.That(readable, Is.False);
            Assert.That(sets.Favorites.colors.Count, Is.EqualTo(0));
            Assert.That(sets.Sets.Count, Is.EqualTo(0));
        }

        [Test]
        public void 知らないversionは空として読み_読めなかったと伝える()
        {
            var sets = UserColorSets.Parse("{\"version\":2,\"favorites\":[\"#FF0000\"],\"sets\":[]}", out bool readable);

            Assert.That(readable, Is.False);
            Assert.That(sets.Favorites.colors.Count, Is.EqualTo(0));
        }

        [Test]
        public void versionが無いデータも_読めなかったと伝える()
        {
            var sets = UserColorSets.Parse("{\"favorites\":[\"#FF0000\"]}", out bool readable);

            Assert.That(readable, Is.False);
            Assert.That(sets.Favorites.colors.Count, Is.EqualTo(0));
        }

        [Test]
        public void お気に入りに色を足せる()
        {
            var sets = Empty();
            sets.AddFavorite(Blue);

            Assert.That(sets.AddFavorite(Red), Is.True);

            Assert.That(Hexes(sets.Favorites), Is.EqualTo(new[] { "0000FF", "FF0000" }));
        }

        [Test]
        public void お気に入りに同じ16進の色は足さない()
        {
            var sets = Empty();
            sets.AddFavorite(Red);

            Assert.That(sets.AddFavorite(new Color(1f, 0.001f, 0f)), Is.False);

            Assert.That(sets.Favorites.colors.Count, Is.EqualTo(1));
        }

        [Test]
        public void お気に入りの色の数に上限は無い()
        {
            var sets = Empty();
            foreach (var c in Distinct(30)) Assert.That(sets.AddFavorite(c), Is.True);

            Assert.That(sets.Favorites.colors.Count, Is.EqualTo(30));
        }

        [Test]
        public void お気に入りの切り替えは_無い色を足し_ある色を外す()
        {
            var sets = Empty();
            sets.AddFavorite(Blue);

            Assert.That(sets.ToggleFavorite(Red), Is.True);
            Assert.That(Hexes(sets.Favorites), Is.EqualTo(new[] { "0000FF", "FF0000" }));

            Assert.That(sets.ToggleFavorite(Red), Is.True);
            Assert.That(Hexes(sets.Favorites), Is.EqualTo(new[] { "0000FF" }));
        }

        [Test]
        public void セットから色を1つ消せる()
        {
            var sets = Empty();
            sets.AddFavorite(Red);
            sets.AddFavorite(Blue);
            sets.AddSet(new[] { Red, Green, Blue }, out string id);

            Assert.That(sets.RemoveColor(UserColorSets.FavoritesId, Red), Is.True);
            Assert.That(sets.RemoveColor(id, Green), Is.True);
            Assert.That(sets.RemoveColor(id, Green), Is.False);
            Assert.That(sets.RemoveColor("user.none", Red), Is.False);

            Assert.That(Hexes(sets.Favorites), Is.EqualTo(new[] { "0000FF" }));
            Assert.That(Hexes(sets.Find(id)), Is.EqualTo(new[] { "FF0000", "0000FF" }));
        }

        [Test]
        public void お気に入りは色を全部消しても残る()
        {
            var sets = Empty();
            sets.AddFavorite(Red);

            sets.RemoveColor(UserColorSets.FavoritesId, Red);

            Assert.That(sets.Favorites.colors.Count, Is.EqualTo(0));
            Assert.That(sets.Find(UserColorSets.FavoritesId), Is.Not.Null);
        }

        [Test]
        public void 色を消すとセットごと無くなるのは_自分のセットの最後の1色を消すときだけ()
        {
            var sets = Empty();
            sets.AddFavorite(Red);
            sets.AddSet(new[] { Red }, out string single);
            sets.AddSet(new[] { Red, Blue }, out string two);

            Assert.That(sets.RemovingColorDeletesSet(single, Red), Is.True);
            Assert.That(sets.RemovingColorDeletesSet(single, Blue), Is.False, "入っていない色は消えないので残る");
            Assert.That(sets.RemovingColorDeletesSet(two, Red), Is.False);
            Assert.That(sets.RemovingColorDeletesSet(UserColorSets.FavoritesId, Red), Is.False, "お気に入りは空でも残る");
            Assert.That(sets.RemovingColorDeletesSet("user.none", Red), Is.False);
        }

        [Test]
        public void 自分のセットは最後の色を消すと無くなる()
        {
            var sets = Empty();
            sets.AddSet(new[] { Red }, out string id);
            sets.AddSet(new[] { Blue }, out string other);

            Assert.That(sets.RemoveColor(id, Red), Is.True);

            Assert.That(sets.Find(id), Is.Null);
            Assert.That(sets.Sets.Select(s => s.id), Is.EqualTo(new[] { other }));
        }

        [Test]
        public void 色の並びからセットを作れる()
        {
            var sets = Empty();
            sets.AddSet(new[] { Blue }, out _);

            var result = sets.AddSet(new[] { Red, Green, Blue }, out string id);

            Assert.That(result, Is.EqualTo(UserColorSets.AddSetResult.Added));
            Assert.That(id, Does.StartWith("user."));
            Assert.That(id, Is.Not.EqualTo(UserColorSets.FavoritesId));
            Assert.That(sets.Sets[sets.Sets.Count - 1].id, Is.EqualTo(id));
            Assert.That(Hexes(sets.Find(id)), Is.EqualTo(new[] { "FF0000", "00FF00", "0000FF" }));
        }

        [Test]
        public void セットを作るときは色の重複を除き12色で切る()
        {
            var colors = Distinct(13);
            colors.Insert(1, colors[0]);
            var sets = Empty();

            sets.AddSet(colors, out string id);

            var made = sets.Find(id);
            Assert.That(made.colors.Count, Is.EqualTo(12));
            Assert.That(Hexes(made).Distinct().Count(), Is.EqualTo(12));
        }

        [Test]
        public void セットの色はアルファを1にして持つ()
        {
            var sets = Empty();

            sets.AddSet(new[] { new Color(1f, 0f, 0f, 0.2f) }, out string id);
            sets.AddFavorite(new Color(0f, 0f, 1f, 0f));

            Assert.That(sets.Find(id).colors[0].a, Is.EqualTo(1f));
            Assert.That(sets.Favorites.colors[0].a, Is.EqualTo(1f));
        }

        [Test]
        public void 色が無ければセットを作らない()
        {
            var sets = Empty();

            Assert.That(sets.AddSet(new Color[0], out string id), Is.EqualTo(UserColorSets.AddSetResult.NoColors));
            Assert.That(id, Is.Null);
            Assert.That(sets.AddSet(null, out id), Is.EqualTo(UserColorSets.AddSetResult.NoColors));
            Assert.That(sets.Sets.Count, Is.EqualTo(0));
        }

        [Test]
        public void セットは50個まで()
        {
            var sets = Empty();
            for (int i = 0; i < 50; i++)
            {
                Assert.That(sets.AddSet(new Color[] { new Color32((byte)i, 10, 10, 255) }, out _), Is.EqualTo(UserColorSets.AddSetResult.Added));
            }

            Assert.That(sets.AddSet(new[] { Green }, out string id), Is.EqualTo(UserColorSets.AddSetResult.Full));
            Assert.That(id, Is.Null);
            Assert.That(sets.Sets.Count, Is.EqualTo(50));
        }

        [Test]
        public void 色の並びが同じセットは2つ作らない()
        {
            var sets = Empty();
            sets.AddSet(new[] { Red, Green, Blue }, out _);

            Assert.That(sets.AddSet(new[] { Red, Green, Blue }, out string id), Is.EqualTo(UserColorSets.AddSetResult.SameExists));
            Assert.That(id, Is.Null);
            Assert.That(sets.Sets.Count, Is.EqualTo(1));
            Assert.That(sets.AddSet(new[] { Blue, Green, Red }, out _), Is.EqualTo(UserColorSets.AddSetResult.Added));
        }

        [Test]
        public void セットを消せる_お気に入りは消せない()
        {
            var sets = Empty();
            sets.AddSet(new[] { Red }, out string id);

            Assert.That(sets.Delete(id), Is.True);
            Assert.That(sets.Delete(id), Is.False);
            Assert.That(sets.Delete(UserColorSets.FavoritesId), Is.False);

            Assert.That(sets.Sets.Count, Is.EqualTo(0));
            Assert.That(sets.Find(UserColorSets.FavoritesId), Is.Not.Null);
        }

        [Test]
        public void 読むときに_読めない色と重複した色を除く()
        {
            var sets = UserColorSets.Parse(
                "{\"version\":1,\"favorites\":[\"#FF0000\",\"xyz\",\"#ff0000\",\"#00FF00\"],"
                + "\"sets\":[{\"id\":\"user.a\",\"colors\":[\"#FF0000\",\"xyz\",\"#ff0000\",\"#00FF00\"]}]}", out bool readable);

            Assert.That(readable, Is.True);
            Assert.That(Hexes(sets.Favorites), Is.EqualTo(new[] { "FF0000", "00FF00" }));
            Assert.That(Hexes(sets.Find("user.a")), Is.EqualTo(new[] { "FF0000", "00FF00" }));
        }

        [Test]
        public void 読むときに_idが重なるセットは最初の1つだけ残す()
        {
            var sets = UserColorSets.Parse(
                "{\"version\":1,\"favorites\":[],\"sets\":["
                + "{\"id\":\"user.a\",\"colors\":[\"#FF0000\"]},{\"id\":\"user.a\",\"colors\":[\"#00FF00\"]}]}", out _);

            Assert.That(sets.Sets.Count, Is.EqualTo(1));
            Assert.That(Hexes(sets.Sets[0]), Is.EqualTo(new[] { "FF0000" }));
        }

        [Test]
        public void 読むときに_色の無いセットと同じidのセットがあれば_色のあるほうを残す()
        {
            var sets = UserColorSets.Parse(
                "{\"version\":1,\"favorites\":[],\"sets\":["
                + "{\"id\":\"user.a\",\"colors\":[]},{\"id\":\"user.a\",\"colors\":[\"#00FF00\"]}]}", out _);

            Assert.That(sets.Sets.Count, Is.EqualTo(1));
            Assert.That(Hexes(sets.Sets[0]), Is.EqualTo(new[] { "00FF00" }));
        }

        [Test]
        public void 読むときに_使えないidのセットは捨てる()
        {
            var sets = UserColorSets.Parse(
                "{\"version\":1,\"favorites\":[],\"sets\":["
                + "{\"id\":\"\",\"colors\":[\"#FF0000\"]},{\"id\":\"builtin.x\",\"colors\":[\"#FF0000\"]},"
                + "{\"id\":\"user.favorites\",\"colors\":[\"#FF0000\"]},{\"id\":\"user.ok\",\"colors\":[\"#FF0000\"]}]}", out _);

            Assert.That(sets.Sets.Select(s => s.id), Is.EqualTo(new[] { "user.ok" }));
            Assert.That(sets.Favorites.colors.Count, Is.EqualTo(0));
        }

        [Test]
        public void 読むときに_色の無いセットは捨てる()
        {
            var sets = UserColorSets.Parse(
                "{\"version\":1,\"favorites\":[],\"sets\":["
                + "{\"id\":\"user.a\",\"colors\":[]},{\"id\":\"user.b\",\"colors\":[\"xyz\"]}]}", out bool readable);

            Assert.That(readable, Is.True);
            Assert.That(sets.Sets.Count, Is.EqualTo(0));
        }

        [Test]
        public void 読むときに_上限を超えたセットは捨て_お気に入りの色は全部残す()
        {
            var sets = Empty();
            for (int i = 0; i < 50; i++) sets.AddSet(new Color[] { new Color32((byte)i, 10, 10, 255) }, out _);
            string raw = sets.Serialize();
            // 51 個目のセットと、13 色のお気に入りを手で足したデータ
            raw = raw.Replace("\"sets\":[", "\"sets\":[{\"id\":\"user.extra\",\"colors\":[\"#123456\"]},");
            string manyColors = string.Join(",", Distinct(13).Select(c => "\"#" + AvatarColors.Hex(c) + "\""));
            raw = raw.Replace("\"favorites\":[]", "\"favorites\":[" + manyColors + "]");

            var loaded = UserColorSets.Parse(raw, out bool readable);

            Assert.That(readable, Is.True);
            Assert.That(loaded.Sets.Count, Is.EqualTo(50));
            Assert.That(loaded.Favorites.colors.Count, Is.EqualTo(13));
        }
    }
}
