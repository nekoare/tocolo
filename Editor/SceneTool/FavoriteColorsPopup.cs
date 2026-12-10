using Nekoare.ClickRecolor.Editor.Localization;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// お気に入りの色の窓（バーの［お気に入り▼］から開く）。色を押すと今触っている色に入れ、右クリックで外す。
    /// 色の数に上限が無いので、横に折り返して縦に流し、窓の高さを超えたらスクロールする
    /// </summary>
    internal sealed class FavoriteColorsPopup : PopupWindowContent
    {
        private const int Columns = 8;
        private const float SwatchWidth = 30f;
        private const float SwatchHeight = 26f;
        private const float Gap = 2f;
        private const float Pad = 8f;
        private const float NoteHeight = 20f;
        private const float MaxHeight = 320f;
        private const float ScrollbarWidth = 14f;

        private Vector2 _scroll;

        private static float Width => Pad * 2f + Columns * SwatchWidth + (Columns - 1) * Gap + ScrollbarWidth;

        private static int Rows(int count) => Mathf.CeilToInt(count / (float)Columns);

        private static float ContentHeight(int count) =>
            Pad * 2f + (count == 0 ? NoteHeight : Rows(count) * SwatchHeight + (Rows(count) - 1) * Gap);

        public override Vector2 GetWindowSize() =>
            new Vector2(Width, Mathf.Min(ContentHeight(UserColorSetsStore.Get().Favorites.colors.Count), MaxHeight));

        public override void OnOpen()
        {
            // ツールチップを出すため
            if (editorWindow != null) editorWindow.wantsMouseMove = true;
        }

        public override void OnGUI(Rect rect)
        {
            var colors = UserColorSetsStore.Get().Favorites.colors;
            if (colors.Count == 0)
            {
                GUI.Label(new Rect(Pad, Pad, rect.width - Pad * 2f, NoteHeight), Locales.Tr("Scene:ColorBar:FavoritesEmpty"),
                    EditorStyles.centeredGreyMiniLabel);
                return;
            }

            // 押された色は覚えておき、描き終えてから実行する（描いている途中で保存データを書き換えない）
            Color? clicked = null, remove = null;
            var view = new Rect(0f, 0f, rect.width - ScrollbarWidth, ContentHeight(colors.Count));
            _scroll = GUI.BeginScrollView(rect, _scroll, view);
            for (int i = 0; i < colors.Count; i++)
            {
                var color = colors[i];
                var swatch = new Rect(Pad + (i % Columns) * (SwatchWidth + Gap), Pad + (i / Columns) * (SwatchHeight + Gap), SwatchWidth, SwatchHeight);
                // 色見本のボタンより先に見る（ボタンは右ボタンでも押されたことになる）
                if (ColorBarOverlay.IsRightMouseDown(swatch))
                {
                    remove = color;
                    Event.current.Use();
                }
                if (ColorBarOverlay.DrawSwatch(swatch, color, "#" + AvatarColors.Hex(color))) clicked = color;
            }
            GUI.EndScrollView();

            if (clicked.HasValue) ColorBarOverlay.Apply(clicked.Value);
            if (remove.HasValue) ShowRemoveMenu(remove.Value);
        }

        private void ShowRemoveMenu(Color color)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(Locales.Tr("Scene:ColorBar:FavoritesRemove")), false, () =>
            {
                if (!UserColorSetsStore.Update(sets => sets.RemoveColor(UserColorSets.FavoritesId, color))) return;
                SceneView.RepaintAll();
                if (editorWindow != null) editorWindow.Repaint();
            });
            menu.ShowAsContext();
        }
    }
}
