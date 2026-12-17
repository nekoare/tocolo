using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Decal;
using Nekoare.ClickRecolor.Editor.Localization;
using Nekoare.ClickRecolor.Editor.Masks;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>パネルの「範囲」ブロック（影響範囲のボタン・▸ 設定・範囲の広げ方・編集の削除）</summary>
    internal sealed partial class ToolPanelOverlay
    {
        /// <summary>影響範囲（島／箱の中／同じ色／似た色）のプリセット。パネル最上部に置く（ユーザー要望 2026-09-24）</summary>
        private static void DrawModeSection(GameObject root)
        {
            // ［テクスチャの残りを選択］を出すかは、影響範囲のボタンを押す前の編集で決める（押したイベントの中で行が増減すると IMGUI の並びが崩れる）
            bool showRemainingParts = IsRemainingPartsTarget(root);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(Locales.Tr("Scene:Panel:Mode"));
                GUILayout.FlexibleSpace();
                HelpMark.Draw("Help:Mode");
            }
            DrawModeHelpIfOpen();
            // 現在の編集があれば、光らせるボタン（＝次に作る編集のモード）をその編集に合わせる。選び直した編集とずれていると、
            // 下の設定の行・操作の案内（今の編集のモード）と食い違い、光っていない今のモードのボタンを押すと選び直しになって
            // 「テクスチャの残りを選択」で広げた範囲が外れる。選ぶ経路（クリック・一覧・Undo）ごとではなく、ここで毎回合わせる
            var modeComponent = root.GetComponent<ClickRecolor>();
            var currentEdit = modeComponent != null ? modeComponent.FindEdit(ToolSession.CurrentEditId) : null;
            if (currentEdit != null) ToolSession.Preset = RecolorSceneTool.PresetOf(currentEdit, ToolSession.Preset);
            // ボタンの並びは パーツ・箱の中・同じ色・似た色（「箱の中」はパーツの右。ユーザー要望 2026-09-29）。enum の値とは別
            int current = System.Array.IndexOf(ModeButtonOrder, ToolSession.Preset);
            if (current < 0) current = 0;
            string[] modeLabels =
            {
                Locales.Tr("Scene:Panel:Mode:Island"),
                Locales.Tr("Scene:Panel:Mode:Box"),
                Locales.Tr("Scene:Panel:Mode:SameColor"),
                Locales.Tr("Scene:Panel:Mode:SimilarColor"),
            };
            // 1 行の Toolbar は「一番長いボタンの幅 × 数」を求めるので、英語などで収まらないとパネルの中身ごと広がり、
            // 右寄せのボタンまで見切れる。そのときだけ「範囲」の 4 択と同じ 2 列にする（日本語は 1 行のまま）
            int selected = FitsToolbarInBlock(modeLabels)
                ? GUILayout.Toolbar(current, modeLabels)
                : GUILayout.SelectionGrid(current, modeLabels, 2);
            // 次のクリックで作る編集の選択仕様になる。色を決める前の編集（クリック直後の仮の編集）にはそのまま反映する
            // （クリックしてからモードを選び直せるように。色や暗部の明るさなどは保つ）。
            // 色を決めた編集は書き換えず、選択を外す: 次に別のモードで作ろうとして押すと、仕上げた編集の範囲が変わってしまうため
            if (selected != current)
            {
                var preset = ModeButtonOrder[selected];
                ToolSession.Preset = preset;
                var component = root.GetComponent<ClickRecolor>();
                var edit = component != null ? component.FindEdit(ToolSession.CurrentEditId) : null;
                if (edit != null && edit.IsKept)
                {
                    ToolSession.CurrentEditId = null;
                    // この下の部品（色・設定）は今の編集があるときだけ描くので、Layout で数えた並びとずれないよう描画を打ち切る
                    GUIUtility.ExitGUI();
                }
                if (edit != null)
                {
                    Undo.RecordObject(component, "Tocolo: 影響範囲を変更");
                    // 「アバター全体」の連結は色モード専用なので、プリセットを変えたら連結を解いて 1 件に戻す
                    if (EditGroups.IsWholeAvatarGroup(edit))
                    {
                        edit = EditGroups.Unlink(component, edit);
                        edit.scope = ColorScope.Contiguous;
                        ToolSession.CurrentEditId = edit.id;
                    }
                    // 島の連結（各メンバーが自分の種を持つ）はプリセットを連結の全編集に効かせる
                    EditGroups.ForEachInGroup(component, edit, e => RecolorSceneTool.ApplyPreset(e, preset));
                    // 「箱の中」に切り替えたら、箱をクリックしたパーツを囲む位置に置き直す（Scene にはその箱だけ出す。
                    // グラデーション・画像の箱は小窓「箱を表示」で出せる）
                    if (preset == RangePreset.Box)
                    {
                        SelectionBox.ResetToDefault(component, edit);
                        SelectionBox.SyncMembers(component, edit);
                        ToolSession.ChooseBoxes(edit, selection: true, gradient: false, decal: false);
                    }
                    // 覚えている範囲が「アバター全体」なら、作成時（CreateEditFromHit）と同じく連結し直す
                    // （島の連結なら現在の編集だけ残してから。SetScopeCore と同じ）
                    if (edit.mode == SelectionMode.Color && edit.scope == ColorScope.WholeAvatar)
                    {
                        if (EditGroups.IsGrouped(edit))
                        {
                            edit = EditGroups.Unlink(component, edit);
                            ToolSession.CurrentEditId = edit.id;
                        }
                        EditGroups.Link(component, edit);
                    }
                    EditorUtility.SetDirty(component);
                    // 連結のメンバーが増減したので、ハイライトする編集の集合を取り直す（同じ値なら publish しない）。
                    // ［選択範囲］が OFF でも、クリックしたときと同じく切り替えた範囲を少しの間だけ見せる（見比べながら選べるように）
                    ToolSession.BeginHighlightFlash();
                    ToolSession.PublishHighlight();
                }
            }

            if (showRemainingParts) DrawSelectWholeTextureButton(root);
        }

        /// <summary>
        /// labels を GUILayout.Toolbar（既定の button スタイル）で 1 行に並べてブロックの中に収まるか。
        /// Unity は端と中のボタンに別のスタイルを使い、余白が数 px 違うので、その分 ToolbarFitSlack だけ早めに収まらない扱いにする
        /// </summary>
        private static bool FitsToolbarInBlock(string[] labels)
        {
            var style = GUI.skin.button;
            float widest = 0f;
            foreach (string label in labels) widest = Mathf.Max(widest, style.CalcSize(new GUIContent(label)).x);
            float available = PanelWidth - BlockPadding * 2f - style.margin.horizontal;
            return widest * labels.Length + ToolbarFitSlack <= available;
        }

        private const float ToolbarFitSlack = 4f;

        /// <summary>現在の編集が［テクスチャの残りを選択］の対象か: 影響範囲がパーツの編集（「アバター全体」の連結はもとから全体なので除く）</summary>
        private static bool IsRemainingPartsTarget(GameObject root)
        {
            var component = root.GetComponent<ClickRecolor>();
            var edit = component != null ? component.FindEdit(ToolSession.CurrentEditId) : null;
            return edit != null && edit.mode == SelectionMode.Island && !EditGroups.IsWholeAvatarGroup(edit);
        }

        /// <summary>
        /// 影響範囲のボタンの真下・横並びの［残りのパーツも選ぶ］［メッシュ内だけ］（影響範囲がパーツの編集のときだけ出す。箱の中・色のモードは範囲を箱・色で決めるので要らない）。
        /// 押すと、編集（連結なら各メンバー）のテクスチャのまだ選んでいないパーツを全部、点として足し、各点の色を揃えるを OFF にする（RemainingParts）。
        /// 要らないパーツは Ctrl＋クリックで外せる
        /// </summary>
        private static void DrawSelectWholeTextureButton(GameObject root)
        {
            var component = root.GetComponent<ClickRecolor>();
            var edit = component != null ? component.FindEdit(ToolSession.CurrentEditId) : null;
            // 出すかは押す前の状態で決めているので、このイベントで影響範囲を変えたときは押せなくするだけ
            bool enabled = IsRemainingPartsTarget(root);
            using (new EditorGUI.DisabledScope(!enabled))
            {
                // 2 つを同じ幅にする（GUILayout に任せると文字の長さで幅が変わる）
                var row = GUILayoutUtility.GetRect(GUIContent.none, GUI.skin.button, GUILayout.ExpandWidth(true));
                const float gap = 2f;
                float half = Mathf.Floor((row.width - gap) * 0.5f);
                var left = new Rect(row.x, row.y, half, row.height);
                var right = new Rect(row.x + half + gap, row.y, row.width - half - gap, row.height);
                var whole = new GUIContent(Locales.Tr("Scene:Panel:SelectWholeTexture"), Locales.Tr("Scene:Panel:SelectWholeTextureTooltip"));
                var mesh = new GUIContent(Locales.Tr("Scene:Panel:SelectMeshRemaining"), Locales.Tr("Scene:Panel:SelectMeshRemainingTooltip"));
                if (GUI.Button(left, whole) && enabled) AddRemainingParts(component, edit, false);
                if (GUI.Button(right, mesh) && enabled) AddRemainingParts(component, edit, true);
            }
        }

        /// <summary>連結のメンバーごとに残りのパーツを足す（seedMeshesOnly ならメンバーごとに自分の点が乗っているメッシュの中だけ）</summary>
        private static void AddRemainingParts(ClickRecolor component, RecolorEdit edit, bool seedMeshesOnly)
        {
            Undo.RecordObject(component, seedMeshesOnly ? "Tocolo: メッシュ内の残りのパーツも選ぶ" : "Tocolo: 残りのパーツも選ぶ");
            EditGroups.ForEachInGroup(component, edit, e =>
            {
                // 古い「全体」の印はテクスチャ全体の意味なので、メッシュ内だけでもまずパーツの集まりに置き換える（範囲は狭めない）
                if (e.wholeTexture)
                {
                    RemainingParts.ConvertLegacyWholeTexture(component, e);
                    return;
                }
                RemainingParts.Add(component, e, seedMeshesOnly);
                // 全体で 1 つの明るさの分布にする（パーツごとに揃えると、テクスチャ全体を選んだときと見た目が変わる）
                e.perSeedStats = false;
            });
            EditorUtility.SetDirty(component);
            SceneView.RepaintAll();
        }

        /// <summary>
        /// 「色」ブロックの中身（現在の編集があるとき）。元の色・新しい色（16 進入力）・ホイール・HSV／RGB・最近の色・
        /// 種ごとの色揃え・陰影の暗さ・強さを出す。現在の編集が連結（「アバター全体」・島の連結）なら、変更は連結の全編集に効かせる（EditGroups.ForEachInGroup）
        /// </summary>
        private static void DrawHairToolNotice(NDMF.HairToolRole role)
        {
            switch (role)
            {
                case NDMF.HairToolRole.Over:
                    EditorGUILayout.HelpBox(Locales.Tr("Scene:Panel:HairToolOver"), MessageType.Info);
                    break;
                case NDMF.HairToolRole.Merged:
                    EditorGUILayout.HelpBox(Locales.Tr("Scene:Panel:HairToolMerged"), MessageType.Warning);
                    break;
                case NDMF.HairToolRole.Legacy:
                    EditorGUILayout.HelpBox(Locales.Tr("Scene:Panel:HairToolNotice"), MessageType.Warning);
                    break;
            }
        }

        /// <summary>
        /// 範囲ブロックの「▸ 設定」の中身: マテリアルをまたいで選ぶ・隠れている範囲も選ぶ（ツール全体。次のクリックに効く）と、
        /// 現在の編集があれば 箱の中の色を揃える（箱の中）・ゴマ塩除去（同じ色・似た色）・はみ出し幅。連結なら連結の全編集に効かせる
        /// </summary>
        private static void DrawRangeSettings(ClickRecolor component, RecolorEdit edit)
        {
            // 別のマテリアル（テクスチャ）の島も同じ編集に足せるか（島の連結）。既定 OFF
            bool cross = WithHelp("Help:CrossTexture",
                () => EditorGUILayout.ToggleLeft(Locales.Tr("Scene:Panel:CrossTexture"), ToolSession.CrossTextureEnabled));
            if (cross != ToolSession.CrossTextureEnabled)
            {
                ToolSession.CrossTextureEnabled = cross;
                // 「箱の中」の編集は、ON なら箱に触れる他テクスチャのメンバーを作り、OFF なら外して 1 テクスチャに戻す
                if (edit != null && edit.mode == SelectionMode.Box)
                {
                    Undo.RecordObject(component, "Tocolo: マテリアルをまたいで選ぶ");
                    SelectionBox.SyncMembers(component, edit);
                }
            }

            // 矩形選択で奥に隠れている島も拾うか（UV アイランドモードの矩形選択だけに効く）。既定 OFF
            bool hidden = WithHelp("Help:SelectHidden",
                () => EditorGUILayout.ToggleLeft(Locales.Tr("Scene:Panel:SelectHidden"), ToolSession.SelectHiddenEnabled));
            if (hidden != ToolSession.SelectHiddenEnabled) ToolSession.SelectHiddenEnabled = hidden;

            if (edit == null) return;
            // モードはこのイベント内で変わらないので、部品の数は Layout と Repaint で揃う
            if (edit.mode == SelectionMode.Box)
            {
                bool perPart = WithHelp("Help:BoxPerPartStats",
                    () => EditorGUILayout.ToggleLeft(Locales.Tr("Scene:Select:BoxPerPartStats"), edit.boxPerPartStats));
                if (perPart != edit.boxPerPartStats)
                {
                    Undo.RecordObject(component, "Tocolo: パーツごとに色を揃えるかを変更");
                    EditGroups.ForEachInGroup(component, edit, e => e.boxPerPartStats = perPart);
                    EditorUtility.SetDirty(component);
                }
            }
            // ［このパーツだけ］・分けたパーツの画質は、要るときだけ出る小窓「このパーツだけ」（SeparatePartOverlay）に置く
            // ゴマ塩除去は色モードだけ（UV アイランドモードは島単位なので不要）
            if (edit.mode == SelectionMode.Color)
            {
                EditorGUI.BeginChangeCheck();
                int cleanup = WithHelp("Help:Cleanup",
                    () => EditorGUILayout.IntSlider(Locales.Tr("Scene:Select:Cleanup"), edit.cleanupRadius, 0, 2));
                if (EditorGUI.EndChangeCheck())
                {
                    BeginDragIfGrabbing("Tocolo: 選択の設定を変更");
                    Undo.RecordObject(component, "Tocolo: 選択の設定を変更");
                    EditGroups.ForEachInGroup(component, edit, e => e.cleanupRadius = cleanup);
                    EditorUtility.SetDirty(component);
                }
            }

            EditorGUI.BeginChangeCheck();
            int padding = WithHelp("Help:Padding",
                () => EditorGUILayout.IntSlider(Locales.Tr("Scene:Color:Padding"), edit.padding, -5, 32));
            if (EditorGUI.EndChangeCheck())
            {
                BeginDragIfGrabbing("Tocolo: はみ出し幅を変更");
                Undo.RecordObject(component, "Tocolo: はみ出し幅を変更");
                EditGroups.ForEachInGroup(component, edit, e => e.padding = padding);
                EditorUtility.SetDirty(component);
            }
        }

        /// <summary>範囲ブロックの「▸ 設定」の中に、既定から変えた物があるか（畳んだままでも効いていることに気付けるように見出しで知らせる）</summary>
        private static bool RangeSettingsChanged(ClickRecolor component, RecolorEdit edit)
        {
            if (ToolSession.CrossTextureEnabled || ToolSession.SelectHiddenEnabled) return true;
            if (edit == null) return false;
            if (edit.padding != DefaultEdit.padding) return true;
            // 「なぞって調整」は畳んだ中にあるので、なぞった跡があれば閉じていても気づけるようにする
            if (RecolorSceneTool.CanPaint(edit))
            {
                if (edit.paintEdgeOffset != DefaultEdit.paintEdgeOffset) return true;
                bool hasAdjust = false;
                EditGroups.ForEachInGroup(component, edit, e => hasAdjust |= e.HasPaintAdjust);
                if (hasAdjust) return true;
            }
            if (edit.mode == SelectionMode.Box && edit.boxPerPartStats != DefaultEdit.boxPerPartStats) return true;
            return edit.mode == SelectionMode.Color && edit.cleanupRadius != DefaultEdit.cleanupRadius;
        }

        /// <summary>画像の「▸ 設定」の中に、既定（シール・なめらかに貼る・ノーマルも反映・比率を保つ）から変えた物があるか</summary>
        private static bool DecalSettingsChanged(RecolorEdit edit)
        {
            // 「向きも面に合わせる」は箱で貼るときだけの設定なので、箱で貼る時点で「変更あり」になる
            if (DecalBox.PlacementOf(edit) != DecalPlacement.Sticker) return true;
            return edit.decalSmooth != DefaultEdit.decalSmooth
                || edit.decalNormal != DefaultEdit.decalNormal
                || edit.decalKeepAspect != DefaultEdit.decalKeepAspect;
        }

        /// <summary>「変更あり」の比較に使う既定値（フィールドの初期値。新しい編集もこの値で作る）</summary>
        private static readonly RecolorEdit DefaultEdit = new RecolorEdit();

        /// <summary>
        /// 各ブロックの末尾の「▸ 設定」の見出し（changed なら「設定（変更あり）」）。押す前の開閉を返す（押したイベントの中で部品の数が変わらないよう、
        /// 呼び出し側は戻り値で中身を出すか決める）。開閉はプロジェクトごとのユーザー設定（UserSettings）に覚える:
        /// EditorPrefs だと全プロジェクトで共有になり、SessionState だと Unity を閉じると忘れる
        /// </summary>
        private static bool DrawSettingsFoldout(string key, bool changed)
        {
            bool open = EditorUserSettings.GetConfigValue(key) == "1";
            bool next = EditorGUILayout.Foldout(open, Locales.Tr(changed ? "Scene:Panel:SettingsChanged" : "Scene:Panel:Settings"), true);
            if (next != open) EditorUserSettings.SetConfigValue(key, next ? "1" : "0");
            return open;
        }

        /// <summary>
        /// 選択の設定。色モードの編集ではしきい値・ぼかし・範囲・ゴマ塩除去、島モードではゴマ塩除去だけを出す。
        /// 変えるとマスクを作り直す（MaskCache の鍵に入っている）。ドラッグ中・数値入力中の変更は Undo 1 回にまとめる。
        /// 連結（「アバター全体」・島の連結）なら連結の全編集に効かせる。範囲の切り替えで連結を作る／解く（SetScopeCore）。
        /// 操作後の現在の編集を返す（連結を解いたときは残した編集）
        /// </summary>
        private static RecolorEdit DrawSelectionSettings(ClickRecolor component, RecolorEdit edit)
        {
            // モードはこのイベント内で変わらないので、部品の数は Layout と Repaint で揃う
            bool colorMode = edit.mode == SelectionMode.Color;
            bool boxMode = edit.mode == SelectionMode.Box;
            float threshold = edit.threshold;
            float feather = edit.feather;
            ColorScope scope = edit.scope;

            EditorGUI.BeginChangeCheck();
            if (boxMode)
            {
                // 箱の中: 面のぼかしだけ（箱の位置・大きさは Scene のハンドル）
                feather = WithHelp("Help:BoxFeather",
                    () => EditorGUILayout.Slider(Locales.Tr("Scene:Select:BoxFeather"), edit.feather, 0f, 1f));
            }
            if (colorMode)
            {
                threshold = WithHelp("Help:Threshold",
                    () => EditorGUILayout.Slider(Locales.Tr("Scene:Select:Threshold"), edit.threshold, 0f, 1f));
                feather = WithHelp("Help:Feather",
                    () => EditorGUILayout.Slider(Locales.Tr("Scene:Select:Feather"), edit.feather, 0f, 1f));
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(Locales.Tr("Scene:Select:Scope"));
                    GUILayout.FlexibleSpace();
                    HelpMark.Draw("Help:Scope");
                }
                HelpMark.DrawBoxIfOpen("Help:Scope");
                // 並びは ColorScope の値の順（Contiguous = 0, Island = 1, WholeTexture = 2, WholeAvatar = 3）。
                // 4 つを 1 行に並べるとパネル幅に収まらないので 2 列にする
                scope = (ColorScope)GUILayout.SelectionGrid((int)edit.scope, new[]
                {
                    Locales.Tr("Scene:Select:Scope:Contiguous"),
                    Locales.Tr("Scene:Select:Scope:Island"),
                    Locales.Tr("Scene:Select:Scope:Whole"),
                    Locales.Tr("Scene:Select:Scope:WholeAvatar"),
                }, 2);
            }
            // お手本に合わせる編集は「アバター全体」にしない: 連結は統計を連結でまとめる仕組みで、テクスチャごとの髪全体の統計と噛み合わない
            if (edit.matchEnabled && scope == ColorScope.WholeAvatar && edit.scope != ColorScope.WholeAvatar)
            {
                scope = edit.scope;
                ToolSession.ShowTransientNotice("Scene:Match:NoWholeAvatar");
            }
            if (EditorGUI.EndChangeCheck())
            {
                BeginDragIfGrabbing("Tocolo: 選択の設定を変更");
                Undo.RecordObject(component, "Tocolo: 選択の設定を変更");
                if (scope != edit.scope)
                {
                    edit = SetScopeCore(component, edit, scope);
                    // 次に作る色モードの編集（ApplyPreset）もこの範囲にする
                    ToolSession.ColorScopePreference = scope;
                }
                EditGroups.ForEachInGroup(component, edit, e =>
                {
                    e.threshold = threshold;
                    e.feather = feather;
                });
                EditorUtility.SetDirty(component);
            }
            return edit;
        }

        /// <summary>
        /// パーツモードの編集の「なぞって調整」（範囲ブロックの「▸ 設定」の中）: ［足す］［消す］（押すと道具を持ち、もう一度押すと置く）・ブラシの太さ・［なぞりを削除］。
        /// 操作の案内は右下の操作の案内（HintOverlay）に出す。ここに道具を持っている間だけの行を足すと、Scene の Esc で道具を置いたときに
        /// Layout と次のイベントの間で行の数が変わり、IMGUI の並びが崩れる
        /// </summary>
        private static void DrawPaintAdjust(ClickRecolor component, RecolorEdit edit)
        {
            var brush = ToolSession.Brush;
            // Ctrl を押している間は、なぞると効く方のボタンを光らせる（RecolorSceneTool.StrokeState と同じ入れ替え）。
            // 見た目だけなので Repaint のときだけ入れ替える（押したときの判定は持っている道具のまま）
            var shown = brush;
            var current = Event.current;
            if (current.type == EventType.Repaint && brush != BrushMode.None && (current.control || current.command))
            {
                shown = brush == BrushMode.Add ? BrushMode.Remove : BrushMode.Add;
            }
            bool hasAdjust = false;
            EditGroups.ForEachInGroup(component, edit, e => hasAdjust |= e.HasPaintAdjust);

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label(Locales.Tr("Scene:Paint:Label"));
                GUILayout.FlexibleSpace();
                HelpMark.Draw("Help:Paint");
            }
            HelpMark.DrawBoxIfOpen("Help:Paint");
            using (new EditorGUILayout.HorizontalScope())
            {
                bool add = GUILayout.Toggle(shown == BrushMode.Add, Locales.Tr("Scene:Paint:Add"), GUI.skin.button);
                bool remove = GUILayout.Toggle(shown == BrushMode.Remove, Locales.Tr("Scene:Paint:Remove"), GUI.skin.button);
                // 押されたかは渡した値（shown）と比べる。Toggle は Repaint では渡した値をそのまま返すので、
                // 持っている道具（brush）と比べると、Ctrl で見た目を入れ替えた描画のたびに「押された」と見なして道具を置いてしまう
                if (add != (shown == BrushMode.Add)) ToolSession.Brush = add ? BrushMode.Add : BrushMode.None;
                else if (remove != (shown == BrushMode.Remove)) ToolSession.Brush = remove ? BrushMode.Remove : BrushMode.None;
                if (ToolSession.Brush != brush) SceneView.RepaintAll();
            }
            // ブラシの 2 行は、見出しの幅を長い方に合わせ（パネルの既定の 70px では「ブラシのはみ出し」が切れる）、
            // 太さの行にも「？」と同じ幅の空きを置いて、2 本のスライダーの幅を揃える
            string sizeLabel = Locales.Tr("Scene:Paint:Size");
            string edgeLabel = Locales.Tr("Scene:Paint:EdgeOffset");
            float previousLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Max(previousLabelWidth,
                Mathf.Max(EditorStyles.label.CalcSize(new GUIContent(sizeLabel)).x, EditorStyles.label.CalcSize(new GUIContent(edgeLabel)).x) + 4f);
            float radius;
            int edgeOffset;
            try
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    radius = EditorGUILayout.Slider(sizeLabel, ToolSession.BrushRadius, ToolSession.MinBrushRadius, ToolSession.MaxBrushRadius);
                    GUILayoutUtility.GetRect(HelpMark.ButtonWidth, EditorGUIUtility.singleLineHeight, EditorStyles.miniButton, GUILayout.Width(HelpMark.ButtonWidth));
                }
                EditorGUI.BeginChangeCheck();
                edgeOffset = WithHelp("Help:PaintEdgeOffset", () => EditorGUILayout.IntSlider(edgeLabel, edit.paintEdgeOffset, -8, 8));
                if (EditorGUI.EndChangeCheck())
                {
                    BeginDragIfGrabbing("Tocolo: ブラシのはみ出しを変更");
                    Undo.RecordObject(component, "Tocolo: ブラシのはみ出しを変更");
                    EditGroups.ForEachInGroup(component, edit, e => e.paintEdgeOffset = edgeOffset);
                    EditorUtility.SetDirty(component);
                }
            }
            finally
            {
                EditorGUIUtility.labelWidth = previousLabelWidth;
            }
            if (!Mathf.Approximately(radius, ToolSession.BrushRadius))
            {
                ToolSession.BrushRadius = radius;
                // 動かしている間は、Scene のクリック位置のまわりにブラシの太さの円を出す（数字だけでは太さが分かりにくい）
                ToolSession.BrushSizePreview = true;
                SceneView.RepaintAll();
            }
            else if (ToolSession.BrushSizePreview && GUIUtility.hotControl == 0)
            {
                // スライダーを放した（掴んでいる部品が無くなった）ら円を消す
                ToolSession.BrushSizePreview = false;
                SceneView.RepaintAll();
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(!hasAdjust))
                {
                    if (GUILayout.Button(Locales.Tr("Scene:Paint:Reset"), GUILayout.ExpandWidth(false)) && hasAdjust)
                    {
                        Undo.RecordObject(component, "Tocolo: なぞった調整を戻す");
                        EditGroups.ForEachInGroup(component, edit, e => PaintAdjustStore.SetImage(e, null));
                        EditorUtility.SetDirty(component);
                    }
                }
            }
        }

        /// <summary>
        /// 範囲を変える（Undo 記録つき）。単独の編集を「アバター全体」にすると他のテクスチャ分を作って連結し、
        /// 連結を他の範囲に戻すと他のテクスチャ分を削除して 1 件に戻す（確認なし・Undo 可）。
        /// 操作後の現在の編集（連結を解いたときは残した編集）を返し、CurrentEditId もそれにする
        /// </summary>
        internal static RecolorEdit ChangeScope(ClickRecolor component, RecolorEdit edit, ColorScope scope)
        {
            if (component == null || edit == null || edit.scope == scope) return edit;
            Undo.RecordObject(component, "Tocolo: 範囲を変更");
            var current = SetScopeCore(component, edit, scope);
            EditorUtility.SetDirty(component);
            return current;
        }

        /// <summary>ChangeScope の中身（Undo.RecordObject・SetDirty は呼び出し側）</summary>
        private static RecolorEdit SetScopeCore(ClickRecolor component, RecolorEdit edit, ColorScope scope)
        {
            var current = edit;
            if (scope == ColorScope.WholeAvatar)
            {
                if (EditGroups.IsWholeAvatarGroup(edit)) EditGroups.ForEachInGroup(component, edit, e => e.scope = scope);
                else
                {
                    // 島の連結（各メンバーが自分の種を持つ）は、現在の編集だけ残してから「アバター全体」にする
                    if (EditGroups.IsGrouped(edit)) current = EditGroups.Unlink(component, edit);
                    // Link が範囲を WholeAvatar にし、他のテクスチャ分を同じ設定で足す
                    EditGroups.Link(component, current);
                }
            }
            else
            {
                if (EditGroups.IsWholeAvatarGroup(edit))
                {
                    current = EditGroups.Unlink(component, edit);
                    current.scope = scope;
                }
                else
                {
                    // 単独の編集・島の連結は範囲だけ変える（島の連結なら全メンバー）
                    EditGroups.ForEachInGroup(component, edit, e => e.scope = scope);
                }
            }
            if (current.id != ToolSession.CurrentEditId) ToolSession.CurrentEditId = current.id;
            // 連結のメンバーが増減したので、ハイライトする編集の集合を取り直す（同じ値なら publish しない）
            else ToolSession.PublishHighlight();
            return current;
        }

        /// <summary>編集を削除する（連結（「アバター全体」・島の連結）なら連結ごと。Undo 記録つき）。パネルの選択も外す</summary>
        internal static void DeleteEdit(ClickRecolor component, RecolorEdit edit)
        {
            if (component == null || edit == null) return;
            Undo.RecordObject(component, "Tocolo: 編集を削除");
            EditGroups.RemoveGroup(component, edit);
            EditorUtility.SetDirty(component);
            ToolSession.CurrentEditId = null;
        }
    }
}
