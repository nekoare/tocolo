using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Localization;
using Nekoare.ClickRecolor.Editor.Preset;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 色バー。アバターで今使っている色・最近使った色・選んでいるプリセットの色見本を横に並べ、押すと今の編集の今触っている色に入れる。
    /// 出し入れと位置合わせは RecolorSceneTool が行う
    /// </summary>
    [Overlay(typeof(SceneView), Id, "Tocolo: 色")]
    internal sealed class ColorBarOverlay : IMGUIOverlay
    {
        internal const string Id = "ClickRecolor/ColorBar";
        /// <summary>中身が未測定のときの推定の高さ（見出し 1 行＋色見本）</summary>
        internal const float EstimatedHeight = 48f;

        private const string OpenKey = "ClickRecolor.ColorBarOpen";
        private const float SwatchWidth = 30f;
        private const float SwatchHeight = 26f;
        private const float SwatchGap = 2f;
        private const float SectionGap = 12f;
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
        /// プリセットの適用先の欄の幅。名前の長さで変えない（適用先を入れるたびにバー全体の幅が変わり、Scene の上で横へずれる）
        /// </summary>
        private const float RangeFieldWidth = 110f;
        /// <summary>「まとめて変える」をやめる［×］の幅と、文字とのあいだ</summary>
        private const float BulkStopWidth = 16f;
        private const float BulkStopGap = 2f;
        private const float SwapButtonWidth = 24f;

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

        // Layout のときに取る控え。色見本を押すとその色が履歴の先頭へ移り、アバターの色も変わるので、
        // 同じ描画の途中で並びを読み直すと部品の数が Layout と食い違う
        private static readonly List<AvatarColors.Entry> s_avatar = new List<AvatarColors.Entry>();
        private static int s_avatarMore;
        private static readonly List<Color> s_recent = new List<Color>();
        private static ColorBarDestination s_destination;
        private static float s_avatarWidth;
        private static float s_recentWidth;
        private static float s_emptyWidth;
        private static float s_width;
        // 選んでいるセットは参照のまま持てる（ColorSet は作ったあと変わらない）
        private static ColorSet s_preset;
        // 色見本に並べる順（適用先の編集が当てはめ方をずらしていれば、その数だけ回した順）
        private static List<Color> s_presetShown = new List<Color>();
        private static FavoriteState s_favoriteState;
        private static float s_presetButtonWidth;
        private static float s_presetWidth;

        private enum FavoriteState { CanAdd, Already, Disabled }

        private static PresetApplyBlock s_applyBlock;
        private static int s_rangeCount;
        private static string s_rangeTooltip;

        // 「まとめて変える」色の 16 進（ToolSession.BulkColorHex の控え。していないときは null）
        private static string s_bulkHex;
        private static float s_bulkTextWidth;
        private static float s_bulkButtonWidth;
        /// <summary>見出しの［まとめて］を押したあと、まとめて変える色を選ぶ間か（次に押したアバターの色をまとめて変える色にする）</summary>
        private static bool s_bulkPicking;

        private static float s_naturalHeight;
        private static GUIStyle s_bulkStyle;
        private static GUIStyle s_emptyStyle;
        private static GUIStyle s_moreStyle;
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
                    DrawAvatarColors();
                    GUILayout.Space(SectionGap);
                    DrawRecentColors();
                    GUILayout.Space(SectionGap);
                    DrawPreset(containerWindow);
                }
            }
            finally
            {
                EditorGUILayout.EndVertical();
                OverlayScaler.End(this, scope);
            }
        }

        private static void EnsureStyles()
        {
            if (s_bulkStyle != null) return;
            s_bulkStyle = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleLeft };
            s_emptyStyle = new GUIStyle(EditorStyles.centeredGreyMiniLabel) { alignment = TextAnchor.MiddleLeft };
            s_moreStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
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
            s_bulkTextWidth = s_bulkStyle.CalcSize(new GUIContent(Locales.Tr("Scene:ColorBar:DestBulk"))).x;
            s_bulkButtonWidth = EditorStyles.miniButton.CalcSize(new GUIContent(Locales.Tr("Scene:ColorBar:DestBulk"))).x;
            s_presetButtonWidth = ColorBarLayout.PullDownWidth(EditorStyles.miniPullDown.CalcSize(new GUIContent(Locales.Tr("Scene:ColorBar:Preset"))).x);
            s_presetWidth = Mathf.Max(s_presetButtonWidth + SwatchGap + RangeFieldWidth + SwatchGap + SwapButtonWidth + SwatchGap + SwapButtonWidth, PresetSwatchesWidth());

            var range = PresetRangeField.Alive(ToolSession.PresetTargets, hasRoot ? root : null);
            s_rangeCount = range.Count;
            s_rangeTooltip = RangeTooltip(range);
            s_applyBlock = PresetRangeField.Block(component, range, s_preset.colors.Count);
            s_presetShown = PresetApply.ShownOrder(s_preset.colors, PresetApply.FindForRange(component, range), s_preset.id);

            // Scene の幅に収まらないときは、アバターの色と最近使った色の数を減らす。プリセットは減らさない
            var areaOfHead = EditAreas.AreaOfHeadIn(component);
            var all = AvatarColors.Collect(component, areaOfHead);
            // まとめて変える色がアバターから無くなっていたら（取り消し・手での色変え・編集の削除）やめる。
            // バーに並びきらない色も見る（並ばないだけの色でやめてしまわないように）
            s_bulkHex = ToolSession.BulkColorHex;
            if (s_bulkHex != null && !all.Exists(entry => AvatarColors.Hex(entry.color) == s_bulkHex))
            {
                ToolSession.BulkColorHex = null;
                s_bulkHex = null;
            }
            var recentAll = RecentColors.Get();
            int recentCount = Mathf.Min(recentAll.Count, ColorBarLayout.RecentLimit(viewHeight));
            // 見出しの横の「まとめて ×」の幅も常に入れておく（まとめて変えるを始めたときにバー全体が横へ動かないように）
            float avatarLabelWidth = MiniLabelWidth("Scene:ColorBar:AvatarColors") + BulkStopGap * 2f + BulkAreaWidth;
            float recentLabelWidth = MiniLabelWidth("Scene:Color:Recent");
            s_favoritesButtonWidth = ColorBarLayout.PullDownWidth(EditorStyles.miniPullDown.CalcSize(new GUIContent(Locales.Tr("Scene:ColorBar:Favorites"))).x);
            // ☆は最近使った色の行の頭に置く（並べる色の数に関わらず常にある）
            float fixedWidth = SectionGap * 2f + s_presetWidth + FavoriteButtonWidth + SwatchGap;
            int slots = ColorBarLayout.SlotsIn(fitWidth - fixedWidth, SwatchWidth, SwatchGap);
            while (true)
            {
                var shown = ColorBarLayout.Decide(slots, all.Count, recentCount);
                s_avatar.Clear();
                for (int i = 0; i < shown.avatar; i++) s_avatar.Add(all[i]);
                s_avatarMore = shown.avatarMore;
                s_recent.Clear();
                for (int i = 0; i < shown.recent; i++) s_recent.Add(recentAll[i]);

                s_avatarWidth = Mathf.Max(avatarLabelWidth, s_avatar.Count == 0 ? emptyWidth : SwatchesWidth(s_avatar.Count + (s_avatarMore > 0 ? 1 : 0)));
                s_recentWidth = Mathf.Max(recentLabelWidth + FavoritesButtonGap + s_favoritesButtonWidth,
                    FavoriteButtonWidth + SwatchGap + (s_recent.Count == 0 ? emptyWidth : SwatchesWidth(s_recent.Count)));
                s_width = fixedWidth + s_avatarWidth + s_recentWidth;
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
        private static string DisabledReason()
        {
            switch (s_destination.kind)
            {
                case ColorBarDestinationKind.NoEdit: return Locales.Tr("Scene:ColorBar:DisabledNoEdit");
                case ColorBarDestinationKind.MatchMode: return Locales.Tr("Scene:ColorBar:DisabledMatch");
                default: return null;
            }
        }

        /// <summary>見出しの横の、［まとめて］ボタンか「まとめて ×」を置く幅（どちらのときもバーの幅が変わらないよう大きい方）</summary>
        private static float BulkAreaWidth => Mathf.Max(s_bulkTextWidth + BulkStopGap + BulkStopWidth, s_bulkButtonWidth);

        /// <summary>
        /// 見出し。「この色をまとめて変える」の間は横に「まとめて ×」を出し、× でやめられるようにする。
        /// それ以外の間は［まとめて］ボタンを出す（押してからアバターの色を押すと、その色をまとめて変える。右クリックを知らなくても始められるように）
        /// </summary>
        private static void DrawAvatarHeader()
        {
            var header = GUILayoutUtility.GetRect(new GUIContent(Locales.Tr("Scene:ColorBar:AvatarColors")), EditorStyles.miniLabel, GUILayout.Width(s_avatarWidth), GUILayout.Height(HeaderHeight));
            float labelWidth = MiniLabelWidth("Scene:ColorBar:AvatarColors");
            GUI.Label(new Rect(header.x, header.y, labelWidth, header.height),
                new GUIContent(Locales.Tr("Scene:ColorBar:AvatarColors"), Locales.Tr("Scene:ColorBar:AvatarColorsTooltip")), EditorStyles.miniLabel);
            if (s_bulkHex == null)
            {
                if (s_avatar.Count == 0) return;
                var buttonRect = ColorBarLayout.HeaderButton(header, header.x + labelWidth + BulkStopGap * 2f, s_bulkButtonWidth);
                string tooltip = Locales.Tr(s_bulkPicking ? "Scene:ColorBar:BulkPicking" : "Scene:ColorBar:BulkPick");
                bool picking = GUI.Toggle(buttonRect, s_bulkPicking, new GUIContent(Locales.Tr("Scene:ColorBar:DestBulk"), tooltip), s_headerButton);
                if (picking != s_bulkPicking)
                {
                    s_bulkPicking = picking;
                    SceneView.RepaintAll();
                }
                return;
            }
            float x = header.x + labelWidth + BulkStopGap * 2f;
            GUI.Label(new Rect(x, header.y, s_bulkTextWidth, header.height),
                new GUIContent(Locales.Tr("Scene:ColorBar:DestBulk"), Locales.Tr("Scene:ColorBar:DestBulkTooltip")), s_bulkStyle);
            float stopSize = Mathf.Min(BulkStopWidth, header.height);
            var stopRect = new Rect(x + s_bulkTextWidth + BulkStopGap, header.y + (header.height - stopSize) * 0.5f, stopSize, stopSize);
            if (GUI.Button(stopRect, new GUIContent("×", Locales.Tr("Scene:ColorBar:BulkStop")), s_favoriteButtonStyle) && Event.current.button == 0)
            {
                ToolSession.BulkColorHex = null;
                SceneView.RepaintAll();
            }
        }

        private static void DrawAvatarColors()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(s_avatarWidth)))
            {
                DrawAvatarHeader();
                var row = GUILayoutUtility.GetRect(s_avatarWidth, SwatchHeight, GUILayout.Width(s_avatarWidth), GUILayout.Height(SwatchHeight));
                if (s_avatar.Count == 0)
                {
                    GUI.Label(row, Locales.Tr("Scene:ColorBar:Empty"), s_emptyStyle);
                    return;
                }
                Color? clicked = null;
                string pickedHex = null;
                for (int i = 0; i < s_avatar.Count; i++)
                {
                    var entry = s_avatar[i];
                    string hex = AvatarColors.Hex(entry.color);
                    string tooltip = Locales.Tr("Scene:ColorBar:SlotCount", hex, entry.slotCount);
                    var rect = SwatchRect(row, i);
                    // 色見本のボタンより先に見る（ボタンは右ボタンでも押されたことになる）。色を入れられない間でも始められる
                    if (IsRightMouseDown(rect)) ShowBulkMenu(hex);
                    if (DrawSwatch(rect, entry.color, tooltip, framed: hex == s_bulkHex, pickable: s_bulkPicking))
                    {
                        if (s_bulkPicking) pickedHex = hex;
                        else clicked = entry.color;
                    }
                }
                if (pickedHex != null) StartBulk(pickedHex);
                if (s_avatarMore > 0)
                {
                    GUI.Label(SwatchRect(row, s_avatar.Count),
                        new GUIContent("+" + s_avatarMore, Locales.Tr("Scene:ColorBar:MoreColors", s_avatarMore)), s_moreStyle);
                }
                // 並びを描き終えてから入れる（描いている途中で編集を書き換えない）
                if (clicked.HasValue) Apply(clicked.Value);
            }
        }

        private static void DrawRecentColors()
        {
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(s_recentWidth)))
            {
                var header = GUILayoutUtility.GetRect(new GUIContent(Locales.Tr("Scene:Color:Recent")), EditorStyles.miniLabel, GUILayout.Width(s_recentWidth), GUILayout.Height(HeaderHeight));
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
                // 高さは他の区画の見出し（miniLabel）に合わせる。ボタンの高さで取ると、この区画の色見本だけ下にずれる
                var headerRect = GUILayoutUtility.GetRect(buttonContent, EditorStyles.miniLabel, GUILayout.Width(s_presetWidth), GUILayout.Height(HeaderHeight));
                var buttonRect = ColorBarLayout.HeaderButton(headerRect, headerRect.x, s_presetButtonWidth);
                bool open = GUI.Button(buttonRect, buttonContent, s_headerPullDown);
                var rangeRect = ColorBarLayout.HeaderButton(headerRect, buttonRect.xMax + SwatchGap, RangeFieldWidth);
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
                for (int i = 0; i < s_presetShown.Count; i++)
                {
                    var color = s_presetShown[i];
                    var rect = SwatchRect(row, i);
                    // 色見本のボタンより先に見る（ボタンは右ボタンでも押されたことになる）。色を入れられない間でも消せる
                    if (s_preset.CanEdit && IsRightMouseDown(rect)) ShowRemoveColorMenu(s_preset.id, color);
                    if (DrawSwatch(rect, color, "#" + AvatarColors.Hex(color))) clicked = color;
                }

                // 並びを描き終えてから実行する（描いている途中で編集や保存データを書き換えない）
                if (clicked.HasValue) Apply(clicked.Value);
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
                var textRect = new Rect(rect.x + 4f, rect.y, rect.width - 4f - DropArrowWidth, rect.height);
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

        /// <summary>アバターの色見本の右クリック。その色を「まとめて変える」色にする</summary>
        private static void ShowBulkMenu(string hex)
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(Locales.Tr("Scene:ColorBar:BulkStart")), false, () => StartBulk(hex));
            menu.ShowAsContext();
            Event.current.Use();
        }

        private static void StartBulk(string hex)
        {
            s_bulkPicking = false;
            ToolSession.BulkColorHex = hex;
            SceneView.RepaintAll();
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
        /// framed なら「まとめて変える」色の印として枠を付ける。pickable なら入れる先が無くても押せる（まとめて変える色を選ぶ間）
        /// </summary>
        internal static bool DrawSwatch(Rect rect, Color color, string tooltip, bool framed = false, bool pickable = false)
        {
            // まとめて変える間は、今の編集が無くても・お手本に合わせる編集でも押せる（入れる先は今の編集ではない）
            bool canApply = s_destination.CanApply || s_bulkHex != null || pickable;
            bool clicked = false;
            // 左ボタンだけを見る（GUI.Button は右ボタンでも押されたことになり、消すつもりの右クリックで色が入る）
            if (canApply) clicked = GUI.Button(rect, new GUIContent(string.Empty, tooltip)) && Event.current.button == 0;
            else GUI.Label(rect, new GUIContent(string.Empty, DisabledReason()));
            if (Event.current.type == EventType.Repaint)
            {
                var inner = new Rect(rect.x + 3f, rect.y + 3f, rect.width - 6f, rect.height - 6f);
                if (framed)
                {
                    // 白い枠の外に暗い線を重ねる（白だけだと明るい色で、暗い線だけだと暗い色で見えない）
                    EditorGUI.DrawRect(rect, new Color(0.1f, 0.1f, 0.1f, 1f));
                    EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), Color.white);
                }
                EditorGUI.DrawRect(inner, new Color(color.r, color.g, color.b, canApply ? 1f : DisabledAlpha));
            }
            return clicked;
        }

        /// <summary>
        /// 「まとめて変える」色を使っている所を、押した色に変える。続けて別の色を試せるよう、変えたあとはその色をまとめて変える色にする。
        /// 手で 1 色選ぶ操作なので、最近使った色にも入れる
        /// </summary>
        private static void ApplyBulk(ClickRecolor component, Color color)
        {
            if (component == null) return;
            color = new Color(color.r, color.g, color.b, 1f);
            ToolPanelOverlay.FinishDrag();
            if (!ColorSwap.ReplaceColor(component, ToolSession.BulkColorHex, color, DarkEndCarry.Shared)) return;
            ToolSession.BulkColorHex = AvatarColors.Hex(color);
            RecentColors.Push(color);
            SceneView.RepaintAll();
        }

        /// <summary>
        /// 今の編集の今触っている色に入れる（色パネルの履歴の色見本と同じ処理。履歴にも入る）。
        /// 編集と入れる先は ResolveEditingColor で引き直す（控えを使わない理由はそちら）
        /// </summary>
        internal static void Apply(Color color)
        {
            if (!ToolSession.TryGetActiveRoot(out _)) return;
            var destination = ToolPanelOverlay.ResolveEditingColor(out var component, out var edit, out var target);
            if (ToolSession.BulkColorHex != null)
            {
                ApplyBulk(component, color);
                return;
            }
            if (!destination.CanApply) return;
            ToolPanelOverlay.CommitColor(component, edit, new Color(color.r, color.g, color.b, 1f), target);
            SceneView.RepaintAll();
        }
    }
}
