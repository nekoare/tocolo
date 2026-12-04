using Nekoare.ClickRecolor.Editor.Localization;
using Nekoare.ClickRecolor.Editor.Split;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 小窓「このパーツだけ」: ［このパーツだけ］のトグルと、ON なら分けたパーツの画質（小窓が出ること自体が「ほかのパーツにも色が付く」の知らせ）。
    /// 要るときだけ出す（SyncDisplayed）: 今の編集が OFF でほかのパーツにも色が付くとき（SharedPartHint）か、すでに ON のとき（戻す・画質を変えるため）。
    /// 置き場所はパネルの隣の、範囲ブロックの「▸ 設定」の高さ（「表示切替」と同じくパネルに付いて動く。「表示切替」の下に付けると、
    /// 「表示切替」が Scene の下端に寄せられたとき見切れ防止で押し戻され重なった）
    /// </summary>
    [Overlay(typeof(SceneView), Id, "Tocolo: このパーツだけ")]
    internal sealed class SeparatePartOverlay : IMGUIOverlay
    {
        public const string Id = "ClickRecolor/SeparatePart";
        /// <summary>「表示切替」と同じ幅（縦に並べて端をそろえる）</summary>
        public const float Width = BoxToggleOverlay.Width;
        /// <summary>オーバーレイの枠（見出しと余白）が中身に足す高さの概算（ToolPanelOverlay と同じ値）</summary>
        private const float FrameHeight = 26f;

        private static readonly SplitTextureScale[] s_scales = { SplitTextureScale.Full, SplitTextureScale.Half, SplitTextureScale.Quarter };

        private static float s_naturalHeight;

        /// <summary>保存レイアウトの復元より後にツールの状態へ合わせる（表示は SyncDisplayed が決める）</summary>
        public override void OnCreated()
        {
            EditorApplication.delayCall += () =>
            {
                if (!RecolorSceneTool.IsActive) displayed = false;
                OverlayScaler.ClearUnitySizeOverride(this);
                OverlayTitle.Bind(this, "Scene:Overlay:SeparatePart");
            };
        }

        /// <summary>要るときだけ出す。RecolorSceneTool の Layout で毎回呼ぶ（変わったときだけ書く）</summary>
        internal static void SyncDisplayed(SceneView view)
        {
            if (view == null || !view.TryGetOverlay(Id, out Overlay overlay)) return;
            bool want = RecolorSceneTool.IsActive && !ToolSession.IsInPrefabMode && IsNeeded(out _, out _);
            if (overlay.displayed != want) overlay.displayed = want;
        }

        /// <summary>今の編集に小窓が要るか（分けられる影響範囲で、ON か、OFF でもほかのパーツに色が付く）</summary>
        private static bool IsNeeded(out ClickRecolor component, out RecolorEdit edit)
        {
            component = null;
            edit = null;
            if (!ToolSession.TryGetActiveRoot(out var root)) return false;
            component = root.GetComponent<ClickRecolor>();
            edit = component != null ? component.FindEdit(ToolSession.CurrentEditId) : null;
            if (edit == null || !SplitSelection.CanSeparate(edit)) return false;
            return edit.separatePart || SharedPartHint.Shows(component, edit);
        }

        public override void OnGUI()
        {
            // 大きさはパネルの倍率に追従（自分のつまみは無し）。位置は毎回パネルの隣に置き直す
            float height = s_naturalHeight > 0f ? s_naturalHeight : 44f;
            var scope = OverlayScaler.Begin(this, Width, height, ToolPanelOverlay.Id);
            if (Event.current.type == EventType.Layout)
            {
                var view = containerWindow as SceneView;
                float ownHeight = height * scope.scale + FrameHeight;
                // パネルをスクロールして範囲ブロックとグラデーションのブロックがどちらも上に隠れたときや、Scene の下端の見切れ防止で、
                // 「表示切替」と同じ高さに寄ることがあるので避ける
                Rect? avoid = BoxToggleOverlay.TryGetShownRect(view, out var box) ? box : (Rect?)null;
                BoxToggleOverlay.PlaceNextToPanel(view, this, Width * scope.scale, ownHeight, ToolPanelOverlay.RangeSettingsOffsetY, "このパーツだけ", avoid);
            }
            var rect = EditorGUILayout.BeginVertical(GUILayout.Width(Width));
            if (Event.current.type == EventType.Repaint && rect.height > 0f)
            {
                if (Mathf.Abs(rect.height - s_naturalHeight) > 0.5f) containerWindow?.Repaint();
                s_naturalHeight = rect.height;
            }
            try
            {
                if (!IsNeeded(out var component, out var edit)) return;
                // 画質を出すかはトグルを押す前の値で決める（押したイベントの途中で部品の数を変えない）
                bool separate = edit.separatePart;
                bool next = GUILayout.Toggle(separate,
                    new GUIContent(Locales.Tr("Scene:Select:SeparatePart"), Locales.Tr("Help:SeparatePart")), EditorStyles.miniButton);
                if (next != separate)
                {
                    Undo.RecordObject(component, "Tocolo: このパーツだけを変更");
                    EditGroups.ForEachInGroup(component, edit, e =>
                    {
                        e.separatePart = next;
                        // OFF では同じ UV の別パーツの種が重複になるのでまとめる（同じ Undo の中なので Ctrl＋Z で種ごと戻る）
                        if (!next) RecolorSceneTool.MergeSameIslandSeeds(e);
                    });
                    EditorUtility.SetDirty(component);
                }
                if (separate) DrawScale(component, edit);
            }
            finally
            {
                EditorGUILayout.EndVertical();
                OverlayScaler.End(this, scope);
            }
        }

        /// <summary>分けたパーツの画質（等倍・1/2・1/4）。連結なら全メンバーに入れる</summary>
        private static void DrawScale(ClickRecolor component, RecolorEdit edit)
        {
            GUILayout.Label(new GUIContent(Locales.Tr("Scene:Select:SeparateScale"), Locales.Tr("Help:SeparateScale")), EditorStyles.miniLabel);
            int index = System.Array.IndexOf(s_scales, edit.separateTextureScale);
            if (index < 0) index = 0;
            var names = new[]
            {
                Locales.Tr("Scene:Select:SeparateScale:Full"),
                Locales.Tr("Scene:Select:SeparateScale:Half"),
                Locales.Tr("Scene:Select:SeparateScale:Quarter"),
            };
            int chosen = GUILayout.Toolbar(index, names, EditorStyles.miniButton);
            if (chosen == index || chosen < 0 || chosen >= s_scales.Length) return;
            var scale = s_scales[chosen];
            Undo.RecordObject(component, "Tocolo: 分けたパーツの画質を変更");
            EditGroups.ForEachInGroup(component, edit, e => e.separateTextureScale = scale);
            EditorUtility.SetDirty(component);
        }
    }
}
