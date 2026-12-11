using Nekoare.ClickRecolor.Editor.Localization;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 色バーの［画像から色をとる］で出す小窓。Project のテクスチャを入れて画像を押すと、その所の色を今の編集に入れる（色バーの色見本と同じ）。
    /// 位置は色バーの上に左端をそろえて毎回置き直し、大きさは色バーの倍率に追従する
    /// </summary>
    [Overlay(typeof(SceneView), Id, "Tocolo: 画像")]
    internal sealed class ColorBarImageOverlay : IMGUIOverlay
    {
        internal const string Id = "ClickRecolor/ColorBarImage";
        internal const float Width = 260f;
        /// <summary>色バーとの縦の間隔</summary>
        internal const float Gap = 2f;
        private const float EstimatedHeight = 80f;
        private const float ImageMaxHeight = 200f;
        private const string OpenKey = "ClickRecolor.ColorBarImageOpen";
        private const string ImageKey = "ClickRecolor.ColorBarImageGuid";

        /// <summary>直近の Repaint で測った中身の幅・高さ（倍率込み、px）。0 なら未測定</summary>
        internal float LastContentWidth;
        internal float LastContentHeight;

        private static float s_naturalHeight;
        private static bool? s_open;
        private static Texture2D s_image;
        private static bool s_imageLoaded;
        // 読み取った画素の控え。描くたびに読むと重い（GPU から読み戻す）ので、テクスチャが変わったときだけ読み直す
        private static Texture2D s_read;
        private static Color[] s_pixels;
        private static int s_width;
        private static int s_height;
        // Layout のときに取る控え（同じ描画の途中で押せる・押せないが変わると、部品の数が Layout と食い違う）
        private static ColorBarDestination s_destination;

        /// <summary>小窓を出しているか（PC 単位で覚える。既定は出さない）</summary>
        internal static bool IsOpen
        {
            get
            {
                if (!s_open.HasValue) s_open = EditorPrefs.GetBool(OpenKey, false);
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

        /// <summary>入れている画像（PC 単位で覚える。プロジェクトごとに中身が違うので、資産の GUID で持つ）</summary>
        private static Texture2D Image
        {
            get
            {
                if (!s_imageLoaded)
                {
                    s_imageLoaded = true;
                    string path = AssetDatabase.GUIDToAssetPath(EditorPrefs.GetString(ImageKey, string.Empty));
                    s_image = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                }
                return s_image;
            }
            set
            {
                s_image = value;
                s_imageLoaded = true;
                string path = value != null ? AssetDatabase.GetAssetPath(value) : null;
                EditorPrefs.SetString(ImageKey, string.IsNullOrEmpty(path) ? string.Empty : AssetDatabase.AssetPathToGUID(path));
            }
        }

        /// <summary>保存レイアウトの復元より後にツールの状態へ合わせる（出すのは色バーの位置合わせが行う）</summary>
        public override void OnCreated()
        {
            EditorApplication.delayCall += () =>
            {
                if (!RecolorSceneTool.IsActive) displayed = false;
                OverlayScaler.ClearUnitySizeOverride(this);
                OverlayTitle.Bind(this, "Scene:Overlay:ColorBarImage");
            };
        }

        /// <summary>
        /// 色バーの位置合わせのあとに呼ぶ。bar は色バーの Scene ビューの中での位置と大きさ（枠込み）。色バーが出ていなければ null。
        /// 開いていれば色バーの上に置き、そうでなければ隠す
        /// </summary>
        internal static void Sync(SceneView view, Rect? bar)
        {
            if (view == null || !view.TryGetOverlay(Id, out Overlay overlay)) return;
            bool want = bar.HasValue && IsOpen;
            if (overlay.displayed != want) overlay.displayed = want;
            if (!want) return;
            try
            {
                var self = overlay as ColorBarImageOverlay;
                float width = OverlayScaler.ActualWidth(overlay, self != null && self.LastContentWidth > 0f ? self.LastContentWidth : Width);
                float height = (self != null && self.LastContentHeight > 0f ? self.LastContentHeight : EstimatedHeight) + PanelSideOverlay.FrameHeight;
                var target = PositionAbove(bar.Value, new Vector2(width, height), new Vector2(view.position.width, view.position.height));
                overlay.Undock();
                if ((overlay.floatingPosition - target).sqrMagnitude > 0.25f) overlay.floatingPosition = target;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[Tocolo] 小窓（{overlay.displayName}）の位置を設定できませんでした: {e.Message}");
            }
        }

        /// <summary>
        /// 小窓（大きさ panel）を置く位置。色バーの上に左端をそろえる。上に入らなければ色バーの下、横は Scene の中に収める
        /// </summary>
        internal static Vector2 PositionAbove(Rect bar, Vector2 panel, Vector2 view)
        {
            float x = Mathf.Clamp(bar.x, 0f, Mathf.Max(0f, view.x - panel.x));
            float y = bar.y - panel.y - Gap;
            if (y < 0f) y = bar.yMax + Gap;
            return new Vector2(x, y);
        }

        public override void OnGUI()
        {
            ToolSession.DropPickToolsOnEscape(Event.current);
            if (Event.current.type == EventType.Layout) s_destination = ToolPanelOverlay.ResolveEditingColor(out _, out _, out _);
            var scope = OverlayScaler.Begin(this, Width, s_naturalHeight > 0f ? s_naturalHeight : EstimatedHeight, ColorBarOverlay.Id);
            var rect = EditorGUILayout.BeginVertical(GUILayout.Width(Width));
            if (Event.current.type == EventType.Repaint && rect.height > 0f)
            {
                if (Mathf.Abs(rect.height - s_naturalHeight) > 0.5f) containerWindow?.Repaint();
                s_naturalHeight = rect.height;
                LastContentHeight = rect.height * scope.scale;
                LastContentWidth = scope.outer.width;
            }
            try
            {
                var texture = (Texture2D)EditorGUILayout.ObjectField(Image, typeof(Texture2D), false);
                if (texture != Image) Image = texture;
                EnsurePixels();
                if (s_pixels == null)
                {
                    GUILayout.Label(Locales.Tr("Scene:ColorBar:ImageEmpty"), EditorStyles.centeredGreyMiniLabel);
                    return;
                }
                string reason = ColorBarOverlay.ReasonFor(s_destination);
                GUILayout.Label(reason ?? Locales.Tr("Scene:ColorBar:ImageHint"), EditorStyles.wordWrappedMiniLabel);
                DrawImage(reason == null);
            }
            finally
            {
                EditorGUILayout.EndVertical();
                OverlayScaler.End(this, scope);
            }
        }

        private static void EnsurePixels()
        {
            var image = Image;
            if (s_read == image && (image == null || s_pixels != null)) return;
            s_read = image;
            s_pixels = image == null ? null : PresetMakerImage.Read(image, PresetMakerImage.ReadMaxSize, out s_width, out s_height);
        }

        /// <summary>画像を描き、押されたらその所の色を今の編集に入れる。入れられないときは押しても何もしない</summary>
        private static void DrawImage(bool canApply)
        {
            var image = Image;
            float available = Width - 8f;
            float aspect = image.height / (float)Mathf.Max(1, image.width);
            float height = Mathf.Min(ImageMaxHeight, available * aspect);
            float width = height / Mathf.Max(0.0001f, aspect);
            var area = GUILayoutUtility.GetRect(Width, height, GUILayout.Width(Width), GUILayout.Height(height));
            var rect = new Rect(area.x + (area.width - width) * 0.5f, area.y, width, height);
            var e = Event.current;
            if (e.type == EventType.Repaint)
            {
                var saved = GUI.color;
                if (!canApply) GUI.color = new Color(saved.r, saved.g, saved.b, saved.a * 0.5f);
                GUI.DrawTexture(rect, image, ScaleMode.StretchToFill);
                GUI.color = saved;
            }
            // 左ボタンだけを見る（右ボタンで色が入ると、Scene の右クリックの操作と紛らわしい）
            if (!canApply || e.type != EventType.MouseDown || e.button != 0 || !rect.Contains(e.mousePosition)) return;
            var uv = new Vector2((e.mousePosition.x - rect.x) / rect.width, 1f - (e.mousePosition.y - rect.y) / rect.height);
            var color = PresetMakerImage.ColorAt(s_pixels, s_width, s_height, uv);
            e.Use();
            ColorBarOverlay.Apply(color);
        }
    }
}
