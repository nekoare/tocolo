using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// IMGUI のオーバーレイを、右端のつまみのドラッグで比率を保ったまま拡大縮小する（ユーザー要望 2026-09-26）。
    /// Unity のリサイズ機能（Overlay.size / minSize / maxSize）は 2 つのオーバーレイで大きさが連動して見え、再起動後に最大になる
    /// （実測した幅を倍率にすると、幅→中身→幅の循環で膨らむ）ため使わない。倍率は自前で EditorPrefs に保存する。
    /// 使い方: OnGUI の先頭で Begin（GUI.matrix を倍率で拡大し、基準幅の領域を開く）、中身を基準幅で描き、最後に End（つまみを描いて戻す）
    /// </summary>
    internal static class OverlayScaler
    {
        /// <summary>
        /// オーバーレイの今の実際の幅（見出し込み）。Unity は見出し（表示名）の文字幅より狭くしないので、倍率を小さくすると中身の幅より広くなる。
        /// 隣に並べる位置を中身の幅だけで決めると、その差だけパネルに食い込む。測れなければ、中身の幅 fallback に枠の左右の余白を足したものと、
        /// 見出しの文字幅の見積もりの大きいほう
        /// </summary>
        internal static float ActualWidth(Overlay overlay, float fallback)
        {
            if (overlay == null) return fallback;
            float width = float.NaN;
            try
            {
                // 公開されていないので名前で引く（無い版では見出しの文字幅から見積もる）
                if (!s_rootLooked)
                {
                    s_rootLooked = true;
                    s_rootProperty = typeof(Overlay).GetProperty("rootVisualElement",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                }
                if (s_rootProperty?.GetValue(overlay) is UnityEngine.UIElements.VisualElement root) width = root.layout.width;
            }
            catch (System.Exception)
            {
                width = float.NaN;
            }
            if (float.IsNaN(width) || width <= 0f)
            {
                return Mathf.Max(fallback + FrameSidePadding, EditorStyles.boldLabel.CalcSize(new GUIContent(overlay.displayName)).x + HeaderPadding);
            }
            return Mathf.Max(width, fallback);
        }

        /// <summary>オーバーレイの枠が中身の左右に足す余白の見積もり（実際の幅を測れないときだけ使う）</summary>
        private const float FrameSidePadding = 12f;

        /// <summary>見出しの文字の左右（つまみの印と余白）の幅の見積もり</summary>
        private const float HeaderPadding = 32f;
        private static System.Reflection.PropertyInfo s_rootProperty;
        private static bool s_rootLooked;

        private const float MinScale = 0.5f;
        private const float MaxScale = 1.5f;
        /// <summary>中身（スクロールバー含む）とつまみの間に空ける隙間（基準倍率での px）。スクロールバーに干渉して掴み直しにくい（実機 2026-09-27）ので広めに</summary>
        private const float GripGap = 10f;
        /// <summary>つまみ（ドラッグで大きさを変える帯）の幅（基準倍率での px）</summary>
        private const float GripWidth = 12f;
        /// <summary>中身の右に足す幅の合計（隙間＋つまみ）</summary>
        private const float GripSpace = GripGap + GripWidth;
        /// <summary>つまみの札の高さ（基準倍率での px。背の低い色バーではこれより縮める）</summary>
        private const float GripMarkHeight = 36f;
        private const string ScaleKeyPrefix = "ClickRecolor.OverlayScale.";
        private static readonly int s_gripHint = "ClickRecolor.OverlayGrip".GetHashCode();

        /// <summary>つまみをドラッグ中か（hotControl を握っている）。離しが届かず握ったままになると Scene の操作を奪うので、外から解除できるようにする</summary>
        public static bool Dragging { get; private set; }
        private static int s_dragControl;
        /// <summary>ドラッグ開始時の画面座標の x と倍率（相対移動で倍率を決める。絶対位置だと寄せ直しで飛ぶ）</summary>
        private static float s_dragStartScreenX;
        private static float s_dragStartScale;
        private static double s_lastDragTime;
        /// <summary>この秒数ドラッグのイベントが無ければ離したとみなす（離しのイベントが別ウィンドウで消えたとき用）</summary>
        private const double DragTimeoutSeconds = 1.5;

        [InitializeOnLoadMethod]
        private static void Subscribe()
        {
            EditorApplication.update += () =>
            {
                if (Dragging && EditorApplication.timeSinceStartup - s_lastDragTime > DragTimeoutSeconds) ForceEndDrag();
            };
            // HideAndDontSave の画像はリロードで消えず、static の参照だけが外れて作り直されるので、ここで捨てる
            AssemblyReloadEvents.beforeAssemblyReload += DestroyArrowsTexture;
        }

        private static void DestroyArrowsTexture()
        {
            if (s_arrowsTexture != null) Object.DestroyImmediate(s_arrowsTexture);
            s_arrowsTexture = null;
        }

        /// <summary>つまみのドラッグを強制的に終える（hotControl も返す）。Scene 側で離し・押しを見たときや時間切れで呼ぶ</summary>
        public static void ForceEndDrag()
        {
            if (!Dragging) return;
            Dragging = false;
            if (GUIUtility.hotControl == s_dragControl) GUIUtility.hotControl = 0;
            s_dragControl = 0;
            SceneView.RepaintAll();
        }

        public struct Scope
        {
            public float scale;
            public Matrix4x4 savedMatrix;
            public Rect outer;
            public float baseWidth;
            public float contentHeight;
            public string id;
            /// <summary>つまみのコントロール ID（Begin の先頭で取る。後ろにスクロールビュー等が増減しても番号が変わらないようにする）</summary>
            public int gripControl;
            /// <summary>他のオーバーレイの倍率に追従しているか（つまみ無し）</summary>
            public bool follow;
        }

        /// <summary>覚えた倍率を捨てて、Scene ビューの高さで決まる最初の倍率に戻す</summary>
        [MenuItem("Tools/Tocolo/オーバーレイの大きさをリセット")]
        private static void ResetScales()
        {
            EditorPrefs.DeleteKey(ScaleKeyPrefix + ToolPanelOverlay.Id);
            EditorPrefs.DeleteKey(ScaleKeyPrefix + HintOverlay.Id);
            EditorPrefs.DeleteKey(ScaleKeyPrefix + UpdateCheck.UpdateNoticeOverlay.Id);
            EditorPrefs.DeleteKey(ScaleKeyPrefix + ColorBarOverlay.Id);
            SceneView.RepaintAll();
        }

        /// <summary>
        /// 以前の試作で Unity 側のリサイズ（size の上書き）が保存レイアウトに残っていると、中身に合わせた自動の大きさに戻らず切れるので、
        /// 反射で上書きを解除する（sizeOverridden は internal。無い環境では何もしない）
        /// </summary>
        public static void ClearUnitySizeOverride(Overlay overlay)
        {
            try
            {
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var prop = typeof(Overlay).GetProperty("sizeOverridden", flags);
                if (prop != null && prop.CanWrite) { prop.SetValue(overlay, false); return; }
                var field = typeof(Overlay).GetField("m_SizeOverridden", flags);
                field?.SetValue(overlay, false);
            }
            catch { /* 解除できなくても致命ではない */ }
        }

        /// <summary>
        /// Scene ビュー全体に収まる倍率の上限（x = 0 から右端までに中身＋つまみが入る大きさ）。位置は KeepInsideView で寄せるので、ここは全幅で見る
        /// </summary>
        private static float MaxScaleInView(Overlay overlay, float baseWidth)
        {
            try
            {
                var window = overlay.containerWindow;
                if (window == null || !overlay.floating) return MaxScale;
                float byView = (window.position.width - 16f) / Mathf.Max(baseWidth + GripSpace, 1f);
                return Mathf.Clamp(byView, MinScale, MaxScale);
            }
            catch
            {
                return MaxScale;
            }
        }

        /// <summary>オーバーレイ（id）の倍率（EditorPrefs。無ければ 1）。Scene ビュー全体に収まる上限で切る</summary>
        public static float CurrentScale(Overlay overlay, float baseWidth) => CurrentScale(overlay, overlay.id, baseWidth);

        /// <summary>scaleId の倍率を使う版（他のオーバーレイの倍率に追従させるとき）</summary>
        public static float CurrentScale(Overlay overlay, string scaleId, float baseWidth)
        {
            float saved = SavedScale(overlay, scaleId);
            return Mathf.Min(saved, MaxScaleInView(overlay, baseWidth));
        }

        /// <summary>
        /// 保存した倍率のまま描いて Scene ビューの幅に収まる、中身の幅（基準倍率での px）。測れない・浮いていないときは無限大。
        /// 収まらない中身は CurrentScale が倍率を下げて縮めるが、縮む前に中身の数を減らしたい側が使う
        /// </summary>
        internal static float BaseWidthThatFits(Overlay overlay)
        {
            try
            {
                var window = overlay.containerWindow;
                if (window == null || !overlay.floating) return float.PositiveInfinity;
                float saved = SavedScale(overlay, overlay.id);
                return (window.position.width - 16f) / saved - GripSpace;
            }
            catch
            {
                return float.PositiveInfinity;
            }
        }

        /// <summary>この高さ（px）以上の Scene ビューでは、自分で変えていない倍率を 1 のままにする</summary>
        internal const float AutoScaleViewHeight = 900f;

        /// <summary>
        /// Scene ビューが低いときに、自分で変えていない倍率を下げる下限。
        /// これより下げると、GUI.matrix で縮めた文字が細かすぎて読みにくい
        /// </summary>
        internal const float MinAutoScale = 0.8f;

        /// <summary>
        /// 倍率。saved（自分でつまみを動かして覚えた値）があればそのまま、無ければ Scene ビューの高さ viewHeight から決める。
        /// オーバーレイは画面の解像度にかかわらず同じ px で描かれるので、低い画面（FHD など）ほど Scene を大きく覆う。
        /// 高さで決めるのは、パネルが縦に長く、まず高さが足りなくなるため。高さが分からなければ 1
        /// </summary>
        internal static float ScaleFor(float? saved, float viewHeight)
        {
            if (saved.HasValue) return Mathf.Clamp(saved.Value, MinScale, MaxScale);
            if (float.IsNaN(viewHeight) || viewHeight <= 0f) return 1f;
            return Mathf.Clamp(viewHeight / AutoScaleViewHeight, MinAutoScale, 1f);
        }

        private static float SavedScale(Overlay overlay, string scaleId)
        {
            string key = ScaleKeyPrefix + scaleId;
            float? saved = EditorPrefs.HasKey(key) ? EditorPrefs.GetFloat(key, 1f) : (float?)null;
            return ScaleFor(saved, ViewHeight(overlay));
        }

        internal static float ViewHeight(Overlay overlay)
        {
            try
            {
                var window = overlay?.containerWindow;
                return window == null ? float.NaN : window.position.height;
            }
            catch
            {
                return float.NaN;
            }
        }

        private static void SetScale(Overlay overlay, float baseWidth, float scale)
        {
            EditorPrefs.SetFloat(ScaleKeyPrefix + overlay.id, Mathf.Clamp(scale, MinScale, MaxScaleInView(overlay, baseWidth)));
        }

        /// <summary>オーバーレイの枠（見出しと余白）が中身に足す高さの概算（位置合わせ用）</summary>
        private const float FrameHeight = 26f;

        /// <summary>オーバーレイごとの、はみ出しを寄せて最後にこちらが置いた位置（オーバーレイが捨てられたら一緒に消える）</summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Overlay, System.Runtime.CompilerServices.StrongBox<Vector2>> s_keptInside =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Overlay, System.Runtime.CompilerServices.StrongBox<Vector2>>();

        /// <summary>
        /// はみ出しを寄せて最後にこちらが置いた位置。位置を自前で覚える側が、ユーザーの移動と取り違えないために使う
        /// （寄せた位置を「動かされた」と覚えると、中身が縮んでも元の位置へ戻れなくなる）
        /// </summary>
        internal static bool TryGetKeptInsidePosition(Overlay overlay, out Vector2 position)
        {
            position = default;
            if (overlay == null || !s_keptInside.TryGetValue(overlay, out var box)) return false;
            position = box.Value;
            return true;
        }

        /// <summary>
        /// 大きさを変えた後に、オーバーレイが Scene ビューの右・下からはみ出していれば左・上へ寄せる（ユーザー提案 2026-09-26）。
        /// 倍率で制限するより、はみ出したぶんだけ動かす方が引っかからない。Layout イベントで呼ぶ（位置の変更は次の描画に効く）
        /// </summary>
        private static void KeepInsideView(Overlay overlay, float width, float height)
        {
            try
            {
                var window = overlay.containerWindow;
                if (window == null || !overlay.floating) return;
                var pos = overlay.floatingPosition;
                float maxX = Mathf.Max(0f, window.position.width - width - 8f);
                float maxY = Mathf.Max(ToolPanelOverlay.TopMargin, window.position.height - (height + FrameHeight) - 8f);
                var clamped = new Vector2(Mathf.Min(pos.x, maxX), Mathf.Min(pos.y, maxY));
                if ((clamped - pos).sqrMagnitude > 0.25f)
                {
                    overlay.floatingPosition = clamped;
                    s_keptInside.Remove(overlay);
                    s_keptInside.Add(overlay, new System.Runtime.CompilerServices.StrongBox<Vector2>(clamped));
                }
            }
            catch { /* 浮動でない・取れない場合は何もしない */ }
        }

        /// <summary>
        /// 中身の描画を始める。baseWidth×contentHeight（基準倍率での大きさ）＋つまみの幅を、倍率ぶん拡大した矩形をレイアウトに確保し、
        /// GUI.matrix を拡大にしてから GUILayout.BeginArea で基準の大きさの領域を開く。中身が変わる間は 1 フレーム下が切れるが、
        /// 呼び出し側が高さの変化で描き直しを要求するのですぐ追いつく
        /// </summary>
        public static Scope Begin(Overlay overlay, float baseWidth, float contentHeight) => Begin(overlay, baseWidth, contentHeight, null);

        /// <summary>
        /// followScaleId を渡すと、そのオーバーレイの倍率に追従する（自分のつまみは出さず、位置の寄せ直しもしない。除外リスト用）
        /// </summary>
        public static Scope Begin(Overlay overlay, float baseWidth, float contentHeight, string followScaleId)
        {
            bool follow = !string.IsNullOrEmpty(followScaleId);
            var scope = new Scope
            {
                scale = CurrentScale(overlay, follow ? followScaleId : overlay.id, baseWidth), savedMatrix = GUI.matrix, baseWidth = baseWidth,
                contentHeight = Mathf.Max(contentHeight, 1f), id = overlay.id, follow = follow,
                // 先頭で取る: スクロールバーが出た瞬間にコントロールの数が変わり、後ろで取った ID がずれてドラッグが切れる（実機 2026-09-27）
                gripControl = GUIUtility.GetControlID(s_gripHint, FocusType.Passive),
            };
            float extra = follow ? 0f : GripSpace;
            scope.outer = GUILayoutUtility.GetRect((baseWidth + extra) * scope.scale, scope.contentHeight * scope.scale, GUILayout.ExpandWidth(false));
            // ドラッグ中は寄せ直さない（寄せるとマウスとの相対位置が変わって倍率が飛び、端で引っかかる）。離した後の描画で寄せる
            if (!follow && Event.current.type == EventType.Layout && !Dragging) KeepInsideView(overlay, (baseWidth + extra) * scope.scale, scope.contentHeight * scope.scale);
            GUI.matrix = scope.savedMatrix * Matrix4x4.TRS(new Vector3(scope.outer.x, scope.outer.y, 0f), Quaternion.identity, new Vector3(scope.scale, scope.scale, 1f));
            GUILayout.BeginArea(new Rect(0f, 0f, baseWidth + extra, scope.contentHeight));
            return scope;
        }

        /// <summary>中身の描画を終える。右端につまみを描き（追従のときは描かない）、ドラッグで倍率を変える。GUI.matrix を戻す</summary>
        public static void End(Overlay overlay, in Scope scope)
        {
            if (!scope.follow) DrawGrip(overlay, scope);
            GUILayout.EndArea();
            GUI.matrix = scope.savedMatrix;
        }

        /// <summary>
        /// 右端のつまみ（基準倍率の座標で描く。GUI.matrix で倍率ぶん拡大される）。
        /// ドラッグ中はマウスの x（基準座標）を基準幅で割った比で倍率を変える（つまみの位置＝右端がマウスに追従する）
        /// </summary>
        private static void DrawGrip(Overlay overlay, in Scope scope)
        {
            // 当たり判定はスクロールバーとの隙間の右半分から右端まで（画面上で最低 16px）。縮小時に細くなって掴みにくいのを防ぐ
            float hitX = scope.baseWidth + GripGap * 0.5f;
            float hitWidth = Mathf.Max(GripSpace - GripGap * 0.5f, 16f / Mathf.Max(scope.scale, 0.01f));
            var rect = new Rect(hitX, 0f, hitWidth, scope.contentHeight);
            int id = scope.gripControl;
            var e = Event.current;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && rect.Contains(e.mousePosition))
                    {
                        GUIUtility.hotControl = id;
                        Dragging = true;
                        s_dragControl = id;
                        s_dragStartScreenX = GUIUtility.GUIToScreenPoint(e.mousePosition).x;
                        s_dragStartScale = scope.scale;
                        s_lastDragTime = EditorApplication.timeSinceStartup;
                        e.Use();
                    }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id)
                    {
                        // 画面上の横移動量を基準幅で割って倍率に足す（開始時の倍率からの相対。位置の寄せ直しがあっても飛ばない）
                        float dx = GUIUtility.GUIToScreenPoint(e.mousePosition).x - s_dragStartScreenX;
                        float target = s_dragStartScale + dx / Mathf.Max(scope.baseWidth, 1f);
                        SetScale(overlay, scope.baseWidth, target);
                        s_lastDragTime = EditorApplication.timeSinceStartup;
                        e.Use();
                        SceneView.RepaintAll();
                    }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id)
                    {
                        GUIUtility.hotControl = 0;
                        Dragging = false;
                        s_dragControl = 0;
                        e.Use();
                    }
                    break;
                case EventType.Repaint:
                    DrawGripMark(scope, rect, GUIUtility.hotControl == id || rect.Contains(e.mousePosition));
                    break;
            }
            // 握ったまま離しが来なかった場合の保険: 生のイベントが離しなら終える
            if (Dragging && e.rawType == EventType.MouseUp) ForceEndDrag();
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.ResizeHorizontal);
        }

        /// <summary>
        /// つまみの見た目: 右端の中央に短い角丸の札と、左向き・右向きの三角を横に並べて描く（ホバーとドラッグ中は明るく）。
        /// 全高の細い棒だと隣のスクロールバーと見分けにくいので、短くして形で左右に動かせることを示す。
        /// つかめる範囲は rect（右端の上から下まで）のままで、見た目だけを中央に置く
        /// </summary>
        private static void DrawGripMark(in Scope scope, Rect hit, bool active)
        {
            float height = Mathf.Min(GripMarkHeight, hit.height - 6f);
            if (height <= 0f) return;
            var mark = new Rect(scope.baseWidth + GripGap, hit.y + (hit.height - height) * 0.5f, GripWidth, height);
            GUI.DrawTexture(mark, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f,
                new Color(1f, 1f, 1f, active ? 0.28f : 0.14f), 0f, 3f);

            float arrowsHeight = Mathf.Min(ArrowsBaseHeight, height - 8f);
            if (arrowsHeight < 8f) return;
            var arrows = new Rect(mark.x, mark.center.y - arrowsHeight * 0.5f, GripWidth, arrowsHeight);
            GUI.DrawTexture(arrows, ArrowsTexture, ScaleMode.ScaleToFit, true, 0f,
                new Color(1f, 1f, 1f, active ? 0.95f : 0.65f), 0f, 0f);
        }

        /// <summary>つまみの三角（左向きと右向きを横に並べる）を描いた画像の、基準倍率での高さ</summary>
        private const float ArrowsBaseHeight = 10f;
        private static Texture2D s_arrowsTexture;

        /// <summary>
        /// つまみの三角の画像（白、ふちは縁取りなしで半透明にぼかす）。基準の 8 倍の解像度で作り、拡大しても段差が出ないようにする。
        /// 1px の矩形を並べて塗る方式は、GUI.matrix で拡大すると段差がそのまま見えて汚い
        /// </summary>
        private static Texture2D ArrowsTexture
        {
            get
            {
                if (s_arrowsTexture != null) return s_arrowsTexture;
                const int k = 8;
                int w = (int)GripWidth * k, h = (int)ArrowsBaseHeight * k;
                // 三角の大きさ（基準 px）: 幅 5・高さ 8、左右の間に 1。左は左向き、右は右向き
                float triW = 5f * k, triH = 8f * k, gap = 1f * k;
                float leftX = (w - triW * 2f - gap) * 0.5f;
                float rightX = leftX + triW + gap;
                float cy = h * 0.5f;
                var pixels = new Color32[w * h];
                const int sub = 4;
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int hits = 0;
                        for (int sy = 0; sy < sub; sy++)
                        {
                            for (int sx = 0; sx < sub; sx++)
                            {
                                float px = x + (sx + 0.5f) / sub;
                                float dy = y + (sy + 0.5f) / sub - cy;
                                // 左向き: 底辺は右（leftX + triW）。右向き: 底辺は左（rightX）
                                if (InTriangle(leftX + triW - px, dy) || InTriangle(px - rightX, dy)) hits++;
                            }
                        }
                        pixels[y * w + x] = new Color32(255, 255, 255, (byte)(255 * hits / (sub * sub)));
                    }
                }
                s_arrowsTexture = new Texture2D(w, h, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                };
                s_arrowsTexture.SetPixels32(pixels);
                s_arrowsTexture.Apply();
                return s_arrowsTexture;

                // fromBase: 底辺からの距離（0 = 底辺、triW = 先端）。dy: 三角の中心の高さからのずれ
                bool InTriangle(float fromBase, float dy) => fromBase >= 0f && fromBase <= triW && Mathf.Abs(dy) <= (1f - fromBase / triW) * triH * 0.5f;
            }
        }
    }
}
