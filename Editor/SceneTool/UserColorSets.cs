using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 自分のセットとお気に入りの中身と、それを書き換える操作。保存先には触らない（読み書きは UserColorSetsStore）。
    /// セットに名前が無いので、画面で見分けられない物は持たない: 色の並びが同じセットは 2 つ作らず、色が無くなったセットは消す
    /// （お気に入りだけは、空でも足す先として残す）
    /// </summary>
    internal sealed class UserColorSets
    {
        internal const int CurrentVersion = 1;
        /// <summary>自分のセットの色の数の上限（バーのプリセットの欄に並べ、当てるときの枠に収めるため）</summary>
        internal const int MaxColors = 12;
        // お気に入りは並べるだけの色なので上限を設けない（ポップアップは折り返して縦に流す）
        private const int MaxFavorites = int.MaxValue;
        internal const int MaxSets = 50;
        internal const string FavoritesId = "user.favorites";
        private const string UserIdPrefix = "user.";

        internal enum AddSetResult { Added, NoColors, Full, SameExists }

        private ColorSet _favorites = new ColorSet(FavoritesId, ColorSetKind.Favorites, new List<Color>());
        private readonly List<ColorSet> _sets = new List<ColorSet>();

        internal ColorSet Favorites => _favorites;
        /// <summary>保存した順</summary>
        internal IReadOnlyList<ColorSet> Sets => _sets;

        // JsonUtility で読み書きする形。version の既定値を CurrentVersion にしない:
        // version の無いデータ（別の形式かもしれない）が今の版として読めてしまう
        [Serializable]
        private sealed class Data
        {
            public int version;
            public List<string> favorites = new List<string>();
            public List<SetData> sets = new List<SetData>();
        }

        [Serializable]
        private sealed class SetData
        {
            public string id;
            public List<string> colors = new List<string>();
        }

        /// <summary>
        /// 保存文字列から読む。空文字・null は空で readable = true。
        /// 壊れた JSON・version が今の版でないデータは空で readable = false（呼ぶ側が元のデータを残せるように伝える）。例外は出さない
        /// </summary>
        internal static UserColorSets Parse(string raw, out bool readable)
        {
            var result = new UserColorSets();
            readable = true;
            if (string.IsNullOrEmpty(raw)) return result;

            Data data;
            try
            {
                data = JsonUtility.FromJson<Data>(raw);
            }
            catch (Exception)
            {
                data = null;
            }
            if (data == null || data.version != CurrentVersion)
            {
                readable = false;
                return result;
            }

            result._favorites = new ColorSet(FavoritesId, ColorSetKind.Favorites, ReadColors(data.favorites, MaxFavorites));
            var seenIds = new HashSet<string>();
            if (data.sets != null)
            {
                foreach (var item in data.sets)
                {
                    if (result._sets.Count >= MaxSets) break;
                    if (item == null || !IsUserSetId(item.id) || seenIds.Contains(item.id)) continue;
                    var colors = ReadColors(item.colors, MaxColors);
                    if (colors.Count == 0) continue;
                    seenIds.Add(item.id);
                    result._sets.Add(new ColorSet(item.id, ColorSetKind.User, colors));
                }
            }
            return result;
        }

        internal string Serialize()
        {
            var data = new Data { version = CurrentVersion, favorites = WriteColors(_favorites.colors) };
            foreach (var set in _sets) data.sets.Add(new SetData { id = set.id, colors = WriteColors(set.colors) });
            return JsonUtility.ToJson(data);
        }

        /// <summary>お気に入りの末尾に足す。同じ色が既にあれば足さずに false（数の上限は無い）</summary>
        internal bool AddFavorite(Color color)
        {
            if (IndexOf(_favorites.colors, color) >= 0) return false;
            var colors = new List<Color>(_favorites.colors) { Normalize(color) };
            _favorites = new ColorSet(FavoritesId, ColorSetKind.Favorites, colors);
            return true;
        }

        /// <summary>お気に入りに color があれば外し、無ければ足す（足すのは AddFavorite と同じ決まり）。変わったら true</summary>
        internal bool ToggleFavorite(Color color) => RemoveColor(FavoritesId, color) || AddFavorite(color);

        /// <summary>RemoveColor でセットごと無くなるか（自分のセットの最後の 1 色を消すとき）。確かめてから消すために使う</summary>
        internal bool RemovingColorDeletesSet(string setId, Color color)
        {
            var set = Find(setId);
            return set != null && set.kind == ColorSetKind.User && set.colors.Count == 1 && IndexOf(set.colors, color) == 0;
        }

        /// <summary>セットから色を 1 つ消す。自分のセットの最後の 1 色を消すと、セットごと無くなる。その色・セットが無ければ false</summary>
        internal bool RemoveColor(string setId, Color color)
        {
            var set = Find(setId);
            if (set == null) return false;
            int index = IndexOf(set.colors, color);
            if (index < 0) return false;
            var colors = new List<Color>(set.colors);
            colors.RemoveAt(index);
            if (set.kind == ColorSetKind.Favorites)
            {
                _favorites = new ColorSet(FavoritesId, ColorSetKind.Favorites, colors);
                return true;
            }
            int at = _sets.IndexOf(set);
            if (colors.Count == 0) _sets.RemoveAt(at);
            else _sets[at] = new ColorSet(set.id, ColorSetKind.User, colors);
            return true;
        }

        /// <summary>色の並びから新しいセットを作って末尾に足す。色の重複を除き、上限で切る。Added のときだけ id が入る</summary>
        internal AddSetResult AddSet(IReadOnlyList<Color> colors, out string id)
        {
            id = null;
            var prepared = Prepare(colors);
            var result = CanAdd(prepared);
            if (result != AddSetResult.Added) return result;
            id = UserIdPrefix + Guid.NewGuid().ToString("N");
            _sets.Add(new ColorSet(id, ColorSetKind.User, prepared));
            return AddSetResult.Added;
        }


        /// <summary>
        /// 自分のセットの色を置き換える（作るときと同じく重複を除き上限で切る）。id と並びの位置は変えない:
        /// 当てた編集はもとのセットを id で覚えているので、作り直すと編集とセットのつながりが切れる。
        /// 無い id・お気に入り・色が無い・同じ色の別のセットがあるときは何もせず false
        /// </summary>
        internal bool ReplaceSet(string id, IReadOnlyList<Color> colors)
        {
            int at = _sets.FindIndex(s => s.id == id);
            if (at < 0) return false;
            var prepared = Prepare(colors);
            if (prepared.Count == 0) return false;
            string sequence = Sequence(prepared);
            for (int i = 0; i < _sets.Count; i++)
            {
                if (i != at && Sequence(_sets[i].colors) == sequence) return false;
            }
            _sets[at] = new ColorSet(id, ColorSetKind.User, prepared);
            return true;
        }

        /// <summary>自分のセットを消す。お気に入り・無い id は false</summary>
        internal bool Delete(string setId)
        {
            int at = _sets.FindIndex(s => s.id == setId);
            if (at < 0) return false;
            _sets.RemoveAt(at);
            return true;
        }

        /// <summary>id のセット（お気に入りも引ける）。無ければ null</summary>
        internal ColorSet Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (id == FavoritesId) return _favorites;
            foreach (var set in _sets)
            {
                if (set.id == id) return set;
            }
            return null;
        }

        private AddSetResult CanAdd(List<Color> prepared)
        {
            if (prepared.Count == 0) return AddSetResult.NoColors;
            string sequence = Sequence(prepared);
            foreach (var set in _sets)
            {
                if (Sequence(set.colors) == sequence) return AddSetResult.SameExists;
            }
            return _sets.Count >= MaxSets ? AddSetResult.Full : AddSetResult.Added;
        }

        private static bool IsUserSetId(string id) =>
            !string.IsNullOrEmpty(id) && id != FavoritesId && id.StartsWith(UserIdPrefix, StringComparison.Ordinal);

        /// <summary>重複を除き、8bit に丸め、上限で切った並び</summary>
        private static List<Color> Prepare(IReadOnlyList<Color> colors, int maxColors = MaxColors)
        {
            var result = new List<Color>();
            if (colors == null) return result;
            var seen = new HashSet<string>();
            foreach (var color in colors)
            {
                if (result.Count >= maxColors) break;
                if (seen.Add(AvatarColors.Hex(color))) result.Add(Normalize(color));
            }
            return result;
        }

        private static List<Color> ReadColors(List<string> hexes, int maxColors)
        {
            var parsed = new List<Color>();
            if (hexes == null) return parsed;
            foreach (var hex in hexes)
            {
                if (!string.IsNullOrEmpty(hex) && ColorUtility.TryParseHtmlString(hex.Trim(), out var color)) parsed.Add(color);
            }
            return Prepare(parsed, maxColors);
        }

        private static List<string> WriteColors(IReadOnlyList<Color> colors)
        {
            var result = new List<string>(colors.Count);
            foreach (var color in colors) result.Add("#" + AvatarColors.Hex(color));
            return result;
        }

        /// <summary>
        /// 8bit の 16 進に丸め、アルファを 1 にした色。
        /// 丸めずに持つと、保存して読み直したあとと色がわずかに違い、同じ色かどうかの判定が保存の前後で変わる
        /// </summary>
        private static Color Normalize(Color color)
        {
            Color32 c = color;
            return new Color32(c.r, c.g, c.b, 255);
        }

        private static int IndexOf(IReadOnlyList<Color> colors, Color color)
        {
            string hex = AvatarColors.Hex(color);
            for (int i = 0; i < colors.Count; i++)
            {
                if (AvatarColors.Hex(colors[i]) == hex) return i;
            }
            return -1;
        }

        private static string Sequence(IReadOnlyList<Color> colors)
        {
            var hexes = new string[colors.Count];
            for (int i = 0; i < colors.Count; i++) hexes[i] = AvatarColors.Hex(colors[i]);
            return string.Join(",", hexes);
        }
    }
}
