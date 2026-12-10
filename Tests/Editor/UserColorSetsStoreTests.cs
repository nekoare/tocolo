using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 自分のセットの保存（UserColorSetsStore）のテスト。本物のキーに触らないよう、テスト用のキーで本体を呼ぶ
    /// </summary>
    public class UserColorSetsStoreTests
    {
        private const string Key = "ClickRecolor.Tests.UserColorSets";
        private const string BackupKey = "ClickRecolor.Tests.UserColorSets.Unreadable";
        private static readonly Color Red = new Color32(255, 0, 0, 255);
        private static readonly Color Blue = new Color32(0, 0, 255, 255);

        [SetUp]
        public void SetUp() => DeleteKeys();

        [TearDown]
        public void TearDown() => DeleteKeys();

        private static void DeleteKeys()
        {
            EditorPrefs.DeleteKey(Key);
            EditorPrefs.DeleteKey(BackupKey);
        }

        [Test]
        public void 何も保存していなければ空を返す()
        {
            var sets = UserColorSetsStore.Load(Key, out bool readable);

            Assert.That(readable, Is.True);
            Assert.That(sets.Favorites.colors.Count, Is.EqualTo(0));
            Assert.That(sets.Sets.Count, Is.EqualTo(0));
        }

        [Test]
        public void Update_で変えた内容が_読み直しても残る()
        {
            Assert.That(UserColorSetsStore.Update(Key, BackupKey, s => s.AddFavorite(Red)), Is.True);

            var loaded = UserColorSetsStore.Load(Key, out bool readable);
            Assert.That(readable, Is.True);
            Assert.That(loaded.Favorites.colors.Count, Is.EqualTo(1));
            Assert.That(AvatarColors.Hex(loaded.Favorites.colors[0]), Is.EqualTo("FF0000"));
        }

        [Test]
        public void change_がfalseを返したら保存しない()
        {
            Assert.That(UserColorSetsStore.Update(Key, BackupKey, s => false), Is.False);

            Assert.That(EditorPrefs.HasKey(Key), Is.False);
        }

        [Test]
        public void 壊れたデータを読んでも元のデータを書き換えない()
        {
            EditorPrefs.SetString(Key, "{broken");

            var sets = UserColorSetsStore.Load(Key, out bool readable);

            Assert.That(readable, Is.False);
            Assert.That(sets.Sets.Count, Is.EqualTo(0));
            Assert.That(EditorPrefs.GetString(Key), Is.EqualTo("{broken"));
            Assert.That(EditorPrefs.HasKey(BackupKey), Is.False);
        }

        [Test]
        public void 読めなかったデータは_上書きの前に別のキーへ写す()
        {
            EditorPrefs.SetString(Key, "{broken");

            Assert.That(UserColorSetsStore.Update(Key, BackupKey, s => s.AddFavorite(Red)), Is.True);

            Assert.That(EditorPrefs.GetString(BackupKey), Is.EqualTo("{broken"));
            var loaded = UserColorSetsStore.Load(Key, out bool readable);
            Assert.That(readable, Is.True);
            Assert.That(loaded.Favorites.colors.Count, Is.EqualTo(1));
        }

        [Test]
        public void 読めなかったデータでも_changeがfalseなら何も書かない()
        {
            EditorPrefs.SetString(Key, "{broken");

            Assert.That(UserColorSetsStore.Update(Key, BackupKey, s => false), Is.False);

            Assert.That(EditorPrefs.GetString(Key), Is.EqualTo("{broken"));
            Assert.That(EditorPrefs.HasKey(BackupKey), Is.False);
        }

        [Test]
        public void 読めるデータを上書きするときは写しを作らない()
        {
            UserColorSetsStore.Update(Key, BackupKey, s => s.AddFavorite(Red));
            UserColorSetsStore.Update(Key, BackupKey, s => s.AddFavorite(Blue));

            Assert.That(EditorPrefs.HasKey(BackupKey), Is.False);
            Assert.That(UserColorSetsStore.Load(Key, out _).Favorites.colors.Count, Is.EqualTo(2));
        }
    }
}
