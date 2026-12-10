using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Preset;
using Nekoare.ClickRecolor.Editor.Localization;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 色バーの［適用先］を押すと開く一覧。入っている物を並べ、× で 1 つずつ外し、［全部外す］で空にする。
    /// 足すのは［適用先］のボタンへのドラッグだけ: この窓は外をクリックすると閉じるので、Hierarchy で物を掴んだ時点で閉じてしまい、
    /// 窓の中へは落とせない
    /// </summary>
    internal sealed class PresetRangePopup : PopupWindowContent
    {
        private const float Width = 240f;
        private const float MaxHeight = 320f;
        private const float Pad = 6f;
        private const float RowHeight = 18f;
        private const float RemoveWidth = 18f;
        private const float NoteHeight = 30f;
        private const float ButtonHeight = 20f;
        private const float Gap = 4f;

        private Vector2 _scroll;
        private static GUIStyle s_noteStyle;
        private static GUIStyle s_removeStyle;

        private static List<GameObject> Range()
        {
            ToolSession.TryGetActiveRoot(out var root);
            return PresetRangeField.Alive(ToolSession.PresetTargets, root);
        }

        private static float RowsHeight(int count) => Mathf.Max(1, count) * RowHeight;

        public override Vector2 GetWindowSize() =>
            new Vector2(Width, Mathf.Min(Pad + RowsHeight(Range().Count) + Gap + NoteHeight + Gap + ButtonHeight + Pad, MaxHeight));

        public override void OnGUI(Rect rect)
        {
            if (s_noteStyle == null) s_noteStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
            if (s_removeStyle == null) s_removeStyle = new GUIStyle(EditorStyles.miniButton) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0) };

            var range = Range();
            float bottomHeight = Gap + NoteHeight + Gap + ButtonHeight + Pad;
            var listRect = new Rect(Pad, Pad, rect.width - Pad * 2f, rect.height - Pad - bottomHeight);
            var viewRect = new Rect(0f, 0f, listRect.width - (RowsHeight(range.Count) > listRect.height ? 14f : 0f), RowsHeight(range.Count));

            GameObject removed = null;
            _scroll = GUI.BeginScrollView(listRect, _scroll, viewRect);
            if (range.Count == 0)
            {
                GUI.Label(new Rect(0f, 0f, viewRect.width, RowHeight), Locales.Tr("Scene:ColorBar:RangeListEmpty"), EditorStyles.centeredGreyMiniLabel);
            }
            for (int i = 0; i < range.Count; i++)
            {
                var row = new Rect(0f, i * RowHeight, viewRect.width, RowHeight);
                var nameRect = new Rect(row.x, row.y, row.width - RemoveWidth - Gap, row.height);
                // 名前を押したら Hierarchy で場所を光らせる（どれのことか分かるように）
                if (GUI.Button(nameRect, range[i].name, EditorStyles.label)) EditorGUIUtility.PingObject(range[i]);
                var removeRect = new Rect(row.xMax - RemoveWidth, row.y + 1f, RemoveWidth, row.height - 2f);
                if (GUI.Button(removeRect, new GUIContent("×", Locales.Tr("Scene:ColorBar:RangeRemove")), s_removeStyle) && Event.current.button == 0)
                {
                    removed = range[i];
                }
            }
            GUI.EndScrollView();

            float y = listRect.yMax + Gap;
            GUI.Label(new Rect(Pad, y, rect.width - Pad * 2f, NoteHeight), Locales.Tr("Scene:ColorBar:RangeAddHint"), s_noteStyle);
            y += NoteHeight + Gap;
            bool clearAll;
            using (new EditorGUI.DisabledScope(range.Count == 0))
            {
                clearAll = GUI.Button(new Rect(Pad, y, rect.width - Pad * 2f, ButtonHeight), Locales.Tr("Scene:ColorBar:RangeClear"));
            }

            // 並びを描き終えてから書き換える
            if (removed != null)
            {
                range.Remove(removed);
                RemoveFromRange(range);
            }
            if (clearAll)
            {
                RemoveFromRange(new List<GameObject>());
                editorWindow.Close();
                GUIUtility.ExitGUI();
            }
        }

        /// <summary>
        /// 適用先から物を外す。前に当てたプリセットの編集があれば、それも外したあとの適用先に合わせる（空なら消して色を戻す）。
        /// 編集の書き換えは描き終えてから: 一覧の窓を描いている途中で編集が入れ替わると、Scene の色バーと食い違ったまま描く
        /// </summary>
        internal static void RemoveFromRange(List<GameObject> range)
        {
            string presetId = ToolSession.PresetEditId;
            SetRange(range);
            if (presetId == null || !ToolSession.TryGetActiveRoot(out var root)) return;
            var component = root.GetComponent<ClickRecolor>();
            var targets = new List<GameObject>(range);
            EditorApplication.delayCall += () =>
            {
                if (component == null) return;
                // 色のホイールなどのドラッグのまとめを閉じる（閉じないと、前のドラッグと同じ取り消しに畳まれる）
                ToolPanelOverlay.FinishDrag();
                PresetApply.SetRange(component, presetId, targets);
                // 消えた編集を選んだままにすると、パネルが空の調整欄を出し続ける
                if (ToolSession.CurrentPresetId == presetId && PresetEditRows.Find(component, presetId) == null)
                    ToolSession.CurrentPresetId = null;
                SceneView.RepaintAll();
            };
        }

        /// <summary>
        /// ［新しいプリセット］。適用先を空にして、前に当てた編集も差し替える先として忘れる（当てた色は残す）。
        /// 次にドロップした物には別のプリセットの編集ができる。［全部外す］と違うのは色を戻さない所。
        /// パネルに出ている前のプリセットの調整も閉じる: 開いたままだと、空の色バーと違うプリセットをいじっているように見える
        /// </summary>
        internal static void StartNew()
        {
            SetRange(new List<GameObject>());
            ToolSession.CurrentPresetId = null;
        }

        /// <summary>
        /// 適用先を書き換える。空になったら、前に当てた編集を差し替える先として覚えていたのも忘れる
        /// （空にしてから別の物を入れたときは、別の編集として足したいため）
        /// </summary>
        internal static void SetRange(List<GameObject> range)
        {
            ToolSession.PresetTargets.Clear();
            ToolSession.PresetTargets.AddRange(range);
            if (range.Count == 0) ToolSession.PresetEditId = null;
            SceneView.RepaintAll();
        }
    }
}
