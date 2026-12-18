using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Localization;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// プリセットを選ぶ窓。用意したセットと自分のセットを色の帯で並べ、帯を押すと選ぶ。
    /// セットに名前が無いので、一覧にせず帯を一度に見せる（見比べて選べることが要点）
    /// </summary>
    internal sealed class ColorSetPickerPopup : PopupWindowContent
    {
        private const float Width = 340f;
        private const float MaxHeight = 480f;
        private const float Pad = 8f;
        private const int Columns = 3;
        /// <summary>帯のあいだ。選んでいる帯の枠（外へ 3px）が隣に掛からないだけでは足りない: 詰めると、どこまでが 1 組かを数えないと分からない</summary>
        private const float ColumnGap = 14f;
        private const float BandHeight = 18f;
        private const float RowStep = 25f;
        /// <summary>広い順に並んだ帯で、色の幅を左隣の何倍にするか。4 色でおよそ 46:28:16:10 になる</summary>
        private const float NarrowerBy = 0.6f;
        private const float HeadingHeight = 18f;
        private const float SectionGap = 8f;
        private const float ScrollbarWidth = 14f;
        /// <summary>自分のプリセットを選んでいる間だけ出す［直す］［消す］の行の高さ</summary>
        private const float ActionsHeight = 22f;

        /// <summary>適用先が空のときだけ出す、適用先の入れ方の案内の高さ（2 行）</summary>
        private const float HintHeight = 30f;

        private Vector2 _scroll;

        // 適用先が空だと、配色を選んでも窓が閉じるだけで何も変わらず、次に何をするか分からない
        private static float HintSpace()
        {
            ToolSession.TryGetActiveRoot(out var root);
            return PresetRangeField.Alive(ToolSession.PresetTargets, root).Count == 0 ? HintHeight + SectionGap : 0f;
        }

        public override Vector2 GetWindowSize()
        {
            var user = UserColorSetsStore.Get();
            return new Vector2(Width, Mathf.Min(ContentHeight(user) + (SelectedUserSet(user) != null ? ActionsHeight : 0f), MaxHeight));
        }

        /// <summary>選んでいるのが自分のプリセットならその id（用意したプリセットは直せない・消せない）</summary>
        private static string SelectedUserSet(UserColorSets user)
        {
            string id = ColorSetSelection.Resolve(ColorSetSelection.SelectedId, user).id;
            var set = user.Find(id);
            return set != null && set.kind == ColorSetKind.User ? id : null;
        }

        public override void OnOpen()
        {
            // ツールチップを出すため
            if (editorWindow != null) editorWindow.wantsMouseMove = true;
        }

        private static int BuiltinRows => Mathf.CeilToInt(BuiltinColorSets.All.Count / (float)Columns);

        /// <summary>自分のプリセットの行の数。最後に［プリセットを作る］を 1 つ並べる分を足す</summary>
        private static int UserRows(UserColorSets user) => Mathf.CeilToInt((user.Sets.Count + 1) / (float)Columns);

        /// <summary>区画の上端 top から数えた column 列目・row 行目の帯の場所</summary>
        private static Rect CellRect(int column, int row, float top, float bandWidth) =>
            new Rect(Pad + column * (bandWidth + ColumnGap), top + row * RowStep, bandWidth, BandHeight);

        private static float ContentHeight(UserColorSets user) =>
            Pad + HintSpace() + HeadingHeight + BuiltinRows * RowStep
            + SectionGap + HeadingHeight + UserRows(user) * RowStep
            + Pad;

        public override void OnGUI(Rect rect)
        {
            var user = UserColorSetsStore.Get();
            string selectedId = ColorSetSelection.Resolve(ColorSetSelection.SelectedId, user).id;

            float contentHeight = ContentHeight(user);
            string selectedUser = SelectedUserSet(user);
            // ［直す］［消す］はスクロールの外の下に置く（自分のプリセットが多くても、いつも見える所に）
            if (selectedUser != null) rect = new Rect(rect.x, rect.y, rect.width, rect.height - ActionsHeight);
            float viewWidth = rect.width - (contentHeight > rect.height ? ScrollbarWidth : 0f);
            float bandWidth = (viewWidth - Pad * 2f - ColumnGap * (Columns - 1)) / Columns;

            // 押された操作は覚えておき、描き終えてから実行する（描いている途中で保存データを書き換えない）
            string selectId = null;

            _scroll = GUI.BeginScrollView(rect, _scroll, new Rect(0f, 0f, viewWidth, contentHeight));
            float y = Pad;
            float hintSpace = HintSpace();
            if (hintSpace > 0f)
            {
                GUI.Label(new Rect(Pad, y, viewWidth - Pad * 2f, HintHeight), Locales.Tr("ColorSet:Picker:NoRangeHint"), EditorStyles.wordWrappedMiniLabel);
                y += hintSpace;
            }

            GUI.Label(new Rect(Pad, y, viewWidth - Pad * 2f, HeadingHeight), Locales.Tr("ColorSet:Picker:Builtin"), EditorStyles.miniBoldLabel);
            y += HeadingHeight;
            // 列ごとに上から下へ並べる（表の順で、似た雰囲気の組が縦に続く）
            int rows = BuiltinRows;
            for (int i = 0; i < BuiltinColorSets.All.Count; i++)
            {
                var set = BuiltinColorSets.All[i];
                var band = CellRect(i / rows, i % rows, y, bandWidth);
                if (DrawBand(band, set.colors, set.id == selectedId, widestFirst: true)) selectId = set.id;
            }
            y += rows * RowStep + SectionGap;

            GUI.Label(new Rect(Pad, y, viewWidth - Pad * 2f, HeadingHeight), Locales.Tr("ColorSet:Picker:Mine"), EditorStyles.miniBoldLabel);
            y += HeadingHeight;
            for (int i = 0; i < user.Sets.Count; i++)
            {
                var set = user.Sets[i];
                var band = CellRect(i % Columns, i / Columns, y, bandWidth);
                // 帯のボタンより先に見る（ボタンは右ボタンでも押されたことになる）
                if (ColorBarOverlay.IsRightMouseDown(band)) ShowSetMenu(set.id);
                if (DrawBand(band, set.colors, set.id == selectedId, widestFirst: false)) selectId = set.id;
            }
            // 自分のプリセットの続きに、帯と同じ大きさで並べる（作った帯がこの場所に増えていくことが分かるように）
            int next = user.Sets.Count;
            var makeRect = CellRect(next % Columns, next / Columns, y, bandWidth);
            bool makeNew = false;
            if (user.Sets.Count >= UserColorSets.MaxSets)
            {
                // 無効にしたボタンはツールチップが出ないことがあるので、押せない理由はツールチップ付きの薄いラベルで出す
                GUI.Label(makeRect, new GUIContent(Locales.Tr("ColorSet:Picker:New"), Locales.Tr("ColorSet:Picker:SetsFull")), EditorStyles.centeredGreyMiniLabel);
            }
            else
            {
                makeNew = GUI.Button(makeRect, new GUIContent(Locales.Tr("ColorSet:Picker:New"), Locales.Tr("ColorSet:Picker:NewTooltip")), EditorStyles.miniButton);
            }
            GUI.EndScrollView();

            // 右クリックのメニューと同じ操作。右クリックを知らなくても直せる・消せるように
            bool editSelected = false, deleteSelected = false;
            if (selectedUser != null)
            {
                float buttonWidth = (rect.width - Pad * 3f) / 2f;
                float buttonY = rect.yMax + (ActionsHeight - 18f) * 0.5f;
                editSelected = GUI.Button(new Rect(Pad, buttonY, buttonWidth, 18f), Locales.Tr("ColorSet:Picker:Edit"), EditorStyles.miniButton);
                deleteSelected = GUI.Button(new Rect(Pad * 2f + buttonWidth, buttonY, buttonWidth, 18f), Locales.Tr("ColorSet:Picker:Delete"), EditorStyles.miniButton);
            }
            if (editSelected)
            {
                editorWindow.Close();
                PresetMakerWindow.OpenEdit(selectedUser);
                GUIUtility.ExitGUI();
            }
            if (deleteSelected)
            {
                // 確かめるダイアログを出すとこの窓は閉じることがある（外をクリックしたことになる）ので、窓の後始末は先に済ませる
                editorWindow.Close();
                if (ConfirmDeleteSet() && UserColorSetsStore.Update(sets => sets.Delete(selectedUser))) SceneView.RepaintAll();
                GUIUtility.ExitGUI();
            }

            if (makeNew)
            {
                editorWindow.Close();
                PresetMakerWindow.OpenNew();
                GUIUtility.ExitGUI();
            }
            if (selectId != null)
            {
                ColorSetSelection.SelectedId = selectId;
                // 適用先が入っていれば選んだ時点で当てる（ずらさずに。選び直すと最初の当てはめ方に戻る）。適用先が空なら選ぶだけ
                ColorBarOverlay.ApplyPreset(SceneView.lastActiveSceneView, rotate: false);
                SceneView.RepaintAll();
                editorWindow.Close();
                GUIUtility.ExitGUI();
            }
            if (Event.current.type == EventType.MouseMove) editorWindow.Repaint();
        }

        /// <summary>
        /// 色の帯を描き、左ボタンで押されたら true。
        /// widestFirst は、色が広い面の順に並んでいるセットだけ true にする（用意したセット）。
        /// 自分のセットとおすすめでは false にする: 並びが編集や足した順で、先頭を広く描くと広い面の色に見えてしまう
        /// </summary>
        internal static bool DrawBand(Rect rect, IReadOnlyList<Color> colors, bool selected, bool widestFirst)
        {
            if (Event.current.type == EventType.Repaint)
            {
                if (selected) DrawSelectionFrame(rect);
                var edges = BandEdges(colors.Count, rect.width, widestFirst);
                for (int i = 0; i < colors.Count; i++)
                {
                    var c = colors[i];
                    EditorGUI.DrawRect(new Rect(rect.x + edges[i], rect.y, edges[i + 1] - edges[i], rect.height), new Color(c.r, c.g, c.b, 1f));
                }
            }
            return GUI.Button(rect, GUIContent.none, GUIStyle.none) && Event.current.button == 0;
        }

        /// <summary>
        /// 帯の中の色の区切り（帯の左端からの位置。count + 1 個）。widestFirst なら左の色ほど広く、そうでなければ同じ幅。
        /// 幅ではなく区切りを丸める（幅を丸めると、色のあいだに隙間や重なりが出る）。右端は丸めない（帯の枠とずれる）
        /// </summary>
        internal static float[] BandEdges(int count, float width, bool widestFirst)
        {
            var edges = new float[Mathf.Max(count, 0) + 1];
            if (count <= 0) return edges;
            float total = 0f, share = 1f;
            for (int i = 0; i < count; i++, share *= widestFirst ? NarrowerBy : 1f) total += share;
            float sum = 0f;
            share = 1f;
            for (int i = 1; i < count; i++, share *= widestFirst ? NarrowerBy : 1f)
            {
                sum += share;
                edges[i] = Mathf.Round(width * sum / total);
            }
            edges[count] = width;
            return edges;
        }

        /// <summary>
        /// 選んでいる帯の枠。白い枠の外に暗い線を重ねる（白だけだと明るい帯で、暗い線だけだと暗い帯で見えない）
        /// </summary>
        private static void DrawSelectionFrame(Rect rect)
        {
            EditorGUI.DrawRect(new Rect(rect.x - 3f, rect.y - 3f, rect.width + 6f, rect.height + 6f), new Color(0.1f, 0.1f, 0.1f, 1f));
            EditorGUI.DrawRect(new Rect(rect.x - 2f, rect.y - 2f, rect.width + 4f, rect.height + 4f), Color.white);
        }


        /// <summary>
        /// 自分のプリセットを消してよいか聞く。Undo にしないのは、保存先が EditorPrefs で Unity の取り消しに載らないため
        /// </summary>
        internal static bool ConfirmDeleteSet() =>
            EditorUtility.DisplayDialog(Locales.Tr("ColorSet:DeleteConfirm:Title"), Locales.Tr("ColorSet:DeleteConfirm:Message"),
                Locales.Tr("ColorSet:DeleteConfirm:Ok"), Locales.Tr("ColorSet:DeleteConfirm:Cancel"));

        private void ShowSetMenu(string setId)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(Locales.Tr("ColorSet:Picker:Edit")), false, () =>
            {
                if (editorWindow != null) editorWindow.Close();
                PresetMakerWindow.OpenEdit(setId);
            });
            menu.AddItem(new GUIContent(Locales.Tr("ColorSet:Picker:Delete")), false, () =>
            {
                if (!ConfirmDeleteSet() || !UserColorSetsStore.Update(sets => sets.Delete(setId))) return;
                SceneView.RepaintAll();
                // メニューを選ぶあいだに窓が閉じていることがある
                if (editorWindow != null) editorWindow.Repaint();
            });
            menu.ShowAsContext();
            Event.current.Use();
        }
    }
}
