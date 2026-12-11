using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.NDMF;
using Nekoare.ClickRecolor.Editor.Picking;
using Nekoare.ClickRecolor.Editor.Pipeline;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>ツールバーの「影響範囲」3 ボタンに対応するプリセット（島＝島モード、同じ色／似た色＝色モード。値は RecolorSceneTool.ApplyPreset）</summary>
    internal enum RangePreset { Island = 0, SameColor = 1, SimilarColor = 2, Box = 3 }

    /// <summary>なぞって調整の道具（パネルの［なぞって足す］［なぞって消す］）。None なら道具を持っていない（ふつうのパーツ選び）</summary>
    internal enum BrushMode { None = 0, Add = 1, Remove = 2 }

    /// <summary>ツールのエディタ状態。コンポーネントには保存しない（ビルドに乗せない）</summary>
    internal static class ToolSession
    {
        private const string KeyRoot = "ClickRecolor.ActiveRoot";
        private const string KeyPreset = "ClickRecolor.Preset";
        private const string KeyCurrentEdit = "ClickRecolor.CurrentEditId";
        private const string KeyHighlight = "ClickRecolor.HighlightEnabled";
        private const string KeyColorScope = "ClickRecolor.ColorScopePreference";
        private const string KeyDecalFollowSurface = "ClickRecolor.DecalDragFollowsSurface";

        public static RangePreset Preset
        {
            get => (RangePreset)SessionState.GetInt(KeyPreset, (int)RangePreset.Island);
            set => SessionState.SetInt(KeyPreset, (int)value);
        }

        /// <summary>
        /// 色モード（同じ色／似た色）の編集を作るときの範囲。パネルで範囲を変えると覚える（既定はつながった範囲）。
        /// ApplyPreset が使う。「アバター全体」なら作成時に連結される
        /// </summary>
        public static ColorScope ColorScopePreference
        {
            get => (ColorScope)SessionState.GetInt(KeyColorScope, (int)ColorScope.Contiguous);
            set => SessionState.SetInt(KeyColorScope, (int)value);
        }

        /// <summary>プリセットから導かれる選択モード（島＝Island、同じ色／似た色＝Color、箱の中＝Box）</summary>
        public static SelectionMode Mode => Preset switch
        {
            RangePreset.Island => SelectionMode.Island,
            RangePreset.Box => SelectionMode.Box,
            _ => SelectionMode.Color,
        };

        /// <summary>
        /// Scene に出す箱を選んだ編集の id（小窓「箱を表示」のボタン。ユーザー要望 2026-10-05）。コンポーネントには保存せず、
        /// その編集を選んでいる間だけ効く（別の編集を選ぶ・ツールを閉じると既定に戻る）
        /// </summary>
        public static string BoxChoiceEditId { get; set; }
        private static bool s_selectionBoxChosen;
        private static bool s_gradientBoxChosen;
        private static bool s_decalBoxChosen;
        /// <summary>選んだときの「箱の中」・グラデーション・画像の有無。Undo・モードの切り替えなどで変わったら選択は捨てて既定に戻す</summary>
        private static bool s_choiceHasSelectionBox;
        private static bool s_choiceGradientEnabled;
        private static bool s_choiceDecalEnabled;

        /// <summary>「箱の中」の範囲の箱を使う編集か（テクスチャ全体に広げている間は箱が範囲に関係しないので使わない）</summary>
        public static bool HasSelectionBox(RecolorEdit edit) =>
            edit != null && edit.mode == SelectionMode.Box && !edit.wholeTexture;

        /// <summary>
        /// Scene に「箱の中」の範囲の箱を出すか。既定は、グラデーションか画像も ON なら出さない
        /// （どの箱も既定は選択範囲の外接で、ギズモが重なるため。既定で出すのは 画像 → グラデーション → 範囲 の順に 1 つだけ）
        /// </summary>
        public static bool ShowsSelectionBox(RecolorEdit edit)
        {
            if (!HasSelectionBox(edit)) return false;
            return HasBoxChoice(edit) ? s_selectionBoxChosen : !edit.gradientEnabled && !edit.decalEnabled;
        }

        /// <summary>Scene にグラデーションの箱を出すか。既定は、画像も ON なら出さない</summary>
        public static bool ShowsGradientBox(RecolorEdit edit)
        {
            if (edit == null || !edit.gradientEnabled) return false;
            return HasBoxChoice(edit) ? s_gradientBoxChosen : !edit.decalEnabled;
        }

        /// <summary>Scene に画像の箱を出すか（既定は出す）</summary>
        public static bool ShowsDecalBox(RecolorEdit edit)
        {
            if (edit == null || !edit.decalEnabled) return false;
            return HasBoxChoice(edit) ? s_decalBoxChosen : true;
        }

        /// <summary>この編集で出す箱を決める（小窓のボタン、「箱の中」に切り替えたとき、グラデーション・画像を ON にしたとき）</summary>
        public static void ChooseBoxes(RecolorEdit edit, bool selection, bool gradient, bool decal)
        {
            if (edit == null) return;
            BoxChoiceEditId = edit.id;
            s_selectionBoxChosen = selection;
            s_gradientBoxChosen = gradient;
            s_decalBoxChosen = decal;
            s_choiceHasSelectionBox = HasSelectionBox(edit);
            s_choiceGradientEnabled = edit.gradientEnabled;
            s_choiceDecalEnabled = edit.decalEnabled;
        }

        private static bool HasBoxChoice(RecolorEdit edit) =>
            BoxChoiceEditId != null && edit.id == BoxChoiceEditId && HasSelectionBox(edit) == s_choiceHasSelectionBox
            && edit.gradientEnabled == s_choiceGradientEnabled && edit.decalEnabled == s_choiceDecalEnabled;

        /// <summary>
        /// 最後のクリックが当たった、メッシュの Read/Write が無効で選べない Renderer。パネルに案内と［Read/Write を有効にする］を出す。
        /// 次に何かを選べたとき・ツールの終了・対象の切り替えで消える（ユーザー報告 2026-09-29: 後から追加したアイテムが選べない）
        /// </summary>
        public static Renderer UnreadableRenderer { get; set; }

        /// <summary>
        /// 最後のクリックの場所に lilToon の 2nd／3rd が重なっていたときの案内（LilToonLayerOverlap）。
        /// 出すのは LayerNoticeEditId の編集を選んでいる間だけ（別の編集に切り替えたら出さない）
        /// </summary>
        public static Picking.LilToonLayerOverlap.Result LayerNotice { get; set; }
        public static string LayerNoticeEditId { get; set; }

        /// <summary>最後のクリックの対象アバターに TexTransTool があるか（TexTransToolDetector）。LayerNoticeEditId の編集を選んでいる間だけ案内する</summary>
        public static bool TexTransToolNotice { get; set; }

        /// <summary>最後にクリックした結果（Repaint で描く）。ドメインリロードで消えてよい</summary>
        public static PickHit? LastPick;

        /// <summary>最後にクリックした位置の見本色（クリック時に 1 回だけ取る）。取れなければ null</summary>
        public static Color? LastPickColor;

        /// <summary>マウスが乗っている位置の判定結果（ホバーの丸を Repaint で描く）。外れていれば null。ドメインリロードで消えてよい</summary>
        public static PickHit? HoverPick;

        /// <summary>
        /// パネルの色欄が操作する編集の id（最後にクリックで作った編集）。未設定は null。
        /// 編集そのものは Undo で List ごと入れ替わるので参照を持たず、使うたびに ClickRecolor.FindEdit で引く
        /// </summary>
        public static string CurrentEditId
        {
            get
            {
                string id = SessionState.GetString(KeyCurrentEdit, "");
                return string.IsNullOrEmpty(id) ? null : id;
            }
            set
            {
                // お手本選びは選んだ時点の編集に掛けるものなので、編集を切り替えたらやめる（別の編集を黙ってお手本に合わせるに変えない）
                if ((value ?? "") != SessionState.GetString(KeyCurrentEdit, "")) MatchPickActive = false;
                // パネルに出すのは普通の編集かプリセットの編集のどちらか 1 つ
                if (value != null) CurrentPresetId = null;
                SessionState.SetString(KeyCurrentEdit, value ?? "");
                PublishHighlight();
            }
        }

        /// <summary>一時メッセージ（Ctrl＋クリックで種を足せなかった理由など）を出しておく秒数</summary>
        public const double TransientNoticeSeconds = 3.0;

        private static string s_transientNoticeKey;
        private static object[] s_transientNoticeArgs;
        private static double s_transientNoticeUntil;

        /// <summary>
        /// パネルに一時的に出すメッセージの翻訳キー。出してから TransientNoticeSeconds 秒を過ぎたら null。
        /// エディタ上の案内のためだけなので、ドメインリロードで消えてよい
        /// </summary>
        public static string TransientNotice =>
            s_transientNoticeKey != null && EditorApplication.timeSinceStartup < s_transientNoticeUntil ? s_transientNoticeKey : null;

        /// <summary>一時メッセージ（TransientNotice）の書式の引数（{0} など）。引数が無ければ空の配列</summary>
        public static object[] TransientNoticeArgs => s_transientNoticeArgs ?? System.Array.Empty<object>();

        /// <summary>翻訳キー key の一時メッセージを TransientNoticeSeconds 秒だけ出す（前のメッセージは置き換える）。args は書式の引数</summary>
        public static void ShowTransientNotice(string key, params object[] args)
        {
            s_transientNoticeKey = key;
            s_transientNoticeArgs = args;
            s_transientNoticeUntil = EditorApplication.timeSinceStartup + TransientNoticeSeconds;
        }

        /// <summary>
        /// 編集 id → 種のチャートに同じ UV を使う別のパーツがあるか。編集作成時に 1 回だけ計算して覚える。
        /// エディタ上の注記のためだけなので、ドメインリロードで消えてよい（消えたら注記が出ないだけ）
        /// </summary>
        private static readonly Dictionary<string, bool> s_hasTwin = new Dictionary<string, bool>();

        /// <summary>
        /// 現在の編集（CurrentEditId）の種のチャートに、同じ UV を使う別のパーツがあるか（UvTwinDetector）。
        /// 覚えていない編集は false
        /// </summary>
        public static bool CurrentEditHasTwin
        {
            get
            {
                string id = CurrentEditId;
                return id != null && s_hasTwin.TryGetValue(id, out var hasTwin) && hasTwin;
            }
        }

        /// <summary>編集 editId の双子判定の結果を覚える（CurrentEditHasTwin が読む）</summary>
        public static void SetEditHasTwin(string editId, bool hasTwin)
        {
            if (string.IsNullOrEmpty(editId)) return;
            s_hasTwin[editId] = hasTwin;
        }

        private static bool s_eyedropperActive;

        /// <summary>
        /// スポイト中か（ON の間、Scene の次のクリックでその場所の元の色を編集中の色に入れる。取ったら OFF）。ツール終了で消える。
        /// OFF にしたときは Scene のカーソルを標準に戻す（ON 中は RecolorSceneTool が十字のカーソルを出す）
        /// </summary>
        public static bool EyedropperActive
        {
            get => s_eyedropperActive;
            set
            {
                if (s_eyedropperActive == value) return;
                s_eyedropperActive = value;
                // スポイトと筆は同時に持たない（どちらも次のクリックの意味を変えるため）
                if (value)
                {
                    s_brush = BrushMode.None;
                    s_matchPickActive = false;
                    s_tipPickActive = false;
                    StopPresetJoin();
                }
                if (!value) Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            }
        }

        private static bool s_matchPickActive;

        /// <summary>
        /// お手本を選んでいる最中か（ON の間、Scene の次のクリックで当たった Renderer とマテリアル枠を今の編集のお手本にする。選んだら OFF）。
        /// ツール終了で消える。スポイト・筆とは同時に持たない（どれも次のクリックの意味を変えるため）
        /// </summary>
        public static bool MatchPickActive
        {
            get => s_matchPickActive;
            set
            {
                if (s_matchPickActive == value) return;
                s_matchPickActive = value;
                if (value)
                {
                    s_brush = BrushMode.None;
                    s_eyedropperActive = false;
                    s_tipPickActive = false;
                    StopPresetJoin();
                }
                if (!value) Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            }
        }

        private static bool s_tipPickActive;

        /// <summary>
        /// 毛先からの長さを Scene で選んでいる最中か（ON の間、Scene の髪をクリック・なぞると、その場所まで毛先の色が入る長さにする。離したら OFF）。
        /// ツール終了・Esc で消える。スポイト・お手本選び・筆とは同時に持たない（どれも次のクリックの意味を変えるため）
        /// </summary>
        public static bool TipPickActive
        {
            get => s_tipPickActive;
            set
            {
                if (s_tipPickActive == value) return;
                s_tipPickActive = value;
                if (value)
                {
                    s_brush = BrushMode.None;
                    s_eyedropperActive = false;
                    s_matchPickActive = false;
                    StopPresetJoin();
                }
                if (!value) Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            }
        }

        private static bool s_presetJoinActive;

        /// <summary>
        /// プリセットの「同じ色にする」を Scene で選んでいる最中か（ON の間、Scene のクリックで「移す所」→「合わせる先」の順に選ぶ。2 つ選んだら OFF）。
        /// ツール終了・Esc で消える。スポイト・お手本選び・長さ選び・筆とは同時に持たない（どれも次のクリックの意味を変えるため）
        /// </summary>
        public static bool PresetJoinActive
        {
            get => s_presetJoinActive;
            set
            {
                if (s_presetJoinActive == value) return;
                s_presetJoinActive = value;
                PresetJoinFrom = null;
                if (value)
                {
                    s_brush = BrushMode.None;
                    s_eyedropperActive = false;
                    s_matchPickActive = false;
                    s_tipPickActive = false;
                }
                if (!value) Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            }
        }

        /// <summary>「同じ色にする」で 1 つ目に選んだ「移す所」の島（まだなら null）</summary>
        internal static Preset.PresetJoins.IslandInfo? PresetJoinFrom;

        /// <summary>「同じ色にする」を始めたプリセットの編集の id（選び中に別のプリセットへ切り替えたら、選んだ島の種が別の編集の物になるのでやめる）</summary>
        internal static string PresetJoinPresetId;

        // ほかの道具の setter から呼ぶ（カーソルはその道具が出すので戻さない）
        private static void StopPresetJoin()
        {
            s_presetJoinActive = false;
            PresetJoinFrom = null;
        }

        /// <summary>
        /// 色バーで「まとめて変える」色の 16 進（"RRGGBB"）。していないときは null。入っている間、色バーの色見本を押すと、
        /// この色を使っている所がまとめて変わる。ツール終了・Esc で消える。
        /// スポイトなどの道具とは別に持つ（Scene のクリックの意味は変えないので、道具を持ってもやめない）
        /// </summary>
        internal static string BulkColorHex { get; set; }

        /// <summary>
        /// 色バーのプリセットを当てる適用先（Hierarchy からドラッグした GameObject）。対象を変えると空にする。
        /// コンポーネントに保存しない: 当てた適用先はプリセットの編集が覚えるので、ここは次に当てる先の入力欄にすぎない
        /// </summary>
        internal static readonly List<GameObject> PresetTargets = new List<GameObject>();

        /// <summary>
        /// 適用先に最後に当てたプリセットの編集の id。適用先を一覧で変えてから当てたとき、この編集を新しい適用先に差し替える。
        /// 適用先を空にしたら忘れる（次に入れた物は別の編集として足す）
        /// </summary>
        internal static string PresetEditId;

        /// <summary>
        /// パネルで調整しているプリセットの編集の id（編集一覧の行を押して選ぶ）。普通の編集を選ぶと外れる。
        /// SessionState に置かないのは、ドメインリロード後に選び直す手間が小さく、古い id が残って何も出ないよりよいため
        /// </summary>
        internal static string CurrentPresetId
        {
            get => s_currentPresetId;
            set
            {
                if (s_currentPresetId == value) return;
                s_currentPresetId = value;
                // 「同じ色にする」の選び中に別のプリセットへ移ったら、選んだ種の番号が前の編集の物なのでやめる
                if (PresetJoinActive && PresetJoinPresetId != value) PresetJoinActive = false;
            }
        }

        private static string s_currentPresetId;

        /// <summary>
        /// オーバーレイ（パネル・案内）が受けた Esc で、次のクリックの意味を変える道具（スポイト・お手本選び・長さ選び・なぞる道具・プリセットの「同じ色にする」）を置き、
        /// 色バーの「まとめて変える」をやめる。どれかをやめたら true。
        /// オーバーレイのボタンを押すとキー入力の受け先がオーバーレイに移り、Scene を一度クリックするまで Esc が Scene 側（RecolorSceneTool）に届かないので、ここでも受ける
        /// </summary>
        internal static bool DropPickToolsOnEscape(Event e)
        {
            if (e.type != EventType.KeyDown || e.keyCode != KeyCode.Escape) return false;
            if (!s_eyedropperActive && !s_matchPickActive && !s_tipPickActive && !s_presetJoinActive && s_brush == BrushMode.None && BulkColorHex == null) return false;
            e.Use();
            EyedropperActive = false;
            MatchPickActive = false;
            TipPickActive = false;
            PresetJoinActive = false;
            Brush = BrushMode.None;
            BulkColorHex = null;
            SceneView.RepaintAll();
            return true;
        }

        private static BrushMode s_brush;

        /// <summary>
        /// なぞって調整の道具を持っているか（Add・Remove）。持っている間、Scene の左ドラッグは今の編集の範囲をなぞって足す・消す。
        /// ツールの終了・Esc・今の編集がパーツモードでなくなったときに置く（None）。エディタ上の状態なのでドメインリロードで消えてよい
        /// </summary>
        public static BrushMode Brush
        {
            get => s_brush;
            set
            {
                if (s_brush == value) return;
                s_brush = value;
                if (value != BrushMode.None)
                {
                    EyedropperActive = false;
                    MatchPickActive = false;
                    TipPickActive = false;
                    PresetJoinActive = false;
                }
            }
        }

        /// <summary>
        /// ブラシの太さのスライダーを動かしている間か（Scene のクリック位置のまわりに、ブラシの太さの円を出す）。
        /// エディタ上の表示のためだけなのでドメインリロードで消えてよい
        /// </summary>
        public static bool BrushSizePreview { get; set; }

        private const string KeyBrushRadius = "ClickRecolor.BrushRadius";
        internal const float MinBrushRadius = 2f;
        internal const float MaxBrushRadius = 100f;

        private static float? s_brushRadius;

        /// <summary>筆の円の半径（Scene の GUI のポイント）。再起動後も残す（EditorPrefs。描くたびに読むので手元にも持つ）</summary>
        public static float BrushRadius
        {
            get
            {
                s_brushRadius ??= Mathf.Clamp(EditorPrefs.GetFloat(KeyBrushRadius, 16f), MinBrushRadius, MaxBrushRadius);
                return s_brushRadius.Value;
            }
            set
            {
                s_brushRadius = Mathf.Clamp(value, MinBrushRadius, MaxBrushRadius);
                EditorPrefs.SetFloat(KeyBrushRadius, s_brushRadius.Value);
            }
        }

        /// <summary>
        /// Prefab の編集モード中か。NDMF のプレビューは Prefab 編集モードでは描画を差し替えないため、Tocolo の結果も Scene に出ない。
        /// その間はクリックを受け付けず、案内だけ出す（ユーザー判断 2026-09-26）
        /// </summary>
        public static bool IsInPrefabMode => UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage() != null;

        private const string KeyCrossTexture = "ClickRecolor.CrossTextureEnabled";
        private const string KeySelectHidden = "ClickRecolor.SelectHiddenEnabled";

        /// <summary>［隠れている範囲も選ぶ］: 矩形選択で、他のメッシュの奥に隠れているUVアイランドも拾うか（既定 OFF）</summary>
        public static bool SelectHiddenEnabled
        {
            get => SessionState.GetBool(KeySelectHidden, false);
            set => SessionState.SetBool(KeySelectHidden, value);
        }

        /// <summary>［マテリアルをまたいで選ぶ］: Ctrl＋クリック／矩形で別テクスチャの島を足せるか（既定 OFF）</summary>
        public static bool CrossTextureEnabled
        {
            get => SessionState.GetBool(KeyCrossTexture, false);
            set => SessionState.SetBool(KeyCrossTexture, value);
        }

        /// <summary>
        /// 箱で貼る画像をドラッグしたとき、箱の向きをカーソルの下の面に合わせるか（既定 ON。OFF なら向きはそのままで位置だけ動かす。シールはいつも合わせる）。
        /// 動かした結果の向きは編集に残るので、動かし方の好みとしてツール側に持つ（編集には保存しない。再起動後も残す）
        /// </summary>
        public static bool DecalDragFollowsSurface
        {
            get => EditorPrefs.GetBool(KeyDecalFollowSurface, true);
            set => EditorPrefs.SetBool(KeyDecalFollowSurface, value);
        }

        /// <summary>小窓「表示切替」の［選択範囲］: 現在の編集の選択範囲をプレビューにハイライトするか（既定 ON）</summary>
        public static bool HighlightEnabled
        {
            // 再起動後も残す（EditorPrefs。ユーザー要望 2026-09-27）。既定 ON
            get => EditorPrefs.GetBool(KeyHighlight, true);
            set
            {
                EditorPrefs.SetBool(KeyHighlight, value);
                PublishHighlight();
            }
        }

        /// <summary>クリックで選んだ直後に、［選択範囲］が OFF でもハイライトを出しておく秒数</summary>
        public const double HighlightFlashSeconds = 1.0;

        private static double s_highlightFlashUntil;

        private static bool IsHighlightFlashing => EditorApplication.timeSinceStartup < s_highlightFlashUntil;

        /// <summary>
        /// ［選択範囲］が OFF のとき、これから HighlightFlashSeconds 秒だけハイライトを出す（クリックで選んだ範囲を知らせる）。
        /// ここでは publish しない: 呼び出し側が編集を選んだ後の PublishHighlight（CurrentEditId の設定を含む）で 1 回だけ出す。
        /// 点滅やフェードにしないのは、ハイライトの合成がプレビューの組み直しなので、出す・消すの 2 回で済ませるため
        /// </summary>
        public static void BeginHighlightFlash()
        {
            if (HighlightEnabled) return;
            s_highlightFlashUntil = EditorApplication.timeSinceStartup + HighlightFlashSeconds;
            EditorApplication.update -= EndHighlightFlashWhenDue;
            EditorApplication.update += EndHighlightFlashWhenDue;
        }

        private static void EndHighlightFlashWhenDue()
        {
            if (IsHighlightFlashing) return;
            EditorApplication.update -= EndHighlightFlashWhenDue;
            // ツールを抜けて消した後（HideHighlight）は出し直さない
            if (RecolorPreview.Highlight.Value.enabled) PublishHighlight();
        }

        /// <summary>
        /// 現在の編集と小窓「表示切替」の［選択範囲］をプレビューのハイライト状態へ反映する。連結なら全メンバーをハイライトする。
        /// ［選択範囲］が OFF でも、クリックの直後（BeginHighlightFlash）は出す。
        /// 編集が無ければ出さない。同じ値なら publish しない（プレビューを無駄に作り直さない）
        /// </summary>
        public static void PublishHighlight()
        {
            string id = CurrentEditId;
            SetHighlight(ResolveHighlight(id, (HighlightEnabled || IsHighlightFlashing) && id != null));
        }

        /// <summary>ハイライトを消す（ツールの終了時。現在の編集と小窓「表示切替」の［選択範囲］の設定はそのまま）</summary>
        public static void HideHighlight()
        {
            s_highlightFlashUntil = 0;
            SetHighlight(ResolveHighlight(CurrentEditId, false));
        }

        /// <summary>
        /// 編集 id のハイライト状態。対象ルートの ClickRecolor にその編集があれば、連結の全メンバーの id を入れる（HighlightState.For）。
        /// 見つからなければ（対象未設定・Undo 直後など）id だけ
        /// </summary>
        private static HighlightState ResolveHighlight(string id, bool enabled)
        {
            if (id != null && TryGetActiveRoot(out var root))
            {
                var component = root.GetComponent<ClickRecolor>();
                var edit = component != null ? component.FindEdit(id) : null;
                if (edit != null) return HighlightState.For(component, edit, enabled);
            }
            return new HighlightState(id, enabled);
        }

        private static void SetHighlight(in HighlightState state)
        {
            if (RecolorPreview.Highlight.Value.Equals(state)) return;
            RecolorPreview.Highlight.Value = state;
        }

        /// <summary>
        /// 編集対象（ルート GameObject）を覚える。null で解除。
        /// 対象を決めただけではコンポーネントを付けない（ClickRecolor は最初の編集を作るときに付ける）
        /// </summary>
        public static void SetActiveRoot(GameObject root)
        {
            SessionState.SetInt(KeyRoot, root != null ? root.GetInstanceID() : 0);
        }

        /// <summary>編集対象（ルート GameObject）。未設定・破棄済みなら false</summary>
        public static bool TryGetActiveRoot(out GameObject root)
        {
            root = EditorUtility.InstanceIDToObject(SessionState.GetInt(KeyRoot, 0)) as GameObject;
            return root != null;
        }

        /// <summary>
        /// 全部の状態を消す（テストの後片付け用）。ツールの終了には使わない: 終了しても対象やプリセットの適用先は残し、
        /// 次に始めたときに続けられるようにしている（終了時に消す物は RecolorSceneTool.OnWillBeDeactivated が選ぶ）
        /// </summary>
        public static void Clear()
        {
            SessionState.EraseBool(KeyCrossTexture);
            SessionState.EraseBool(KeySelectHidden);
            SessionState.EraseInt(KeyRoot);
            SessionState.EraseInt(KeyPreset);
            SessionState.EraseString(KeyCurrentEdit);
            SessionState.EraseInt(KeyColorScope);
            s_hasTwin.Clear();
            s_transientNoticeKey = null;
            s_transientNoticeArgs = null;
            LastPick = null;
            LastPickColor = null;
            UnreadableRenderer = null;
            BoxChoiceEditId = null;
            BoxDragState.EndAll();
            LayerNotice = default;
            LayerNoticeEditId = null;
            TexTransToolNotice = false;
            HoverPick = null;
            EyedropperActive = false;
            MatchPickActive = false;
            TipPickActive = false;
            PresetJoinActive = false;
            Brush = BrushMode.None;
            BrushSizePreview = false;
            BulkColorHex = null;
            PresetTargets.Clear();
            PresetEditId = null;
            CurrentPresetId = null;
            HideHighlight();
        }
    }
}
