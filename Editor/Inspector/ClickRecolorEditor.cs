using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Localization;
using Nekoare.ClickRecolor.Editor.SceneTool;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditorInternal;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Inspector
{
    /// <summary>ClickRecolor の Inspector。Scene ツールの開始／終了・編集一覧・設定項目を出す</summary>
    [CustomEditor(typeof(ClickRecolor))]
    internal sealed class ClickRecolorEditor : UnityEditor.Editor
    {
        private SerializedProperty _previewResolution;
        private SerializedProperty _previewEnabled;
        private SerializedProperty _excludedRenderers;
        private SerializedProperty _bakeCompression;
        private SerializedProperty _bakeCompressionAndroid;
        private SerializedProperty _applyOnBuild;
        private SerializedProperty _edits;
        private ReorderableList _editList;

        /// <summary>
        /// 一覧の描画中に押されたボタンの処理は、描画が終わってから行う
        /// （描画の途中で edits を直接書き換えると、後続の要素の描画と SerializedObject がずれるため）。
        /// NonSerialized を外さないこと: スクリプトの読み込み直しで Unity は Editor の private な欄も控えて戻し、null の文字列は "" で戻る。
        /// すると何も押していないのに「押された」と判定され、読み込み直し直後の描画で ExitGUI が走って GUI Error が出る
        /// </summary>
        [System.NonSerialized] private string _selectRequestId;
        [System.NonSerialized] private bool _deleteAllRequested;
        [System.NonSerialized] private bool _deleteMissingRequested;
        [System.NonSerialized] private string _presetToggledId;
        [System.NonSerialized] private bool _presetToggledValue;
        [System.NonSerialized] private string _presetRemoveId;

        /// <summary>見出しの 1 行分の高さ。開いているときはこの下にプリセットの編集の行を足して見出しを伸ばす</summary>
        private float _baseHeaderHeight;

        private void OnEnable()
        {
            _previewResolution = serializedObject.FindProperty(nameof(ClickRecolor.previewResolution));
            _previewEnabled = serializedObject.FindProperty(nameof(ClickRecolor.previewEnabled));
            _applyOnBuild = serializedObject.FindProperty(nameof(ClickRecolor.applyOnBuild));
            _edits = serializedObject.FindProperty(nameof(ClickRecolor.edits));
            _excludedRenderers = serializedObject.FindProperty(nameof(ClickRecolor.excludedRenderers));
            _bakeCompression = serializedObject.FindProperty(nameof(ClickRecolor.bakeCompression));
            _bakeCompressionAndroid = serializedObject.FindProperty(nameof(ClickRecolor.bakeCompressionAndroid));
            _editList = new ReorderableList(serializedObject, _edits,
                draggable: true, displayHeader: true, displayAddButton: false, displayRemoveButton: true)
            {
                drawHeaderCallback = DrawEditListHeader,
                drawElementCallback = DrawEditElement,
                elementHeight = RowHeight,
                // 「アバター全体」の連結は先頭の編集だけを行にし、他は高さ 0 で隠す
                elementHeightCallback = GetEditElementHeight,
                onRemoveCallback = RemoveEditElement,
                onReorderCallbackWithDetails = OnEditReordered,
            };
            _baseHeaderHeight = _editList.headerHeight;
            ToolManager.activeToolChanged += Repaint;
        }

        private void OnDisable()
        {
            ToolManager.activeToolChanged -= Repaint;
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var component = (ClickRecolor)target;

            // ツールが有効でも対象（ルート）がこの GameObject でなければ「開始」を出す（押すと対象を乗り換える）
            if (RecolorSceneTool.IsActive && ToolSession.TryGetActiveRoot(out var root) && root == component.gameObject)
            {
                if (GUILayout.Button(Locales.Tr("Inspector:StopTool"), GUILayout.Height(32))) RecolorSceneTool.Deactivate();
            }
            else
            {
                bool persistent = EditorUtility.IsPersistent(target);
                // Play 中の編集は Play 終了で消えるので開始させない
                bool playing = EditorApplication.isPlayingOrWillChangePlaymode;
                // Prefab 編集モード中は NDMF のプレビューが出ないので開始させない
                bool prefabMode = ToolSession.IsInPrefabMode;
                using (new EditorGUI.DisabledScope(persistent || playing || prefabMode))
                {
                    if (GUILayout.Button(Locales.Tr("Inspector:StartTool"), GUILayout.Height(32))) RecolorSceneTool.Activate(component.gameObject);
                }
                if (persistent) EditorGUILayout.HelpBox(Locales.Tr("Inspector:PersistentNotice"), MessageType.Warning);
                if (playing) EditorGUILayout.HelpBox(Locales.Tr("Inspector:PlayModeNotice"), MessageType.Warning);
                if (prefabMode && !persistent) EditorGUILayout.HelpBox(Locales.Tr("Scene:Panel:PrefabModeNotice"), MessageType.Warning);
            }

            _usedTextures = Picking.MaterialTextureResolver.CollectMainTextures(component.gameObject);
            if (EditListExpanded) DrawEditListWithButtons(component);
            else DrawCollapsedEditListHeader();
            string unreadable = FindUnreadableRendererNames(component);
            if (unreadable != null)
            {
                EditorGUILayout.HelpBox(Locales.Tr("Inspector:UnreadableMesh", unreadable), MessageType.Warning);
                // 直せる（書き換えられる場所の）メッシュがあれば、同意を取ってまとめて有効にする（ユーザー判断 2026-09-29: 案 B）
                var meshes = FindUnreadableMeshes(component);
                bool anyFixable = meshes.Exists(m => Picking.MeshReadWriteFixer.GetFixablePath(m) != null);
                if (anyFixable && GUILayout.Button(Locales.Tr("Scene:Panel:UnreadableFix")))
                {
                    EditorApplication.delayCall += () => Picking.MeshReadWriteFixer.Fix(meshes);
                    GUIUtility.ExitGUI();
                }
            }

            DrawProfileSection(component);

            // 書き出し欄は有料版が差し込む。無ければ案内だけ出す
            var drawExportSection = InspectorExtensions.DrawExportSection;
            if (drawExportSection != null) drawExportSection(this, component);
            else EditorGUILayout.HelpBox(Locales.Tr("Inspector:Export:ProOnly"), MessageType.Info);

            // 項目名は日本語で出す（ユーザー要望 2026-09-26）。解像度は「2048×2048」のように分かりやすく
            DrawResolutionWithHelp(_previewResolution, "Help:PreviewResolution");
            EditorGUILayout.PropertyField(_previewEnabled, new GUIContent(Locales.Tr("Inspector:PreviewEnabled")));
            DrawPropertyWithHelp(_applyOnBuild, new GUIContent(Locales.Tr("Inspector:ApplyOnBuild")), "Help:ApplyOnBuild");
            DrawCompressionWithHelp(_bakeCompression, "Help:BakeCompression");
            DrawAndroidCompressionWithHelp(_bakeCompressionAndroid, "Help:BakeCompressionAndroid");
            // 除外リスト（Scene のオーバーレイと同じ一覧。ここでも足し引きできる）
            DrawPropertyWithHelp(_excludedRenderers, new GUIContent(Locales.Tr("Inspector:ExcludedRenderers")), "Help:ExcludeList");
            // 体験版では反映されないので、文言を分ける
            EditorGUILayout.LabelField(
                Locales.Tr(drawExportSection != null ? "Inspector:ApplyOnBuildHint" : "Inspector:ApplyOnBuildHint:Free"),
                EditorStyles.miniLabel);

            serializedObject.ApplyModifiedProperties();

            HandleDeferredRequests(component);
        }

        /// <summary>プロパティの右に「？」を置き、開いていれば直下に説明を出す</summary>
        private static void DrawPropertyWithHelp(SerializedProperty property, string helpKey)
        {
            DrawPropertyWithHelp(property, null, helpKey);
        }

        private static void DrawPropertyWithHelp(SerializedProperty property, GUIContent label, string helpKey)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (label != null) EditorGUILayout.PropertyField(property, label);
                else EditorGUILayout.PropertyField(property);
                HelpMark.Draw(helpKey);
            }
            HelpMark.DrawBoxIfOpen(helpKey);
        }

        private static readonly WorkingResolution[] ResolutionChoices = { WorkingResolution.R1024, WorkingResolution.R2048, WorkingResolution.Full };
        private static readonly BakeCompression[] CompressionChoices = { BakeCompression.HighQuality, BakeCompression.SameAsOriginal, BakeCompression.Uncompressed };
        private static readonly AndroidBakeCompression[] AndroidCompressionChoices =
            { AndroidBakeCompression.HighQuality, AndroidBakeCompression.Normal, AndroidBakeCompression.SameAsOriginal, AndroidBakeCompression.Uncompressed };

        /// <summary>Quest（Android）向けの圧縮のポップアップ（高画質／標準／元と同じ／非圧縮）</summary>
        private static void DrawAndroidCompressionWithHelp(SerializedProperty property, string helpKey)
        {
            var names = new[]
            {
                Locales.Tr("Inspector:BakeCompressionAndroid:HighQuality"),
                Locales.Tr("Inspector:BakeCompressionAndroid:Normal"),
                Locales.Tr("Inspector:BakeCompression:SameAsOriginal"),
                Locales.Tr("Inspector:BakeCompression:Uncompressed"),
            };
            int current = System.Array.IndexOf(AndroidCompressionChoices, (AndroidBakeCompression)property.intValue);
            if (current < 0) current = 0;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                int selected = EditorGUILayout.Popup(Locales.Tr("Inspector:BakeCompressionAndroid"), current, names);
                if (EditorGUI.EndChangeCheck()) property.intValue = (int)AndroidCompressionChoices[selected];
                HelpMark.Draw(helpKey);
            }
            HelpMark.DrawBoxIfOpen(helpKey);
        }

        /// <summary>生成テクスチャの圧縮のポップアップ（高画質／元と同じ／非圧縮）。有料版のビルド・書き出しで使う</summary>
        private static void DrawCompressionWithHelp(SerializedProperty property, string helpKey)
        {
            var names = new[]
            {
                Locales.Tr("Inspector:BakeCompression:HighQuality"),
                Locales.Tr("Inspector:BakeCompression:SameAsOriginal"),
                Locales.Tr("Inspector:BakeCompression:Uncompressed"),
            };
            int current = System.Array.IndexOf(CompressionChoices, (BakeCompression)property.intValue);
            if (current < 0) current = 0;
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                int selected = EditorGUILayout.Popup(Locales.Tr("Inspector:BakeCompression"), current, names);
                if (EditorGUI.EndChangeCheck()) property.intValue = (int)CompressionChoices[selected];
                HelpMark.Draw(helpKey);
            }
            HelpMark.DrawBoxIfOpen(helpKey);
        }

        /// <summary>プレビュー解像度のポップアップ。表示は「1024×1024」「2048×2048」「元の解像度」（enum 名の R2048 は出さない）</summary>
        private static void DrawResolutionWithHelp(SerializedProperty property, string helpKey)
        {
            var names = new string[ResolutionChoices.Length];
            int current = 0;
            for (int i = 0; i < ResolutionChoices.Length; i++)
            {
                int v = (int)ResolutionChoices[i];
                names[i] = v > 0 ? $"{v}×{v}" : Locales.Tr("Inspector:PreviewResolution:Full");
                if (v == property.intValue) current = i;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUI.BeginChangeCheck();
                int selected = EditorGUILayout.Popup(Locales.Tr("Inspector:PreviewResolution"), current, names);
                if (EditorGUI.EndChangeCheck()) property.intValue = (int)ResolutionChoices[selected];
                HelpMark.Draw(helpKey);
            }
            HelpMark.DrawBoxIfOpen(helpKey);
        }

        /// <summary>編集一覧を開いているか。PC 単位で覚える（アバターごとに開け閉めし直さなくていいように）</summary>
        private const string EditListExpandedKey = "ClickRecolor.Inspector.EditListExpanded";

        private static bool EditListExpanded
        {
            get => EditorPrefs.GetBool(EditListExpandedKey, true);
            set => EditorPrefs.SetBool(EditListExpandedKey, value);
        }

        private void DrawEditListWithButtons(ClickRecolor component)
        {
            // プリセットの編集は ReorderableList の要素にできない（edits の要素ではない）ので、見出しを行の分だけ伸ばしてその中に描く。
            // 見出しより上に別に描くと、開け閉めの見出しと件数から離れて一覧の外に見える
            _editList.headerHeight = _baseHeaderHeight + CountPresetRows(component) * RowHeight;
            // 要素が 0 個のとき ReorderableList は elementHeight の高さで既定の「空」の案内を描く。
            // 案内の文字を描かないだけだと空白の行が 1 行残るので、要素が 0 個のあいだだけ高さも詰める。
            // 0 にはしない: ReorderableList が行の高さの控えを作り直すきっかけは「一覧全体の高さが前回と変わったこと」で、
            // 0 だと「要素 0 個」と「要素が増えたが控えはまだ空」が同じ高さになり、増えた行が高さ 0 のまま描かれてつぶれる
            bool emptyNotice = ShowsEmptyNotice(component);
            bool collapseEmptyRow = !emptyNotice && _edits.arraySize == 0;
            _editList.elementHeight = collapseEmptyRow ? 1f : RowHeight;
            _editList.drawNoneElementCallback = emptyNotice ? null : (ReorderableList.DrawNoneElementCallback)DrawNoEmptyNotice;
            _editList.DoLayoutList();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                // クリックしたパーツが見つからない編集をまとめて消す（あるときだけ押せる）
                int missing = component.edits.FindAll(Pipeline.RecolorPipeline.IsSeedMissing).Count;
                using (new EditorGUI.DisabledScope(missing == 0))
                {
                    string label = missing > 0
                        ? Locales.Tr("Inspector:Edit:DeleteMissingCount", missing)
                        : Locales.Tr("Inspector:Edit:DeleteMissing");
                    if (GUILayout.Button(new GUIContent(label, Locales.Tr("Inspector:Edit:MissingTooltip")), GUILayout.ExpandWidth(false)))
                    {
                        _deleteMissingRequested = true;
                    }
                }
                using (new EditorGUI.DisabledScope(!CanDeleteAll(component)))
                {
                    if (GUILayout.Button(Locales.Tr("Inspector:Edit:DeleteAll"), GUILayout.ExpandWidth(false))) _deleteAllRequested = true;
                }
            }
        }

        /// <summary>
        /// 閉じているときは見出しだけを、開いているときの見出しと同じ見た目で描く。
        /// ReorderableList.defaultBehaviours で描かないのは、一覧を一度も描いていないと null のため（閉じたまま Unity を開き直したとき）
        /// </summary>
        private void DrawCollapsedEditListHeader()
        {
            var rect = GUILayoutUtility.GetRect(0f, _baseHeaderHeight, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint) HeaderStyle.Draw(rect, false, false, false, false);
            rect.xMin += 6f;
            rect.xMax -= 6f;
            rect.height -= 2f;
            rect.y += 1f;
            DrawEditListHeader(rect);
            EditorGUILayout.Space(4);
        }

        private static GUIStyle _headerStyle;
        private static GUIStyle HeaderStyle => _headerStyle ?? (_headerStyle = new GUIStyle("RL Header"));

        /// <summary>
        /// プロファイル（別のアバターへ移すファイル）の欄。作るボタンと、読み込むドロップ先・［ファイルから読み込む］。
        /// 読み込みを Scene 編集のパネルへのドロップだけにしないのは、ツールを始めないと読み込む場所が見えないため
        /// </summary>
        private static void DrawProfileSection(ClickRecolor component)
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField(Locales.Tr("Inspector:Profile:Header"), EditorStyles.boldLabel);
            bool cannotEdit = EditorUtility.IsPersistent(component) || EditorApplication.isPlayingOrWillChangePlaymode;
            using (new EditorGUI.DisabledScope(cannotEdit
                || (Copy.CopyExporter.ListRows(component).Count == 0 && Copy.CopyExporter.ListPresetRows(component).Count == 0)))
            {
                var content = new GUIContent(Locales.Tr("Inspector:Copy:Export"), EditorGUIUtility.IconContent("SaveAs").image, Locales.Tr("Inspector:Copy:ExportTooltip"));
                var previous = GUI.backgroundColor;
                // backgroundColor はボタンの灰色に掛け算されるので、1 以下だと必ず元より暗くなり押された見た目になる。
                // 1 を超える値で明るくしつつ青を強める
                GUI.backgroundColor = new Color(0.85f, 1.15f, 1.5f);
                bool pressed;
                try { pressed = GUILayout.Button(content, GUILayout.Height(24)); }
                finally { GUI.backgroundColor = previous; }
                if (pressed)
                {
                    EditorApplication.delayCall += () => Copy.CopyExportWindow.Open(component);
                }
            }
            using (new EditorGUI.DisabledScope(cannotEdit))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var dropRect = GUILayoutUtility.GetRect(0f, 22f, GUILayout.ExpandWidth(true));
                    if (!cannotEdit) Copy.CopyDropHandler.HandleDropArea(dropRect, component.gameObject);
                    else GUI.Label(dropRect, Locales.Tr("Inspector:Profile:DropHere"), EditorStyles.centeredGreyMiniLabel);
                    if (GUILayout.Button(Locales.Tr("Inspector:Profile:LoadFile"), GUILayout.ExpandWidth(false), GUILayout.Height(22f)))
                    {
                        var root = component.gameObject;
                        EditorApplication.delayCall += () => Copy.CopyDropHandler.LoadFromFilePanel(root);
                    }
                }
            }
            EditorGUILayout.LabelField(Locales.Tr("Inspector:Profile:Hint"), EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(6);
        }

        /// <summary>
        /// 見出し: 1 行目の左に「編集一覧」（押すと開け閉め）、右に件数（パネルの［編集一覧(N)］と同じ数え方）。
        /// 見出しが伸びていれば（開いていてプリセットの編集があるとき）、その下にプリセットの編集の行
        /// </summary>
        private void DrawEditListHeader(Rect rect)
        {
            var component = (ClickRecolor)target;
            // ReorderableList も閉じたときの見出しも、渡す rect は見出しの高さから 2 引いた物
            var titleRect = new Rect(rect.x, rect.y, rect.width, Mathf.Min(rect.height, _baseHeaderHeight - 2f));
            // 矢印の分だけ右へずらす（ずらさないと矢印が見出しの枠からはみ出す）
            var foldRect = new Rect(titleRect.x + 10f, titleRect.y, titleRect.width - 10f, titleRect.height);
            bool expanded = EditListExpanded;
            bool next = EditorGUI.Foldout(foldRect, expanded, Locales.Tr("Inspector:Edits"), true);
            if (next != expanded) EditListExpanded = next;
            var countStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };
            EditorGUI.LabelField(titleRect, Locales.Tr("Inspector:EditCount", EditListOverlay.CountDecided(component)), countStyle);

            if (component.presetEdits == null) return;
            float y = titleRect.yMax;
            foreach (var preset in component.presetEdits)
            {
                if (preset == null) continue;
                if (y + RowHeight > rect.yMax + 2f) break;
                DrawPresetRow(new Rect(rect.x, y, rect.width, RowHeight), preset);
                y += RowHeight;
            }
        }

        /// <summary>編集一覧の 1 行の高さ（普通の編集の行もプリセットの行も同じ）</summary>
        private static float RowHeight => EditorGUIUtility.singleLineHeight + 4f;

        private static int CountPresetRows(ClickRecolor component)
        {
            if (component.presetEdits == null) return 0;
            int count = 0;
            foreach (var preset in component.presetEdits) if (preset != null) count++;
            return count;
        }

        /// <summary>
        /// プリセットの編集の 1 行: 有効トグル／名前／枠の色の見本／種類「プリセット」／×（外す）。列は普通の編集の行（DrawEditElement）にそろえる。
        /// 押された操作はここでは書かず、HandleDeferredRequests で反映する
        /// </summary>
        private void DrawPresetRow(Rect rect, RecolorPresetEdit preset)
        {
            // 普通の編集の行は左にドラッグのつまみの幅があり、見出しより右から始まる。チェックの列をそろえる
            const float indent = 14f;
            const float gap = 4f;
            const float toggleWidth = 16f;
            const float modeWidth = 32f;
            const float buttonWidth = 96f;
            const float removeWidth = 18f;
            float line = EditorGUIUtility.singleLineHeight;
            float y = rect.y + (rect.height - line) * 0.5f;

            var toggleRect = new Rect(rect.x + indent, y, toggleWidth, line);
            // × は普通の行の［Scene で選ぶ］の列の右端に置き、種類はその列へはみ出してよい（「プリセット」は種類の列に入りきらない）
            var removeRect = new Rect(rect.xMax - removeWidth, y, removeWidth, line);
            float modeX = rect.xMax - buttonWidth - gap - modeWidth;
            var modeRect = new Rect(modeX, y, Mathf.Max(0f, removeRect.x - gap - modeX), line);
            float swatchesX = modeX - gap - EditRowInfo.PresetSwatchesWidth(preset);
            var nameRect = new Rect(toggleRect.xMax + gap, y, Mathf.Max(0f, swatchesX - gap - (toggleRect.xMax + gap)), line);

            EditorGUI.BeginChangeCheck();
            bool enabled = EditorGUI.Toggle(toggleRect, preset.enabled);
            if (EditorGUI.EndChangeCheck())
            {
                _presetToggledId = preset.id;
                _presetToggledValue = enabled;
            }
            EditorGUI.LabelField(nameRect, EditRowInfo.PresetName(preset));
            EditRowInfo.DrawPresetSwatches(preset, swatchesX, y, line);
            EditorGUI.LabelField(modeRect, EditRowInfo.PresetModeLabel);
            if (GUI.Button(removeRect, new GUIContent("×", Locales.Tr("Scene:EditList:PresetRemove")), EditRowInfo.RemoveButtonStyle)
                && Event.current.button == 0)
            {
                _presetRemoveId = preset.id;
            }
        }

        /// <summary>index の編集（serializedObject.Update 済みなので component.edits と並びが一致する）。範囲外は null</summary>
        private RecolorEdit GetEdit(int index)
        {
            var edits = ((ClickRecolor)target).edits;
            return index >= 0 && index < edits.Count ? edits[index] : null;
        }

        /// <summary>「アバター全体」の連結の先頭でない編集は一覧に出さない（行の高さ 0）</summary>
        private float GetEditElementHeight(int index)
        {
            var edit = GetEdit(index);
            if (edit != null && !EditGroups.IsHead((ClickRecolor)target, edit)) return 0f;
            return RowHeight;
        }

        /// <summary>serialized の edits で、groupId が同じ要素の添字（並び順）</summary>
        private List<int> FindGroupIndices(string groupId)
        {
            var result = new List<int>();
            for (int i = 0; i < _edits.arraySize; i++)
            {
                if (_edits.GetArrayElementAtIndex(i).FindPropertyRelative(nameof(RecolorEdit.groupId)).stringValue == groupId) result.Add(i);
            }
            return result;
        }

        /// <summary>serialized の edits で、id が一致する要素の添字。無ければ -1</summary>
        private int FindIndexById(string id)
        {
            for (int i = 0; i < _edits.arraySize; i++)
            {
                if (_edits.GetArrayElementAtIndex(i).FindPropertyRelative(nameof(RecolorEdit.id)).stringValue == id) return i;
            }
            return -1;
        }

        /// <summary>
        /// 並べ替えは連結単位にする: 動かした行（連結の先頭）の直後へ、同じ連結の他の編集を元の並び順で寄せる
        /// （隠れている編集が元の位置に取り残されないようにする）
        /// </summary>
        private void OnEditReordered(ReorderableList list, int oldIndex, int newIndex)
        {
            var headElement = _edits.GetArrayElementAtIndex(newIndex);
            string groupId = headElement.FindPropertyRelative(nameof(RecolorEdit.groupId)).stringValue;
            if (string.IsNullOrEmpty(groupId)) return;
            string headId = headElement.FindPropertyRelative(nameof(RecolorEdit.id)).stringValue;

            // 動かすと添字がずれるので、id で覚えてから 1 件ずつ寄せる
            var memberIds = new List<string>();
            foreach (int i in FindGroupIndices(groupId))
            {
                if (i == newIndex) continue;
                memberIds.Add(_edits.GetArrayElementAtIndex(i).FindPropertyRelative(nameof(RecolorEdit.id)).stringValue);
            }
            int placed = 0;
            foreach (string id in memberIds)
            {
                int current = FindIndexById(id);
                int head = FindIndexById(headId);
                if (current < 0 || head < 0) continue;
                // 先頭より前から抜くと先頭が 1 つ前へずれる
                int to = current < head ? head + placed : head + 1 + placed;
                if (current != to) _edits.MoveArrayElement(current, to);
                placed++;
            }
            list.index = FindIndexById(headId);
        }

        /// <summary>1 行: 有効トグル／名前（連結ならテクスチャ数）／見本色（新しい色）／モード／「Scene で選ぶ」</summary>
        private void DrawEditElement(Rect rect, int index, bool isActive, bool isFocused)
        {
            // 連結の先頭でない編集は行を出さない（高さ 0）
            var hidden = GetEdit(index);
            if (hidden != null && !EditGroups.IsHead((ClickRecolor)target, hidden)) return;
            var element = _edits.GetArrayElementAtIndex(index);
            var enabledProp = element.FindPropertyRelative(nameof(RecolorEdit.enabled));
            var nameProp = element.FindPropertyRelative(nameof(RecolorEdit.name));
            var targetColorProp = element.FindPropertyRelative(nameof(RecolorEdit.targetColor));
            var hasTargetProp = element.FindPropertyRelative(nameof(RecolorEdit.hasTarget));
            var idProp = element.FindPropertyRelative(nameof(RecolorEdit.id));

            const float gap = 4f;
            const float toggleWidth = 16f;
            const float swatchWidth = 32f;
            const float modeWidth = 32f;
            const float buttonWidth = 96f;
            float line = EditorGUIUtility.singleLineHeight;
            float y = rect.y + (rect.height - line) * 0.5f;

            var toggleRect = new Rect(rect.x, y, toggleWidth, line);
            var buttonRect = new Rect(rect.xMax - buttonWidth, y, buttonWidth, line);
            var modeRect = new Rect(buttonRect.x - gap - modeWidth, y, modeWidth, line);
            var swatchRect = new Rect(modeRect.x - gap - swatchWidth, y + 2f, swatchWidth, line - 4f);
            var nameRect = new Rect(toggleRect.xMax + gap, y, Mathf.Max(0f, swatchRect.x - gap - (toggleRect.xMax + gap)), line);

            // 「アバター全体」の連結は名前の後ろにテクスチャ数を出し、有効トグルと名前は連結の全編集に効かせる
            string groupId = element.FindPropertyRelative(nameof(RecolorEdit.groupId)).stringValue;
            List<int> groupIndices = string.IsNullOrEmpty(groupId) ? null : FindGroupIndices(groupId);
            if (groupIndices != null)
            {
                var countContent = new GUIContent(Locales.Tr("Inspector:Edit:GroupCount", groupIndices.Count));
                float countWidth = Mathf.Min(EditorStyles.miniLabel.CalcSize(countContent).x, nameRect.width * 0.5f);
                var countRect = new Rect(nameRect.xMax - countWidth, y, countWidth, line);
                nameRect.width = Mathf.Max(0f, nameRect.width - countWidth - gap);
                EditorGUI.LabelField(countRect, countContent, EditorStyles.miniLabel);
            }

            EditorGUI.BeginChangeCheck();
            bool newEnabled = EditorGUI.Toggle(toggleRect, enabledProp.boolValue);
            if (EditorGUI.EndChangeCheck())
            {
                if (groupIndices == null) enabledProp.boolValue = newEnabled;
                else
                {
                    foreach (int i in groupIndices)
                    {
                        _edits.GetArrayElementAtIndex(i).FindPropertyRelative(nameof(RecolorEdit.enabled)).boolValue = newEnabled;
                    }
                }
            }

            // クリックしたパーツが見つからない・テクスチャが使われていない・画像が消えた編集（連結ならどれか 1 つでも）は、名前の前に警告の印を出す
            string warnTooltip = EditRowInfo.WarningTooltip(RowMembers(index, groupIndices), _usedTextures);
            if (warnTooltip != null)
            {
                const float iconWidth = 18f;
                var iconRect = new Rect(nameRect.x, y, iconWidth, line);
                nameRect.xMin += iconWidth;
                EditRowInfo.DrawWarnIcon(iconRect, warnTooltip);
            }

            EditorGUI.BeginChangeCheck();
            // 自動で付いた「編集N」はパーツの名前で見せる（書き換えたときだけ保存する）
            var shownEdit = GetEdit(index);
            string newName = EditorGUI.TextField(nameRect, shownEdit != null ? EditRowInfo.DisplayName(shownEdit) : nameProp.stringValue);
            if (EditorGUI.EndChangeCheck())
            {
                // 名前も有効トグルと同じく連結の全編集に揃える（連結は同じ設定を持つ約束）
                if (groupIndices == null) nameProp.stringValue = newName;
                else
                {
                    foreach (int i in groupIndices)
                    {
                        _edits.GetArrayElementAtIndex(i).FindPropertyRelative(nameof(RecolorEdit.name)).stringValue = newName;
                    }
                }
            }

            if (hasTargetProp.boolValue)
            {
                var shown = GetEdit(index);
                var c = shown != null ? EditRowInfo.SwatchColor(shown) : targetColorProp.colorValue;
                c.a = 1f;
                EditorGUI.DrawRect(swatchRect, c);
            }
            else
            {
                EditorGUI.DrawRect(swatchRect, Color.gray);
                GUI.Label(swatchRect, new GUIContent(string.Empty, Locales.Tr("Inspector:Edit:NoTarget")));
            }

            string modeLabel = EditRowInfo.ModeLabel(GetEdit(index));
            EditorGUI.LabelField(modeRect, modeLabel);

            // 開始ボタンと同じ条件で無効化する（Project の Prefab アセット／Play 中）
            bool persistent = EditorUtility.IsPersistent(target);
            bool playing = EditorApplication.isPlayingOrWillChangePlaymode;
            using (new EditorGUI.DisabledScope(persistent || playing))
            {
                if (GUI.Button(buttonRect, Locales.Tr("Inspector:Edit:SelectInScene"))) _selectRequestId = idProp.stringValue;
            }
        }

        /// <summary>この描画でのアバター内のメインテクスチャ（OnInspectorGUI の最初に取り直す）</summary>
        private HashSet<Texture2D> _usedTextures;

        /// <summary>行 index の編集（連結なら groupIndices の全編集）</summary>
        private IEnumerable<RecolorEdit> RowMembers(int index, List<int> groupIndices)
        {
            if (groupIndices == null)
            {
                yield return GetEdit(index);
                yield break;
            }
            foreach (int i in groupIndices) yield return GetEdit(i);
        }

        /// <summary>
        /// 標準の削除に加え、消した編集がパネルで選ばれていれば選択を外す。
        /// 「アバター全体」の連結は連結の全編集を消す
        /// </summary>
        private void RemoveEditElement(ReorderableList list)
        {
            var element = _edits.GetArrayElementAtIndex(list.index);
            string groupId = element.FindPropertyRelative(nameof(RecolorEdit.groupId)).stringValue;
            if (string.IsNullOrEmpty(groupId))
            {
                string id = element.FindPropertyRelative(nameof(RecolorEdit.id)).stringValue;
                ReorderableList.defaultBehaviours.DoRemoveButton(list);
                if (!string.IsNullOrEmpty(id) && ToolSession.CurrentEditId == id) ToolSession.CurrentEditId = null;
                return;
            }

            var indices = FindGroupIndices(groupId);
            bool removedCurrent = false;
            // 後ろから消す（前から消すと後ろの添字がずれる）
            for (int k = indices.Count - 1; k >= 0; k--)
            {
                var member = _edits.GetArrayElementAtIndex(indices[k]);
                if (member.FindPropertyRelative(nameof(RecolorEdit.id)).stringValue == ToolSession.CurrentEditId) removedCurrent = true;
                _edits.DeleteArrayElementAtIndex(indices[k]);
            }
            if (removedCurrent) ToolSession.CurrentEditId = null;
            list.index = Mathf.Clamp(indices[0], -1, _edits.arraySize - 1);
        }

        /// <summary>一覧の描画中に受けたボタン操作を、ApplyModifiedProperties の後で実行する</summary>
        private void HandleDeferredRequests(ClickRecolor component)
        {
            if (_selectRequestId != null)
            {
                string id = _selectRequestId;
                _selectRequestId = null;
                if (component.FindEdit(id) != null)
                {
                    RecolorSceneTool.Activate(component.gameObject);
                    RecolorSceneTool.SelectEdit(id);
                    SceneView.RepaintAll();
                }
                GUIUtility.ExitGUI();
            }

            // プリセットの編集は serializedObject でなく Scene の小窓と同じ PresetEditRows で component へ直接書く（id で引き直し・取り消しの名前も共通）。
            // 描画の途中で直接書くと、後の ApplyModifiedProperties が Update 時点の古い presetEdits で上書きするので、必ず Apply の後で書く
            if (_presetToggledId != null || _presetRemoveId != null)
            {
                string toggledId = _presetToggledId, removeId = _presetRemoveId;
                _presetToggledId = null;
                _presetRemoveId = null;
                bool changed = toggledId != null && PresetEditRows.SetEnabled(component, toggledId, _presetToggledValue);
                changed |= removeId != null && PresetEditRows.Remove(component, removeId);
                if (changed)
                {
                    SceneView.RepaintAll();
                    Repaint();
                }
            }

            if (_deleteMissingRequested)
            {
                _deleteMissingRequested = false;
                bool currentIsHere = component.FindEdit(ToolSession.CurrentEditId) != null;
                Undo.RecordObject(component, "Tocolo: 見つからない編集を削除");
                if (EditGroups.RemoveMissing(component) > 0)
                {
                    EditorUtility.SetDirty(component);
                    // パネルで選んでいた編集が消えたら選択を外す
                    if (currentIsHere && component.FindEdit(ToolSession.CurrentEditId) == null) ToolSession.CurrentEditId = null;
                }
                GUIUtility.ExitGUI();
            }

            if (_deleteAllRequested)
            {
                _deleteAllRequested = false;
                if (EditorUtility.DisplayDialog(
                        Locales.Tr("Inspector:Title"),
                        Locales.Tr("Inspector:Edit:DeleteAllConfirm"),
                        Locales.Tr("Inspector:Edit:DeleteAll"),
                        Locales.Tr("Inspector:Edit:Cancel")))
                {
                    // パネルで選ばれている編集がこのコンポーネントのものなら選択も外す（他のアバターの選択は残す）
                    bool currentIsHere = component.FindEdit(ToolSession.CurrentEditId) != null;
                    DeleteAll(component);
                    if (currentIsHere) ToolSession.CurrentEditId = null;
                }
                // モーダルダイアログの後は IMGUI のレイアウトが崩れるので、このイベントの描画を打ち切る
                GUIUtility.ExitGUI();
            }
        }

        /// <summary>
        /// 一覧が空という案内を出すか。プリセットの編集の行が出ているあいだは出さない
        /// （行のすぐ下に「空」と出て、件数とも食い違って読める）
        /// </summary>
        internal static bool ShowsEmptyNotice(ClickRecolor component) => CountPresetRows(component) == 0;

        private static void DrawNoEmptyNotice(Rect rect) { }

        /// <summary>［すべて削除］を押せるか。普通の編集かプリセットの編集のどちらかがあれば押せる</summary>
        internal static bool CanDeleteAll(ClickRecolor component) =>
            component != null
            && ((component.edits != null && component.edits.Count > 0)
                || (component.presetEdits != null && component.presetEdits.Count > 0));

        /// <summary>普通の編集とプリセットの編集をすべて消す。取り消し 1 回で両方戻る</summary>
        internal static void DeleteAll(ClickRecolor component)
        {
            if (component == null) return;
            Undo.RecordObject(component, "Tocolo: すべての編集を削除");
            component.edits?.Clear();
            component.presetEdits?.Clear();
            EditorUtility.SetDirty(component);
        }

        /// <summary>編集の種の Renderer のうち、メッシュの Read/Write が無効なもののメッシュ（重複なし）</summary>
        private static List<Mesh> FindUnreadableMeshes(ClickRecolor component)
        {
            var result = new List<Mesh>();
            foreach (var edit in component.edits)
            {
                if (edit == null || edit.seedRenderer == null) continue;
                var mesh = RendererMeshAccess.GetSharedMesh(edit.seedRenderer);
                if (mesh == null || mesh.isReadable || result.Contains(mesh)) continue;
                result.Add(mesh);
            }
            return result;
        }

        /// <summary>
        /// 種の Renderer のメッシュが Read/Write 無効な編集があれば、その Renderer 名を「, 」区切りで返す（重複は 1 回）。無ければ null。
        /// 島の再計算にメッシュの読み取りが要るので、無効だとその編集はプレビューに効かない
        /// </summary>
        private static string FindUnreadableRendererNames(ClickRecolor component)
        {
            List<string> names = null;
            foreach (var edit in component.edits)
            {
                if (edit == null || edit.seedRenderer == null) continue;
                var mesh = RendererMeshAccess.GetSharedMesh(edit.seedRenderer);
                if (mesh == null || mesh.isReadable) continue;
                if (names == null) names = new List<string>();
                if (!names.Contains(edit.seedRenderer.name)) names.Add(edit.seedRenderer.name);
            }
            return names != null ? string.Join(", ", names) : null;
        }
    }
}
