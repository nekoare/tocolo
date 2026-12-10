using Nekoare.ClickRecolor.Editor.Localization;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 操作の案内（Shift／Ctrl／矩形）と終了ボタン。出すかどうかはパネルの［操作］（IsOpen）とツールの状態で決め（SyncDisplayed）、
    /// 置き場所は RecolorSceneTool が決める（最初は Scene の右下、動かしたらその位置を覚える）
    /// </summary>
    [Overlay(typeof(SceneView), Id, "Tocolo: 操作")]
    internal sealed class HintOverlay : IMGUIOverlay
    {
        public const string Id = "ClickRecolor/Hints";
        public const float Width = 260f;
        private const string OpenKey = "ClickRecolor.HintOpen";
        private static bool? s_open;

        /// <summary>「操作」を出しているか（PC 単位で覚える。既定は出した状態）。パネルの［操作］で切り替える</summary>
        internal static bool IsOpen
        {
            get
            {
                if (!s_open.HasValue) s_open = EditorPrefs.GetBool(OpenKey, true);
                return s_open.Value;
            }
            set
            {
                if (IsOpen == value) return;
                s_open = value;
                EditorPrefs.SetBool(OpenKey, value);
                SceneView.RepaintAll();
            }
        }

        /// <summary>ツールを使っていて開いている間だけ出す。出しているかを返す（RecolorSceneTool の Layout で毎回呼ぶ。変わったときだけ書く）</summary>
        internal static bool SyncDisplayed(SceneView view)
        {
            if (view == null || !view.TryGetOverlay(Id, out Overlay overlay)) return false;
            bool want = RecolorSceneTool.IsActive && IsOpen;
            if (overlay.displayed != want) overlay.displayed = want;
            return want;
        }
        /// <summary>直近の Repaint で測った中身の高さ（px）。RecolorSceneTool が右下に置くときの高さに使う。0 なら未測定</summary>
        internal static float LastContentHeight;
        /// <summary>直近の Repaint での表示幅（倍率込み）。0 なら未測定（基準幅 Width を使う）</summary>
        internal static float LastContentWidth;

        /// <summary>対象 root の現在の編集（選択点）。無ければ null</summary>
        private static RecolorEdit CurrentEdit(GameObject root)
        {
            var component = root != null ? root.GetComponent<ClickRecolor>() : null;
            return component != null ? component.FindEdit(ToolSession.CurrentEditId) : null;
        }

        /// <summary>ToolPanelOverlay と同じく、保存レイアウトの復元より後にツールの状態へ合わせる</summary>
        public override void OnCreated()
        {
            EditorApplication.delayCall += () =>
            {
                displayed = RecolorSceneTool.IsActive && IsOpen;
                OverlayTitle.Bind(this, "Scene:Overlay:Hints");
            };
            OverlayScaler.ClearUnitySizeOverride(this);
        }

        /// <summary>中身の素の高さ（倍率 1 のとき）</summary>
        private static float s_naturalHeight;
        /// <summary>なぞりの案内を出しているか（直近の Layout で決めたもの）</summary>
        private static bool s_brushShown;
        /// <summary>毛先グラデの長さを Scene で選んでいる間か（Layout のときに決める。s_brushShown と同じ理由）</summary>
        private static bool s_tipPickShown;

        public override void OnGUI()
        {
            ToolSession.DropPickToolsOnEscape(Event.current);
            // 中身は基準幅で描き、リサイズの幅に応じて GUI.matrix で拡大する（比率を保つ。ToolPanelOverlay と同じ）
            var scope = OverlayScaler.Begin(this, Width, s_naturalHeight > 0f ? s_naturalHeight : 100f);
            var rect = EditorGUILayout.BeginVertical(GUILayout.Width(Width));
            // 中身の高さは対象の候補数などで変わるので実測して、右下から見切れないよう置き直してもらう（ユーザー報告 2026-09-25）
            if (Event.current.type == EventType.Repaint && rect.height > 0f)
            {
                // 中身の高さが変わった（対象の行が増えた等）ら、固定している高さを次の描画で合わせるために描き直す
                // （描き直しが無いと 1 フレーム前の高さのままで下のボタンが見切れる。ユーザー報告 2026-09-26）
                if (Mathf.Abs(rect.height - s_naturalHeight) > 0.5f) containerWindow?.Repaint();
                s_naturalHeight = rect.height;
                LastContentHeight = rect.height * scope.scale;
                LastContentWidth = Width * scope.scale;
            }
            try
            {
                // 言語の切り替え（Inspector から移した。ユーザー要望 2026-10-02）。NDMF の言語設定と共通
                Locales.DrawLanguagePicker();
                if (ToolSession.IsInPrefabMode)
                {
                    // Prefab 編集モード中は操作できないので、終了ボタンだけ
                    if (GUILayout.Button(Locales.Tr("Scene:Panel:EscHint"), GUILayout.Height(26))) RecolorSceneTool.Deactivate();
                    return;
                }
                bool hasRoot = ToolSession.TryGetActiveRoot(out var root);
                // 現在の編集（選択点）があるかで文言を変える: 無ければ「選択」、1 点でもあれば「追加」（ユーザー要望 2026-09-26）
                var edit = hasRoot ? CurrentEdit(root) : null;
                bool hasEdit = edit != null;
                // Ctrl で足す相手は現在の編集なので、そのモードで案内を出し分ける（無ければ次に作る編集のモード。影響範囲のボタンは後者）
                var mode = hasEdit ? edit.mode : ToolSession.Mode;
                // ブラシを持っている間はクリック・Shift・Ctrl＋クリック・矩形が効かないので、なぞりの案内に入れ替える。
                // 持っているかは Layout のときに決める（Scene の Esc で置くと、Layout と次のイベントの間で行の数が変わり IMGUI の並びが崩れる）
                if (Event.current.type == EventType.Layout) s_brushShown = ToolSession.Brush != BrushMode.None;
                if (s_brushShown)
                {
                    GUILayout.Label(Locales.Tr("Scene:Paint:HintDrag"), EditorStyles.miniLabel);
                    GUILayout.Label(Locales.Tr("Scene:Paint:HintCtrl"), EditorStyles.miniLabel);
                    EditorGUILayout.Space(EditorGUIUtility.singleLineHeight * 0.8f);
                    GUILayout.Label(Locales.Tr("Scene:Paint:HintEsc"), EditorStyles.miniLabel);
                    EditorGUILayout.Space(4);
                    if (GUILayout.Button(Locales.Tr("Scene:Panel:EscHint"), GUILayout.Height(26))) RecolorSceneTool.Deactivate();
                    return;
                }
                // 毛先グラデの長さを選んでいる間はクリックの意味が変わるので、その操作だけを案内する
                if (Event.current.type == EventType.Layout) s_tipPickShown = ToolSession.TipPickActive;
                if (s_tipPickShown)
                {
                    GUILayout.Label(Locales.Tr("Scene:TipPick:Hint"), EditorStyles.miniLabel);
                    EditorGUILayout.Space(EditorGUIUtility.singleLineHeight * 0.8f);
                    GUILayout.Label(Locales.Tr("Scene:TipPick:HintEsc"), EditorStyles.miniLabel);
                    EditorGUILayout.Space(4);
                    if (GUILayout.Button(Locales.Tr("Scene:Panel:EscHint"), GUILayout.Height(26))) RecolorSceneTool.Deactivate();
                    return;
                }
                // 編集済みの範囲の再クリックはその編集を選ぶので、新しく作る方法を案内する
                GUILayout.Label(Locales.Tr("Scene:Panel:ShiftHint"), EditorStyles.miniLabel);
                // 「箱の中」は範囲を箱で決めるので、Ctrl＋クリック・矩形でパーツを足せない（RecolorSceneTool.ResolveSeedToggle が断る）
                if (mode != SelectionMode.Box)
                {
                    // Shift の行と Ctrl の行の間を 1 行空ける（ユーザー要望 2026-09-26）
                    EditorGUILayout.Space(EditorGUIUtility.singleLineHeight * 0.8f);
                    // 現在の編集にパーツを足す／外す方法
                    GUILayout.Label(Locales.Tr(hasEdit ? "Scene:Panel:CtrlHint" : "Scene:Panel:CtrlHint:Select"), EditorStyles.miniLabel);
                }
                // 矩形でまとめて足す方法（矩形選択はパーツモード専用なので、そのときだけ案内する）
                if (mode == SelectionMode.Island)
                {
                    GUILayout.Label(Locales.Tr(hasEdit ? "Scene:Panel:RectHint" : "Scene:Panel:RectHint:Select"), EditorStyles.miniLabel);
                    // 外す先の編集が無いときは出さない
                    if (hasEdit) GUILayout.Label(Locales.Tr("Scene:Panel:RectRemoveHint"), EditorStyles.miniLabel);
                }
                // 画像入りの編集を選んでいる間は、画像をつかんで動かせることを案内する
                if (hasEdit && edit.HasDecal) GUILayout.Label(Locales.Tr("Scene:Panel:DecalDragHint"), EditorStyles.miniLabel);
                EditorGUILayout.Space(4);
                // 対象の表示・切り替え・候補のボタンは ToolPanelOverlay（「範囲」の上）に置く（ユーザー要望 2026-09-26）
                // 終了はボタンでも Esc でもできる
                if (GUILayout.Button(Locales.Tr("Scene:Panel:EscHint"), GUILayout.Height(26))) RecolorSceneTool.Deactivate();
            }
            finally
            {
                EditorGUILayout.EndVertical();
                OverlayScaler.End(this, scope);
            }
        }
    }
}
