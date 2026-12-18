using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Localization;
using Nekoare.ClickRecolor.Editor.Preset;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 色バー。［画像から色をとる］・最近使った色・選んでいる配色の色見本を横に並べ、色見本を押すと今の編集の今触っている色に入れる。
    /// 出し入れと位置合わせは RecolorSceneTool が行う
    /// </summary>
    [Overlay(typeof(SceneView), Id, "Tocolo: 色")]
    internal sealed class ColorBarOverlay : IMGUIOverlay
    {
        internal const string Id = "ClickRecolor/ColorBar";
        /// <summary>中身が未測定のときの推定の高さ（見出し 1 行＋色見本＋囲みの余白）</summary>
        internal const float EstimatedHeight = HeaderHeight + SwatchHeight + SectionPadding * 2f;

        private const string OpenKey = "ClickRecolor.ColorBarOpen";
        private const float SwatchWidth = 30f;
        private const float SwatchHeight = 26f;
        private const float SwatchGap = 2f;
        private const float SectionGap = 6f;
        /// <summary>区画の囲みの内側の余白</summary>
        private const float SectionPadding = 5f;
        /// <summary>区画の枠線。色見本の見え方が変わらないよう、地（ToolPanelOverlay.ColorBlockColor）と同じく色みを付けない</summary>
        private static readonly Color SectionBorder = new Color(0.54f, 0.54f, 0.54f, 0.45f);
        private const float FavoriteButtonWidth = 22f;
        private const float FavoritesButtonGap = 6f;
        /// <summary>
        /// 見出しの行の高さ。見出しは文字の高さで取ると、同じ行の［お気に入り▼］［プリセット▼］などのボタンが文字より高く、
        /// 下の色見本の行に掛かる。3 つの列の見出しを同じ高さにして、色見本の行の頭をそろえる
        /// </summary>
        private const float HeaderHeight = 20f;
        private const float DropArrowWidth = 12f;
        private static GUIStyle s_dropStyle;
        private static float s_favoritesButtonWidth;
        /// <summary>押せないときの色見本の濃さ</summary>
        private const float DisabledAlpha = 0.35f;
        /// <summary>
        /// プリセットの適用先の欄のいちばん狭い幅。空のときの文言が入らない言語では広げるが、適用先の有無では変えない（適用先を入れるたびにバー全体の幅が変わり、Scene の上で横へずれる）
        /// </summary>
        private const float RangeFieldMinWidth = 110f;
        private const float DropTextInset = 4f;
        /// <summary>測った文字の幅に掛ける余裕。バーを縮小して描くと、文字の幅は倍率どおりには縮まず、測った幅ちょうどでは末尾が切れる</summary>
        private const float DropTextSlack = 1.15f;
        private const float SwapButtonWidth = 24f;
        /// <summary>［画像から色をとる］の文字の左右の余白</summary>
        private const float ImageButtonPadding = 12f;

        /// <summary>
        /// 直近の Repaint で測った中身の高さ・幅（倍率込み、px）。0 なら未測定。
        /// static にしない: 幅が色見本の数で大きく変わるので、Scene ビューごとに倍率が違いやすく、別の Scene の大きさで置くとずれる
        /// </summary>
        internal float LastContentHeight;
        internal float LastContentWidth;

        private static bool? s_open;

        /// <summary>バーを開いているか（PC 単位で覚える。既定は開いた状態）</summary>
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

        /// <summary>ToolPanelOverlay と同じく、保存レイアウトの復元より後にツールの状態へ合わせる</summary>
        public override void OnCreated()
        {
            EditorApplication.delayCall += () =>
            {
                displayed = RecolorSceneTool.IsActive && !ToolSession.IsInPrefabMode && IsOpen;
                OverlayTitle.Bind(this, "Scene:Overlay:ColorBar");
            };
            OverlayScaler.ClearUnitySizeOverride(this);
        }

        /// <summary>
        /// ツールの起動中・Prefab 編集モードでない・開いている、のときだけ出す。RecolorSceneTool の Layout で毎回呼ぶ（変わったときだけ書く）。
        /// 今の編集が無くても出す（編集を選ぶたびに出たり消えたりすると目が追いにくい）
        /// </summary>
        internal static bool SyncDisplayed(SceneView view)
        {
            if (view == null || !view.TryGetOverlay(Id, out Overlay overlay)) return false;
            bool want = RecolorSceneTool.IsActive && !ToolSession.IsInPrefabMode && IsOpen;
            if (overlay.displayed != want) overlay.displayed = want;
            return want;
        }

        // Layout のときに取る控え。色見本を押すとその色が履歴の先頭へ移るので、
        // 同じ描画の途中で並びを読み直すと部品の数が Layout と食い違う
        private static readonly List<Color> s_recent = new List<Color>();
        private static ColorBarDestination s_destination;
        private static float s_imageButtonWidth;
        private static float s_recentWidth;
        private static float s_emptyWidth;
        private static float s_width;
        // 選んでいるセットは参照のまま持てる（ColorSet は作ったあと変わらない）
        private static ColorSet s_preset;
        // 色見本に並べる順（適用先の編集が当てはめ方をずらしていれば、その数だけ回した順）
        private static List<Color> s_presetShown = new List<Color>();
        // 色見本をドラッグして 2 色を入れ替えられるか（適用先に、選んでいる配色を当てた編集がある）
        private static bool s_canSwapColors;
        private static int s_dragSwatch = -1;
        private static FavoriteState s_favoriteState;
        private static float s_presetButtonWidth;
        private static float s_rangeFieldWidth;
        private static float s_presetWidth;

        private enum FavoriteState { CanAdd, Already, Disabled }

        private static PresetApplyBlock s_applyBlock;
        private static int s_rangeCount;
        private static string s_rangeTooltip;

        private static float s_naturalHeight;
        private static GUIStyle s_emptyStyle;
        private static GUIStyle s_favoriteButtonStyle;
        private static GUIStyle s_headerPullDown;
        private static GUIStyle s_headerButton;
        private static GUIStyle s_favoriteLabelStyle;

        public override void OnGUI()
        {
            ToolSession.DropPickToolsOnEscape(Event.current);
            EnsureStyles();
            // 最初のイベントが Layout でない場合に備えて、控えが無ければ取る
            if (Event.current.type == EventType.Layout || s_width <= 0f) TakeSnapshot(OverlayScaler.BaseWidthThatFits(this), OverlayScaler.ViewHeight(this));

            var scope = OverlayScaler.Begin(this, s_width, s_naturalHeight > 0f ? s_naturalHeight : EstimatedHeight);
            var rect = EditorGUILayout.BeginVertical(GUILayout.Width(s_width));
            if (Event.current.type == EventType.Repaint && rect.height > 0f)
            {
                if (Mathf.Abs(rect.height - s_naturalHeight) > 0.5f) containerWindow?.Repaint();
                s_naturalHeight = rect.height;
                LastContentHeight = rect.height * scope.scale;
                LastContentWidth = scope.outer.width;
            }
            try
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    DrawImageButton();
                    GUILayout.Space(SectionGap);
                    // パネルの「色」ブロックと同じ条件で同じ枠にする（色見本を押すと、そのブロックの色に入る）
                    bool editing = s_destination.kind != ColorBarDestinationKind.NoEdit;
                    using (new SectionScope(s_recentWidth, editing ? ToolPanelOverlay.ColorBlockBorder : SectionBorder)) DrawRecentColors();
                    GUILayout.Space(SectionGap);
                    using (new SectionScope(s_presetWidth, SectionBorder)) DrawPreset(containerWindow);
                }
            }
            finally
            {
                EditorGUILayout.EndVertical();
                OverlayScaler.End(this, scope);
            }
        }

        /// <summary>区画 1 つを、メインのパネルのブロックと同じ地と枠線で囲む。contentWidth は余白を含まない幅</summary>
        private readonly struct SectionScope : System.IDisposable
        {
            public SectionScope(float contentWidth, Color border)
            {
                var rect = EditorGUILayout.BeginVertical(GUILayout.Width(contentWidth + SectionPadding * 2f));
                if (Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(rect, ToolPanelOverlay.ColorBlockColor);
                    ToolPanelOverlay.DrawFrame(rect, border);
                }
                GUILayout.Space(SectionPadding);
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(SectionPadding);
            }

            public void Dispose()
            {
                GUILayout.Space(SectionPadding);
                EditorGUILayout.EndHorizontal();
                GUILayout.Space(SectionPadding);
                EditorGUILayout.EndVertical();
            }
        }

        private static void EnsureStyles()
        {
            if (s_emptyStyle != null) return;
            s_emptyStyle = new GUIStyle(EditorStyles.centeredGreyMiniLabel) { alignment = TextAnchor.MiddleLeft };
            s_favoriteButtonStyle = new GUIStyle(EditorStyles.miniButton) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0), fontSize = 13 };
            s_favoriteLabelStyle = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0), fontSize = 13 };
            // 見出しのボタンは枠の高さ（ColorBarLayout.HeaderButton）で描く。スタイルの決まった高さを残すと、枠より低く上寄せで描かれて段差になる
            s_headerPullDown = new GUIStyle(EditorStyles.miniPullDown) { fixedHeight = 0f, alignment = TextAnchor.MiddleLeft };
            s_headerButton = new GUIStyle(EditorStyles.miniButton) { fixedHeight = 0f };
        }

        /// <summary>
        /// fitWidth は、Scene の幅に収まる中身の幅（基準倍率での px。測れないときは無限大）。
        /// viewHeight は Scene ビューの高さ（最近使った色を出す数の上限を決める）
        /// </summary>
        private static void TakeSnapshot(float fitWidth, float viewHeight)
        {
            s_destination = ToolPanelOverlay.ResolveEditingColor(out var component, out var edit, out _);
            bool hasRoot = ToolSession.TryGetActiveRoot(out var root);

            var user = UserColorSetsStore.Get();
            s_preset = ColorSetSelection.Resolve(ColorSetSelection.SelectedId, user);
            s_favoriteState = ResolveFavoriteState(edit, user.Favorites);

            float emptyWidth = s_emptyStyle.CalcSize(new GUIContent(Locales.Tr("Scene:ColorBar:Empty"))).x;
            s_emptyWidth = emptyWidth;
            s_presetButtonWidth = ColorBarLayout.PullDownWidth(EditorStyles.miniPullDown.CalcSize(new GUIContent(Locales.Tr("Scene:ColorBar:Preset"))).x);
            s_rangeFieldWidth = Mathf.Max(RangeFieldMinWidth, DropTextInset + MiniLabelWidth("Scene:ColorBar:RangeEmpty") * DropTextSlack + DropArrowWidth);
            s_presetWidth = Mathf.Max(s_presetButtonWidth + SwatchGap + s_rangeFieldWidth + SwatchGap + SwapButtonWidth + SwatchGap + SwapButtonWidth, PresetSwatchesWidth());

            var range = PresetRangeField.Alive(ToolSession.PresetTargets, hasRoot ? root : null);
            s_rangeCount = range.Count;
            s_rangeTooltip = RangeTooltip(range);
            s_applyBlock = PresetRangeField.Block(component, range, s_preset.colors.Count);
            var applied = PresetApply.FindForRange(component, range);
            s_presetShown = PresetApply.ShownOrder(s_preset.colors, applied, s_preset.id);
            s_canSwapColors = PresetApply.CanSwapColors(applied, s_preset.colors, s_preset.id);

            // Scene の幅に収まらないときは、最近使った色の数を減らす。配色は減らさない
            var recentAll = RecentColors.Get();
            int recentCount = Mathf.Min(recentAll.Count, ColorBarLayout.RecentLimit(viewHeight));
            float recentLabelWidth = MiniLabelWidth("Scene:Color:Recent");
            s_favoritesButtonWidth = ColorBarLayout.PullDownWidth(EditorStyles.miniPullDown.CalcSize(new GUIContent(Locales.Tr("Scene:ColorBar:Favorites"))).x);
            s_imageButtonWidth = EditorStyles.miniButton.CalcSize(new GUIContent(Locales.Tr("Scene:ColorBar:Image"))).x + ImageButtonPadding;
            // ☆は最近使った色の行の頭に置く（並べる色の数に関わらず常にある）
            float fixedWidth = s_imageButtonWidth + SectionGap * 2f + SectionPadding * 4f + s_presetWidth + FavoriteButtonWidth + SwatchGap;
            int slots = ColorBarLayout.SlotsIn(fitWidth - fixedWidth, SwatchWidth, SwatchGap);
            while (true)
            {
                int shown = ColorBarLayout.FitRecent(slots, recentCount);
                s_recent.Clear();
                for (int i = 0; i < shown; i++) s_recent.Add(recentAll[i]);

                s_recentWidth = Mathf.Max(recentLabelWidth + FavoritesButtonGap + s_favoritesButtonWidth,
                    FavoriteButtonWidth + SwatchGap + (s_recent.Count == 0 ? s_emptyWidth : SwatchesWidth(s_recent.Count)));
                s_width = fixedWidth + s_recentWidth;
                // 区画の幅は見出しや「まだありません」の文字より狭くならないので、枠の数だけで数えると少しはみ出すことがある。
                // はみ出す間は枠を 1 つずつ減らす（幅を測れなかったときは減らさない）
                if (slots >= ColorBarLayout.Unlimited || slots <= 0 || s_width <= fitWidth) break;
                slots--;
            }
        }

        /// <summary>適用先の欄のツールチップ。入っている物の名前を全部並べる（欄には先頭の名前しか出ないため）</summary>
        private static string RangeTooltip(List<GameObject> range)
        {
            string hint = Locales.Tr("Scene:ColorBar:RangeTooltip");
            if (range.Count == 0) return hint;
            var names = new List<string>(range.Count);
            foreach (var go in range) names.Add(go.name);
            return string.Join("\n", names) + "\n\n" + hint;
        }

        private static float PresetSwatchesWidth() => s_preset.colors.Count == 0 ? s_emptyWidth : SwatchesWidth(s_preset.colors.Count);

        private static FavoriteState ResolveFavoriteState(RecolorEdit edit, ColorSet favorites)
        {
            if (!s_destination.CanApply) return FavoriteState.Disabled;
            string hex = AvatarColors.Hex(ToolPanelOverlay.EditingColor(edit, ToolPanelOverlay.EditingTarget(edit)));
            foreach (var color in favorites.colors)
            {
                if (AvatarColors.Hex(color) == hex) return FavoriteState.Already;
            }
            return FavoriteState.CanAdd;
        }

        private static float MiniLabelWidth(string key) => EditorStyles.miniLabel.CalcSize(new GUIContent(Locales.Tr(key))).x;


        private static float SwatchesWidth(int count) => count * SwatchWidth + Mathf.Max(0, count - 1) * SwatchGap;

        /// <summary>色見本を押せない理由（押せるときは null）</summary>
        private static string DisabledReason() => ReasonFor(s_destination);

        /// <summary>色を入れられない理由（入れられるときは null）。小窓「画像」でも同じ案内を出す</summary>
        internal static string ReasonFor(ColorBarDestination destination)
        {
            switch (destination.kind)
            {
                case ColorBarDestinationKind.NoEdit: return Locales.Tr("Scene:ColorBar:DisabledNoEdit");
                case ColorBarDestinationKind.MatchMode: return Locales.Tr("Scene:ColorBar:DisabledMatch");
                default: return null;
            }
        }

        /// <summary>
        /// ［画像から色をとる］。押すと色バーの上に小窓「画像」を出し入れする（押している間は押し込んだ見た目のまま）。
        /// ボタン 1 つだけなので囲まず、隣の囲みの縦の中央に色見本と同じ高さで置く（高さいっぱいに伸ばすと、ボタンだけが大きく見える）
        /// </summary>
        private static void DrawImageButton()
        {
            var area = GUILayoutUtility.GetRect(s_imageButtonWidth, EstimatedHeight, GUILayout.Width(s_imageButtonWidth), GUILayout.Height(EstimatedHeight));
            var rect = new Rect(area.x, area.y + (area.height - SwatchHeight) * 0.5f, area.width, SwatchHeight);
            bool open = ColorBarImageOverlay.IsOpen;
            bool next = GUI.Toggle(rect, open, new GUIContent(Locales.Tr("Scene:ColorBar:Image"), Locales.Tr("Scene:ColorBar:ImageTooltip")), s_headerButton);
            if (next != open) ColorBarImageOverlay.IsOpen = next;
        }

        private static void DrawRecentColors()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(s_recentWidth)))
            {
                var header = GUILayoutUtility.GetRect(s_recentWidth, HeaderHeight, GUILayout.Width(s_recentWidth), GUILayout.Height(HeaderHeight));
                float labelWidth = MiniLabelWidth("Scene:Color:Recent");
                GUI.Label(new Rect(header.x, header.y, labelWidth, header.height), Locales.Tr("Scene:Color:Recent"), EditorStyles.miniLabel);
                var favoritesRect = ColorBarLayout.HeaderButton(header, header.x + labelWidth + FavoritesButtonGap, s_favoritesButtonWidth);
                bool openFavorites = GUI.Button(favoritesRect,
                    new GUIContent(Locales.Tr("Scene:ColorBar:Favorites"), Locales.Tr("Scene:ColorBar:FavoritesTooltip")), s_headerPullDown);
                var line = GUILayoutUtility.GetRect(s_recentWidth, SwatchHeight, GUILayout.Width(s_recentWidth), GUILayout.Height(SwatchHeight));
                // ☆は行の頭: 色見本の数で位置が動かず、プリセットの区画の一部にも見えないように
                bool toggleFavorite = DrawFavoriteButton(new Rect(line.x, line.y, FavoriteButtonWidth, SwatchHeight));
                var row = new Rect(line.x + FavoriteButtonWidth + SwatchGap, line.y, line.width - FavoriteButtonWidth - SwatchGap, line.height);
                Color? clicked = null;
                if (s_recent.Count == 0) GUI.Label(row, Locales.Tr("Scene:ColorBar:Empty"), s_emptyStyle);
                for (int i = 0; i < s_recent.Count; i++)
                {
                    if (DrawSwatch(SwatchRect(row, i), s_recent[i], "#" + AvatarColors.Hex(s_recent[i]))) clicked = s_recent[i];
                }
                // 並びを描き終えてから実行する（描いている途中で編集や保存データを書き換えない）
                if (clicked.HasValue) Apply(clicked.Value);
                if (toggleFavorite) ToggleEditingColorFavorite();
                // 最後に呼ぶ: 窓を開くと、この描画はそこで打ち切られる
                if (openFavorites)
                {
                    var anchor = ColorBarLayout.PopupAnchor(favoritesRect,
                        GUIUtility.GUIToScreenPoint(favoritesRect.min), GUIUtility.GUIToScreenPoint(favoritesRect.max));
                    PopupWindow.Show(anchor, new FavoriteColorsPopup());
                }
            }
        }

        private static void DrawPreset(EditorWindow window)
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(s_presetWidth)))
            {
                var buttonContent = new GUIContent(Locales.Tr("Scene:ColorBar:Preset"), Locales.Tr("Scene:ColorBar:PresetTooltip"));
                // 高さは他の区画の見出しに合わせ、スタイルを渡さずに取る。スタイルの余白が付くと、区画ごとに囲みの高さと色見本の位置がずれる
                var headerRect = GUILayoutUtility.GetRect(s_presetWidth, HeaderHeight, GUILayout.Width(s_presetWidth), GUILayout.Height(HeaderHeight));
                var buttonRect = ColorBarLayout.HeaderButton(headerRect, headerRect.x, s_presetButtonWidth);
                bool open = GUI.Button(buttonRect, buttonContent, s_headerPullDown);
                var rangeRect = ColorBarLayout.HeaderButton(headerRect, buttonRect.xMax + SwatchGap, s_rangeFieldWidth);
                bool openRange = DrawRangeButton(rangeRect);
                var swapRect = ColorBarLayout.HeaderButton(headerRect, rangeRect.xMax + SwatchGap, SwapButtonWidth);
                bool swap = DrawSwapButton(swapRect);
                bool startNew = DrawNewPresetButton(ColorBarLayout.HeaderButton(headerRect, swapRect.xMax + SwatchGap, SwapButtonWidth));

                var row = GUILayoutUtility.GetRect(s_presetWidth, SwatchHeight, GUILayout.Width(s_presetWidth), GUILayout.Height(SwatchHeight));
                float swatchesWidth = PresetSwatchesWidth();
                if (s_preset.colors.Count == 0)
                {
                    GUI.Label(new Rect(row.x, row.y, swatchesWidth, row.height), Locales.Tr("Scene:ColorBar:Empty"), s_emptyStyle);
                }
                Color? clicked = null;
                int swapFrom = -1, swapTo = -1;
                HandleSwatchDrag(row, ref clicked, ref swapFrom, ref swapTo);
                for (int i = 0; i < s_presetShown.Count; i++)
                {
                    var color = s_presetShown[i];
                    var rect = SwatchRect(row, i);
                    // 色見本のボタンより先に見る（ボタンは右ボタンでも押されたことになる）。色を入れられない間でも消せる
                    if (s_preset.CanEdit && IsRightMouseDown(rect)) ShowRemoveColorMenu(s_preset.id, color);
                    string tooltip = "#" + AvatarColors.Hex(color);
                    if (s_canSwapColors) tooltip += "\n" + Locales.Tr("Scene:ColorBar:SwatchDragTooltip");
                    if (DrawSwatch(rect, color, tooltip, s_canSwapColors)) clicked = color;
                }
                DrawSwatchDragFrames(row);

                // 並びを描き終えてから実行する（描いている途中で編集や保存データを書き換えない）
                if (clicked.HasValue) Apply(clicked.Value);
                if (swapTo >= 0) SwapPresetColors(swapFrom, swapTo);
                if (swap) ApplyPreset(window, rotate: true);
                if (startNew) PresetRangePopup.StartNew();
                // 最後に呼ぶ: 窓を開くと、この描画はそこで打ち切られる
                if (openRange)
                {
                    var rangeAnchor = ColorBarLayout.PopupAnchor(rangeRect,
                        GUIUtility.GUIToScreenPoint(rangeRect.min), GUIUtility.GUIToScreenPoint(rangeRect.max));
                    PopupWindow.Show(rangeAnchor, new PresetRangePopup());
                }
                else if (open)
                {
                    var anchor = ColorBarLayout.PopupAnchor(buttonRect,
                        GUIUtility.GUIToScreenPoint(buttonRect.min), GUIUtility.GUIToScreenPoint(buttonRect.max));
                    PopupWindow.Show(anchor, new ColorSetPickerPopup());
                }
            }
        }

        /// <summary>
        /// 配色の色見本を別の色見本へドラッグしたら、その 2 つの番号を返す。動かさずに離したときは clicked に入れる（押したときと同じ）。
        /// 色見本のボタンより先に見る: ボタンに押下を渡すと、ドラッグの終わりを受け取れない
        /// </summary>
        private static void HandleSwatchDrag(Rect row, ref Color? clicked, ref int swapFrom, ref int swapTo)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    int pressed = SwatchAt(row, e.mousePosition);
                    if (!s_canSwapColors || e.button != 0 || pressed < 0) return;
                    s_dragSwatch = pressed;
                    GUIUtility.hotControl = id;
                    e.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) return;
                    SceneView.RepaintAll();
                    e.Use();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id || e.button != 0) return;
                    int released = SwatchAt(row, e.mousePosition);
                    if (released >= 0 && released == s_dragSwatch)
                    {
                        if (s_destination.CanApply) clicked = s_presetShown[released];
                    }
                    else if (released >= 0)
                    {
                        swapFrom = s_dragSwatch;
                        swapTo = released;
                    }
                    s_dragSwatch = -1;
                    GUIUtility.hotControl = 0;
                    SceneView.RepaintAll();
                    e.Use();
                    break;
                case EventType.Repaint:
                    // 離したことを受け取れないまま掴みが外れたとき（窓の切り替えなど）に、枠を残さない。
                    // id と比べないのは、Scene ビューが 2 枚あると、掴んでいない方のバーの描画でドラッグが切れるため
                    if (GUIUtility.hotControl == 0) s_dragSwatch = -1;
                    break;
            }
        }

        private static int SwatchAt(Rect row, Vector2 position)
        {
            for (int i = 0; i < s_presetShown.Count; i++)
            {
                if (SwatchRect(row, i).Contains(position)) return i;
            }
            return -1;
        }

        /// <summary>ドラッグ中、掴んだ色見本と、離すと入れ替わる色見本を枠で囲む</summary>
        private static void DrawSwatchDragFrames(Rect row)
        {
            if (Event.current.type != EventType.Repaint || s_dragSwatch < 0) return;
            DrawFrame(SwatchRect(row, s_dragSwatch));
            int over = SwatchAt(row, Event.current.mousePosition);
            if (over >= 0 && over != s_dragSwatch) DrawFrame(SwatchRect(row, over));
        }

        private static void DrawFrame(Rect rect)
        {
            const float Thickness = 2f;
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, Thickness), Color.white);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - Thickness, rect.width, Thickness), Color.white);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, Thickness, rect.height), Color.white);
            EditorGUI.DrawRect(new Rect(rect.xMax - Thickness, rect.y, Thickness, rect.height), Color.white);
        }

        /// <summary>適用先に当てた配色の、色見本の 2 色を入れ替える。編集は控えを使わず引き直す（Apply と同じ理由）</summary>
        private static void SwapPresetColors(int from, int to)
        {
            if (!ToolSession.TryGetActiveRoot(out var root)) return;
            var component = root.GetComponent<ClickRecolor>();
            var applied = PresetApply.FindForRange(component, PresetRangeField.Alive(ToolSession.PresetTargets, root));
            if (!PresetApply.CanSwapColors(applied, s_preset.colors, s_preset.id)) return;
            ToolPanelOverlay.FinishDrag();
            if (PresetApply.SwapColors(component, applied, from, to)) SceneView.RepaintAll();
        }

        /// <summary>
        /// ［色を入れ替える］（更新アイコン）。押されたら true。押せないときは色見本と同じく、ボタンにせず理由をツールチップに持つ薄いラベルにする
        /// </summary>
        private static bool DrawSwapButton(Rect rect)
        {
            // 文字の記号（♻ など）にしないのは、エディタの文字に無い記号だと豆腐になるため。必ずある組み込みアイコンを使う
            var icon = EditorGUIUtility.IconContent(EditorGUIUtility.isProSkin ? "d_Refresh" : "Refresh").image;
            if (s_applyBlock == PresetApplyBlock.None)
            {
                return GUI.Button(rect, new GUIContent(icon, Locales.Tr("Scene:ColorBar:SwapTooltip")), s_headerButton) && Event.current.button == 0;
            }
            string reason = s_applyBlock == PresetApplyBlock.NoRange ? Locales.Tr("Scene:ColorBar:SwapNoRange")
                : s_applyBlock == PresetApplyBlock.EmptyPreset ? Locales.Tr("Scene:ColorBar:SwapEmptyPreset")
                : Locales.Tr("Scene:ColorBar:SwapNoRenderer");
            var saved = GUI.color;
            GUI.color = new Color(saved.r, saved.g, saved.b, saved.a * DisabledAlpha);
            GUI.Label(rect, new GUIContent(icon, reason), s_headerButton);
            GUI.color = saved;
            return false;
        }

        /// <summary>
        /// ［新しいプリセット］（＋のアイコン）。押されたら true。適用先が空のあいだは、空にする物が無いので薄いラベルにする。
        /// ［適用先］の一覧の窓に置かないのは、適用先を足すたびに前の物と1つのプリセットにまとまることに、窓を開くまで気づけないため
        /// </summary>
        private static bool DrawNewPresetButton(Rect rect)
        {
            var icon = EditorGUIUtility.FindTexture(EditorGUIUtility.isProSkin ? "d_Toolbar Plus" : "Toolbar Plus");
            var content = icon != null ? new GUIContent(icon, Locales.Tr("Scene:ColorBar:NewPresetTooltip"))
                : new GUIContent("+", Locales.Tr("Scene:ColorBar:NewPresetTooltip"));
            if (s_rangeCount > 0) return GUI.Button(rect, content, s_headerButton) && Event.current.button == 0;
            var saved = GUI.color;
            GUI.color = new Color(saved.r, saved.g, saved.b, saved.a * DisabledAlpha);
            GUI.Label(rect, content, s_headerButton);
            GUI.color = saved;
            return false;
        }

        /// <summary>
        /// ［適用先（数）］のボタン。押すと一覧（PresetRangePopup）を開くので true を返す（開くのは描き終えてから）。
        /// Hierarchy からのドラッグ（複数可）はこのボタンで受け、今の適用先に足して今のプリセットを当てる。対象の外の物だけなら受け取らない。右クリックで空にする
        /// </summary>
        private static bool DrawRangeButton(Rect rect)
        {
            var e = Event.current;
            ToolSession.TryGetActiveRoot(out var root);
            bool filled = s_rangeCount > 0;
            // ボタンより先に見る（ボタンは右ボタンでも押されたことになる）
            if (filled && IsRightMouseDown(rect)) ShowClearRangeMenu();

            if ((e.type == EventType.DragUpdated || e.type == EventType.DragPerform) && rect.Contains(e.mousePosition))
            {
                var accepted = PresetRangeField.Acceptable(root, DragAndDrop.objectReferences);
                DragAndDrop.visualMode = accepted.Count > 0 ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
                if (e.type == EventType.DragPerform && accepted.Count > 0)
                {
                    DragAndDrop.AcceptDrag();
                    var range = PresetRangeField.Alive(ToolSession.PresetTargets, root);
                    PresetRangeField.Add(range, accepted);
                    PresetRangePopup.SetRange(range);
                    // 落とした時点で今のプリセットを当てる（窓でプリセットを選んだ時点で当てるのと同じ）。
                    // ［色を入れ替える］を押さないと当たらないと、当てる操作が更新アイコンしか無いことに気づけない。
                    // 描いている途中で編集を書き換えないよう、描き終えてから当てる
                    EditorApplication.delayCall += () => ApplyPreset(SceneView.lastActiveSceneView, rotate: false);
                }
                e.Use();
            }

            string text = filled ? Locales.Tr("Scene:ColorBar:RangeButton", s_rangeCount) : Locales.Tr("Scene:ColorBar:RangeEmpty");
            bool open = GUI.Button(rect, new GUIContent(text, s_rangeTooltip), s_headerPullDown) && e.button == 0;
            if (e.type == EventType.Repaint)
            {
                // 空のあいだは白地に黒い文字で描き直す。暗いバーの中でほかのボタンと同じ見た目だと、Hierarchy からドラッグして
                // 入れられる場所だと気づきにくい。1つ以上入ったあとは目立たせる必要がないので元の見た目に戻し、重ねたときの水色だけ残す。
                // 押す・右クリックの扱いは上の GUI.Button のまま
                bool hovering = DragAndDrop.objectReferences.Length > 0 && rect.Contains(e.mousePosition)
                    && PresetRangeField.Acceptable(root, DragAndDrop.objectReferences).Count > 0;
                if (filled && !hovering) return open;
                if (s_dropStyle == null)
                {
                    s_dropStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip };
                    s_dropStyle.normal.textColor = Color.black;
                }
                EditorGUI.DrawRect(rect, hovering ? new Color(0.62f, 0.82f, 1f) : Color.white);
                var textRect = new Rect(rect.x + DropTextInset, rect.y, rect.width - DropTextInset - DropArrowWidth, rect.height);
                GUI.Label(textRect, new GUIContent(text, s_rangeTooltip), s_dropStyle);
                GUI.Label(new Rect(rect.xMax - DropArrowWidth, rect.y, DropArrowWidth, rect.height), "▾", s_dropStyle);
            }
            return open;
        }

        private static void ShowClearRangeMenu()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(Locales.Tr("Scene:ColorBar:RangeClear")), false, ClearRange);
            menu.ShowAsContext();
            Event.current.Use();
        }

        private static void ClearRange() => PresetRangePopup.RemoveFromRange(new List<GameObject>());

        /// <summary>
        /// 適用先に、選んでいるプリセットを当てる（rotate なら［色を入れ替える］として当てはめ方を 1 つずらし、でなければ窓で選んだときとしてずらさずに当てる）。
        /// 適用先が空などで当てられないときは何もしない。対象・適用先・プリセットは控えを使わず引き直す（Apply と同じ理由）。
        /// 押せたのに当てられなかったとき（GPU が使えない・色が読めない）は Scene に知らせる。
        /// パネルの一時メッセージにしないのは、パネルの色欄は編集かプリセットを選んでいる間しか出ず、当てられなかったときは選ぶ物が無いため
        /// </summary>
        internal static void ApplyPreset(EditorWindow window, bool rotate)
        {
            if (!ToolSession.TryGetActiveRoot(out var root)) return;
            var preset = ColorSetSelection.Resolve(ColorSetSelection.SelectedId, UserColorSetsStore.Get());
            var range = PresetRangeField.Alive(ToolSession.PresetTargets, root);
            if (PresetRangeField.Block(root.GetComponent<ClickRecolor>(), range, preset.colors.Count) != PresetApplyBlock.None) return;
            // 色のホイールなどのドラッグのまとめを閉じる（閉じないと、当てたのが前のドラッグと同じ取り消しに畳まれる）
            ToolPanelOverlay.FinishDrag();
            var component = TargetResolver.GetOrAddComponent(root);
            if (component == null) return;
            // 一覧で適用先を変えたあとは、さっき当てた編集を新しい適用先に差し替える（足すと前の適用先の編集が残って色が重なる）
            var applied = PresetApply.Apply(component, range, preset.colors, preset.id, SimilarColorMerge.Distance, BoundaryBlur.Value, rotate,
                ToolSession.PresetEditId);
            if (applied != null)
            {
                ToolSession.PresetEditId = applied.id;
                // 当てたプリセットをそのまま選んで、パネルにその調整を出す（編集一覧で選んだときと同じ順で、仮の編集を捨ててから選ぶ）
                RecolorSceneTool.SelectEdit(null);
                ToolSession.CurrentPresetId = applied.id;
            }
            else if (window != null) window.ShowNotification(new GUIContent(Locales.Tr("Scene:ColorBar:SwapFailed")));
            SceneView.RepaintAll();
        }

        internal static bool IsRightMouseDown(Rect rect)
        {
            var e = Event.current;
            return e.type == EventType.MouseDown && e.button == 1 && rect.Contains(e.mousePosition);
        }

        private static void ShowRemoveColorMenu(string setId, Color color)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(Locales.Tr("Scene:ColorBar:RemoveFromPreset")), false, () =>
            {
                if (UserColorSetsStore.Get().RemovingColorDeletesSet(setId, color) && !ColorSetPickerPopup.ConfirmDeleteSet()) return;
                if (UserColorSetsStore.Update(sets => sets.RemoveColor(setId, color))) SceneView.RepaintAll();
            });
            menu.ShowAsContext();
            Event.current.Use();
        }

        /// <summary>
        /// 今触っている色をお気に入りに足す（☆）・外す（★）ボタン。押されたら true。
        /// 押せないときは色見本と同じく、ボタンにせず理由をツールチップに持つラベルにする
        /// </summary>
        private static bool DrawFavoriteButton(Rect rect)
        {
            switch (s_favoriteState)
            {
                case FavoriteState.CanAdd:
                    return GUI.Button(rect, new GUIContent("☆", Locales.Tr("Scene:ColorBar:FavoriteAdd")), s_favoriteButtonStyle) && Event.current.button == 0;
                case FavoriteState.Already:
                    return GUI.Button(rect, new GUIContent("★", Locales.Tr("Scene:ColorBar:FavoriteAlready")), s_favoriteButtonStyle) && Event.current.button == 0;
                default:
                    string reason = DisabledReason();
                    var saved = GUI.color;
                    GUI.color = new Color(saved.r, saved.g, saved.b, saved.a * DisabledAlpha);
                    GUI.Label(rect, new GUIContent("☆", reason), s_favoriteLabelStyle);
                    GUI.color = saved;
                    return false;
            }
        }

        /// <summary>今触っている色がお気に入りにあれば外し、無ければ足す。編集と色は控えを使わず引き直す（ResolveEditingColor と同じ理由）</summary>
        private static void ToggleEditingColorFavorite()
        {
            if (!ToolPanelOverlay.ResolveEditingColor(out _, out var edit, out var target).CanApply) return;
            Color color = ToolPanelOverlay.EditingColor(edit, target);
            if (UserColorSetsStore.Update(sets => sets.ToggleFavorite(color))) SceneView.RepaintAll();
        }

        private static Rect SwatchRect(Rect row, int index) =>
            new Rect(row.x + index * (SwatchWidth + SwatchGap), row.y, SwatchWidth, SwatchHeight);

        /// <summary>
        /// 色見本を 1 つ描き、押されたら true。押せないときはボタンにせず、理由をツールチップに持つラベルにする
        /// （無効にしたボタンはツールチップが出ないことがあり、押せない理由を伝えられない）。
        /// draggable なら、押せないときも薄くせず tooltip を出す（ドラッグはできるため）
        /// </summary>
        internal static bool DrawSwatch(Rect rect, Color color, string tooltip, bool draggable = false)
        {
            bool canApply = s_destination.CanApply;
            bool clicked = false;
            // 左ボタンだけを見る（GUI.Button は右ボタンでも押されたことになり、消すつもりの右クリックで色が入る）
            if (canApply) clicked = GUI.Button(rect, new GUIContent(string.Empty, tooltip)) && Event.current.button == 0;
            else GUI.Label(rect, new GUIContent(string.Empty, draggable ? tooltip : DisabledReason()));
            if (Event.current.type == EventType.Repaint)
            {
                var inner = new Rect(rect.x + 3f, rect.y + 3f, rect.width - 6f, rect.height - 6f);
                EditorGUI.DrawRect(inner, new Color(color.r, color.g, color.b, canApply || draggable ? 1f : DisabledAlpha));
            }
            return clicked;
        }

        /// <summary>
        /// 今の編集の今触っている色に入れる（色パネルの履歴の色見本と同じ処理。履歴にも入る）。スポイトを持っていれば置く。
        /// 編集と入れる先は ResolveEditingColor で引き直す（控えを使わない理由はそちら）
        /// </summary>
        internal static void Apply(Color color)
        {
            if (!ToolSession.TryGetActiveRoot(out _)) return;
            var destination = ToolPanelOverlay.ResolveEditingColor(out var component, out var edit, out var target);
            if (!destination.CanApply) return;
            ToolPanelOverlay.CommitColor(component, edit, new Color(color.r, color.g, color.b, 1f), target);
            // ほかの取り方で色を決めたので、Scene から色を取るスポイトは要らなくなる（持ったままだと次の Scene のクリックで色が変わる）
            ToolSession.EyedropperActive = false;
            SceneView.RepaintAll();
        }
    }
}
