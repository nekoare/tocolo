using UnityEditor;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// バーで選んでいる配色セット（PC 単位で覚える）
    /// </summary>
    internal static class ColorSetSelection
    {
        private const string Key = "ClickRecolor.ColorSetSelected";

        private static bool s_loaded;
        private static string s_selectedId;

        /// <summary>選んでいるセットの id。未設定は null</summary>
        internal static string SelectedId
        {
            get
            {
                if (!s_loaded)
                {
                    string stored = EditorPrefs.GetString(Key, string.Empty);
                    s_selectedId = string.IsNullOrEmpty(stored) ? null : stored;
                    s_loaded = true;
                }
                return s_selectedId;
            }
            set
            {
                string id = string.IsNullOrEmpty(value) ? null : value;
                if (SelectedId == id) return;
                s_selectedId = id;
                if (id == null) EditorPrefs.DeleteKey(Key);
                else EditorPrefs.SetString(Key, id);
                SceneView.RepaintAll();
            }
        }

        /// <summary>
        /// プリセットの編集を選んだときに選ぶセットの id: その編集のもとになったセット。
        /// そのセットが消されていれば current のまま（Resolve の戻り先の先頭に切り替わると、編集と関係ない配色が並ぶため）
        /// </summary>
        internal static string IdForEdit(string sourceSetId, string current, UserColorSets user) =>
            FindPreset(sourceSetId, user) != null ? sourceSetId : current;

        /// <summary>
        /// id のセット。id が無い・消されたセット・別の PC で選んだ id なら、用意したセットの先頭
        /// （お気に入りは最初は空なので、戻り先にすると区画が空に見える）
        /// </summary>
        internal static ColorSet Resolve(string id, UserColorSets user) => FindPreset(id, user) ?? BuiltinColorSets.Default;

        /// <summary>
        /// プリセットとして選べるセット。お気に入りは選べない（お気に入りの色は［お気に入り▼］で 1 色ずつ使う物で、
        /// 上限が無いのでプリセットとして並べるとバーが横に伸びる）
        /// </summary>
        private static ColorSet FindPreset(string id, UserColorSets user)
        {
            if (id == UserColorSets.FavoritesId) return null;
            return user?.Find(id) ?? BuiltinColorSets.Find(id);
        }
    }
}
