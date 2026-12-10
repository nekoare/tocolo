using System;
using UnityEditor;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 自分のセットの保存（PC 単位。EditorPrefs に JSON）。
    /// アバターごとにプロジェクトを分けていても同じセットを使えるよう、プロジェクト単位にはしない
    /// </summary>
    internal static class UserColorSetsStore
    {
        internal const string Key = "ClickRecolor.UserColorSets";
        /// <summary>読めなかったデータ（壊れた・新しい版が書いた）を上書きする前に写しておく先</summary>
        internal const string UnreadableBackupKey = "ClickRecolor.UserColorSets.Unreadable";

        // 毎イベントの描画から呼ばれるので、保存文字列が変わったときだけ読み直す。
        // 読んだ物を持ったままにして書いたときだけ捨てる作りにはしない: PC 単位の保存なので別のプロジェクトの Unity も書き、
        // そちらで足した色・消したセットが見えないまま、押しても何も起きないボタンや消せない帯が残る
        private static string s_cachedRaw;
        private static UserColorSets s_cached;

        /// <summary>今の中身。返した物は書き換えない（書き換えは Update で行う）</summary>
        internal static UserColorSets Get()
        {
            string raw = EditorPrefs.GetString(Key, string.Empty);
            if (s_cached == null || raw != s_cachedRaw)
            {
                s_cached = UserColorSets.Parse(raw, out _);
                s_cachedRaw = raw;
            }
            return s_cached;
        }

        /// <summary>保存データから新しく読んだ物に change を掛け、true が返ったら保存する。保存したら true</summary>
        internal static bool Update(Func<UserColorSets, bool> change) => Update(Key, UnreadableBackupKey, change);

        internal static UserColorSets Load(string key, out bool readable) =>
            UserColorSets.Parse(EditorPrefs.GetString(key, string.Empty), out readable);

        /// <summary>
        /// Update の本体（テストから別のキーで呼ぶ）。
        /// 読めなかったデータは、上書きの前に backupKey へ写す: 新しい版が書いたデータを古い版で開いただけで失わないようにする。
        /// 読んだだけでは写さない（change が false なら元のデータに触らない）
        /// </summary>
        internal static bool Update(string key, string backupKey, Func<UserColorSets, bool> change)
        {
            string raw = EditorPrefs.GetString(key, string.Empty);
            var sets = UserColorSets.Parse(raw, out bool readable);
            if (!change(sets)) return false;
            if (!readable) EditorPrefs.SetString(backupKey, raw);
            EditorPrefs.SetString(key, sets.Serialize());
            return true;
        }
    }
}
