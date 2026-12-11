using System.Linq;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Localization;
using Nekoare.ClickRecolor.Editor.Preset;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>パネルの「色」ブロックの、プリセットの編集を選んでいるときの中身（当てたあとの調整と、分け方のスライダー）</summary>
    internal sealed partial class ToolPanelOverlay
    {
        private static void DrawPresetSection(ClickRecolor component, RecolorPresetEdit preset)
        {
            DrawPresetHeading(preset);
            DrawPresetRangeButton(component, preset);

            var current = PresetAdjust.Of(preset);
            var defaults = PresetAdjust.Default;
            var next = current;
            float previousLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = SliderLabelWidth(
                Locales.Tr("Scene:Preset:Strength"), Locales.Tr("Scene:Preset:Brightness"), Locales.Tr("Scene:Preset:Saturation"),
                Locales.Tr("Scene:Preset:Gamma"), Locales.Tr("Scene:Preset:ShadowDepth"), Locales.Tr("Scene:Preset:SmudgeSuppression"),
                Locales.Tr("Scene:Preset:Merge"), Locales.Tr("Scene:Preset:Blur")) + 4f;
            next.strength = PresetSlider("Scene:Preset:Strength", current.strength, 0f, 1f, defaults.strength);
            next.brightness = PresetSlider("Scene:Preset:Brightness", current.brightness, -RecolorPresetEdit.MaxBrightness, RecolorPresetEdit.MaxBrightness, defaults.brightness);
            next.saturation = PresetSlider("Scene:Preset:Saturation", current.saturation, 0f, RecolorPresetEdit.MaxSaturation, defaults.saturation);
            next.gamma = PresetSlider("Scene:Preset:Gamma", current.gamma, RecolorPresetEdit.MinGamma, RecolorPresetEdit.MaxGamma, defaults.gamma);
            next.shadowDepth = PresetSlider("Scene:Preset:ShadowDepth", current.shadowDepth, 0f, RecolorPresetEdit.MaxShadowDepth, defaults.shadowDepth);
            next.smudgeSuppression = PresetSlider("Scene:Preset:SmudgeSuppression", current.smudgeSuppression, 0f, 1f, defaults.smudgeSuppression);

            // 分け方の 2 本は見た目の調整と別の処理（枠の分け直し・境目の幅）なので、少し離して並べる
            GUILayout.Space(4f);
            float mergeDistance = PresetSlider("Scene:Preset:Merge", preset.mergeDistance, 0f, SimilarColorMerge.Max, SimilarColorMerge.Default);
            float boundaryBlur = PresetSlider("Scene:Preset:Blur", preset.boundaryBlur, 0f, RecolorPresetEdit.MaxBoundaryBlur, RecolorPresetEdit.DefaultBoundaryBlur);
            EditorGUIUtility.labelWidth = previousLabelWidth;
            DrawPresetJoins(component, preset);

            bool splitIsDefault = Mathf.Approximately(preset.mergeDistance, SimilarColorMerge.Default)
                && Mathf.Approximately(preset.boundaryBlur, RecolorPresetEdit.DefaultBoundaryBlur);
            bool resetAll;
            using (new EditorGUI.DisabledScope(current.IsDefault && splitIsDefault))
            {
                resetAll = GUILayout.Button(new GUIContent(Locales.Tr("Scene:Preset:Reset"), Locales.Tr("Scene:Preset:ResetTooltip")));
            }

            if (resetAll)
            {
                FinishDrag();
                if (PresetEditRows.SetAdjust(component, preset.id, defaults)) SceneView.RepaintAll();
                SetMergeDistance(component, preset, SimilarColorMerge.Default);
                SetBoundaryBlur(component, preset, RecolorPresetEdit.DefaultBoundaryBlur);
                return;
            }
            if (!next.Equals(current))
            {
                BeginDragIfGrabbing("Tocolo: 配色の調整");
                if (PresetEditRows.SetAdjust(component, preset.id, next)) SceneView.RepaintAll();
            }
            if (mergeDistance != preset.mergeDistance)
            {
                BeginDragIfGrabbing("Tocolo: 近い色をまとめる");
                SetMergeDistance(component, preset, mergeDistance);
            }
            if (boundaryBlur != preset.boundaryBlur)
            {
                BeginDragIfGrabbing("Tocolo: 色の境目をぼかす");
                SetBoundaryBlur(component, preset, boundaryBlur);
            }
        }

        private const float JoinSwatchSize = 14f;
        private const float SlotSwatchWidth = 22f;
        private const float SlotSwatchHeight = 14f;

        /// <summary>見出し「プリセット」と、プリセットの色の見本（見せるだけ・バーと同じ並び）。編集の名前はツールチップに出す</summary>
        private static void DrawPresetHeading(RecolorPresetEdit preset)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(new GUIContent(Locales.Tr("Scene:Preset:HeadingLabel"), EditRowInfo.PresetName(preset)), EditorStyles.boldLabel,
                    GUILayout.ExpandWidth(false));
                foreach (var color in PresetApply.ShownColors(preset))
                {
                    var rect = GUILayoutUtility.GetRect(SlotSwatchWidth, SlotSwatchHeight, GUILayout.Width(SlotSwatchWidth), GUILayout.Height(SlotSwatchHeight));
                    rect.y += 3f;
                    EditorGUI.DrawRect(rect, new Color(color.r, color.g, color.b, 1f));
                }
                GUILayout.FlexibleSpace();
            }
        }

        /// <summary>［メッシュ（入れているメッシュの数/全部）▼］。押すとメッシュごとに外す・戻す窓を開く</summary>
        private static void DrawPresetRangeButton(ClickRecolor component, RecolorPresetEdit preset)
        {
            var listed = PresetApply.ListedRenderers(preset);
            int all = listed.Count;
            int on = listed.Count(r => PresetApply.IsRendererOn(preset, r));
            var content = new GUIContent(Locales.Tr("Scene:Preset:Range", on, all), Locales.Tr("Scene:Preset:RangeTooltip"));
            var rect = GUILayoutUtility.GetRect(content, EditorStyles.popup);
            if (!GUI.Button(rect, content, EditorStyles.popup)) return;
            FinishDrag();
            // パネルは拡大縮小されることがあるので、画面上の大きさで窓の位置を決める（色バーと同じ）
            var anchor = ColorBarLayout.PopupAnchor(rect, GUIUtility.GUIToScreenPoint(rect.min), GUIUtility.GUIToScreenPoint(rect.max));
            PopupWindow.Show(anchor, new PresetMeshesPopup(component, preset.id));
        }

        /// <summary>
        /// 「同じ色にする」: ボタン（選び中は［やめる］）と次にクリックする所の案内、足した組の一覧（移す色 → 合わせる色・×）。
        /// 今の種に付け直せない組は「効いていない」と出す（消さない: 範囲を戻せばまた効くので）
        /// </summary>
        private static void DrawPresetJoins(ClickRecolor component, RecolorPresetEdit preset)
        {
            bool picking = ToolSession.PresetJoinActive && ToolSession.PresetJoinPresetId == preset.id;
            string buttonKey = picking ? "Scene:Preset:JoinCancel" : "Scene:Preset:Join";
            if (GUILayout.Button(new GUIContent(Locales.Tr(buttonKey), Locales.Tr("Scene:Preset:JoinTooltip"))))
            {
                FinishDrag();
                ToolSession.PresetJoinActive = !picking;
                ToolSession.PresetJoinPresetId = picking ? null : preset.id;
                SceneView.RepaintAll();
            }
            if (picking)
            {
                string hintKey = ToolSession.PresetJoinFrom == null ? "Scene:Preset:JoinPickFrom" : "Scene:Preset:JoinPickTo";
                EditorGUILayout.LabelField(Locales.Tr(hintKey), EditorStyles.wordWrappedMiniLabel);
            }

            DrawIslandJoins(component, preset);
            if (preset.joins == null || preset.joins.Count == 0) return;
            var resolved = PresetJoins.Resolve(preset);
            int remove = -1;
            for (int i = 0; i < preset.joins.Count; i++)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawJoinSwatch(preset.joins[i].from);
                    GUILayout.Label("→", GUILayout.ExpandWidth(false));
                    DrawJoinSwatch(preset.joins[i].to);
                    bool works = i < resolved.Count && resolved[i].from >= 0;
                    GUILayout.Label(works ? "" : Locales.Tr("Scene:Preset:JoinInactive"), EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(new GUIContent("×", Locales.Tr("Scene:Preset:JoinRemoveTooltip")), EditorStyles.miniButton,
                            GUILayout.Width(22f)))
                        remove = i;
                }
            }
            if (remove >= 0)
            {
                FinishDrag();
                if (PresetJoins.Remove(component, preset, remove)) SceneView.RepaintAll();
            }
        }

        /// <summary>
        /// 島の上書きの一覧。1 つ目の島の元の色 → 変更先の色の見本と［×］。マウスを乗せると 1 つ目のメッシュの名前を出す。
        /// 効いていない上書きも消さずに「効いていない」と出す（適用先を戻せばまた効くので）
        /// </summary>
        private static void DrawIslandJoins(ClickRecolor component, RecolorPresetEdit preset)
        {
            if (preset.islandJoins == null || preset.islandJoins.Count == 0) return;
            int remove = -1;
            for (int i = 0; i < preset.islandJoins.Count; i++)
            {
                var join = preset.islandJoins[i];
                bool works = PresetJoins.IslandTargetColor(preset, join, out var target);
                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawJoinSwatch(join.fromAnchor);
                    GUILayout.Label(new GUIContent("→", join.renderer != null ? join.renderer.name : ""), GUILayout.ExpandWidth(false));
                    if (works) DrawJoinSwatch(target);
                    else DrawJoinSwatch(join.toAnchor);
                    GUILayout.Label(works ? new GUIContent("") : new GUIContent(Locales.Tr("Scene:Preset:JoinInactive"), Locales.Tr("Scene:Preset:IslandJoinInactiveTooltip")),
                        EditorStyles.miniLabel);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(new GUIContent("×", Locales.Tr("Scene:Preset:JoinRemoveTooltip")), EditorStyles.miniButton, GUILayout.Width(22f)))
                        remove = i;
                }
            }
            if (remove >= 0)
            {
                FinishDrag();
                if (PresetJoins.RemoveIsland(component, preset, remove)) SceneView.RepaintAll();
            }
        }

        private static void DrawJoinSwatch(Vector3 oklab) => DrawJoinSwatch(OklabConverter.OklchToSRGBGamutMapped(OklabConverter.OklabToOklch(oklab)));

        private static void DrawJoinSwatch(Color srgb)
        {
            var rect = GUILayoutUtility.GetRect(JoinSwatchSize, JoinSwatchSize, GUILayout.Width(JoinSwatchSize), GUILayout.Height(JoinSwatchSize));
            rect.y += 2f;
            EditorGUI.DrawRect(rect, srgb);
        }

        /// <summary>スライダーと、右のリセットのボタン（初期値のときは押せない）。押されたら初期値を返す</summary>
        private static float PresetSlider(string labelKey, float value, float min, float max, float defaultValue)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                float result = EditorGUILayout.Slider(new GUIContent(Locales.Tr(labelKey), Locales.Tr(labelKey + "Tooltip")), value, min, max);
                bool reset;
                using (new EditorGUI.DisabledScope(Mathf.Approximately(value, defaultValue)))
                {
                    var content = ResetContent(Locales.Tr("Scene:Preset:ResetOneTooltip", defaultValue));
                    reset = GUILayout.Button(content, EditorStyles.miniButton, GUILayout.Width(ResetButtonWidth));
                }
                if (!reset) return result;
                // ドラッグ中のまとめに畳まれないよう閉じる（押したリセットだけで取り消し 1 回にする）
                FinishDrag();
                return defaultValue;
            }
        }

        // 覚えている値も一緒に変える: 次に当てるとき（［色を入れ替える］・別のプリセット）は覚えている値で分けるので、
        // 編集の値だけ変えると当て直したときに前の値へ戻ってしまう
        private static void SetMergeDistance(ClickRecolor component, RecolorPresetEdit preset, float mergeDistance)
        {
            SimilarColorMerge.Distance = mergeDistance;
            if (PresetApply.Regroup(component, preset, mergeDistance)) SceneView.RepaintAll();
        }

        private static void SetBoundaryBlur(ClickRecolor component, RecolorPresetEdit preset, float boundaryBlur)
        {
            BoundaryBlur.Value = boundaryBlur;
            if (PresetApply.SetBoundaryBlur(component, preset, boundaryBlur)) SceneView.RepaintAll();
        }
    }
}
