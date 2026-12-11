using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.Localization;
using Nekoare.ClickRecolor.Editor.Preset;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 自分のプリセットを作る・直す窓。色を選び、固定した色からおすすめを出し、保存する。
    /// PopupWindowContent にしない: 色を選ぶ窓を開くと入力の先が移り、ポップアップはそこで閉じてしまう
    /// </summary>
    internal sealed class PresetMakerWindow : EditorWindow
    {
        private const int MinColors = 2;
        private const int NewColors = 4;
        private const int PerRow = 8;
        private const float SwatchWidth = 40f;
        private const float SwatchHeight = 26f;
        private const float Gap = 4f;
        private const float LockHeight = 16f;
        private const float SuggestionHeight = 18f;
        private const float NameWidth = 90f;
        private const float PickWidth = 22f;
        private const float PickHeight = 18f;
        /// <summary>ドラッグを始めるまでに動かす距離。押しただけで少し動いたのをドラッグにしない</summary>
        private const float DragThreshold = 4f;
        private const string DragKey = "Tocolo.PresetMakerColor";
        private const float MinHeight = 540f;
        private const float ImageMaxHeight = 200f;
        /// <summary>画像を入れたときに増やす窓の高さ（プレビューと案内の分）</summary>
        private const float ImagePreviewHeight = 220f;
        private const int ImagePickId = 20000;

        // 再コンパイルで消えないように保存する（作りかけの色が消えると困る）
        [SerializeField] private List<Color> _colors = new List<Color>();
        [SerializeField] private List<bool> _locked = new List<bool>();
        [SerializeField] private string _setId;

        // おすすめは、出したときの色と鍵に対する物。色・鍵・数を変えたら捨てる（古い候補を押すと鍵の色が古い色で上書きされる）
        private List<PresetSuggestion> _suggestions;
        private bool _searched;
        private Vector2 _scroll;
        // 最近使った色・お気に入りを押した所。離したときに同じ所なら足し、動かしたら色のドラッグを始める
        private int _pickDownId = -1;
        private Vector2 _pickDownPosition;

        [SerializeField] private Texture2D _image;
        // 読んだ画素は、テクスチャが変わったときだけ読み直す（毎回 GPU から読み戻すと重い）
        [System.NonSerialized] private Color[] _imagePixels;
        [System.NonSerialized] private int _imageWidth;
        [System.NonSerialized] private int _imageHeight;
        [System.NonSerialized] private Texture2D _imageRead;
        // スポイトで押した所の色（離したときに足す・ドラッグで運ぶ）
        private Color _imageDownColor;

        /// <summary>
        /// 新しく作る。今選んでいるプリセットの色から 4 色で始め、今の編集の色が取れればそれを先頭に固定して入れる
        /// （手本が 4 色なので、5 色以上で始めるとおすすめで埋まらない色が残る）
        /// </summary>
        internal static void OpenNew()
        {
            var colors = ColorSetSelection.Resolve(ColorSetSelection.SelectedId, UserColorSetsStore.Get()).colors.ToList();
            var locked = colors.Select(_ => false).ToList();
            if (TryEditingColor(out var editing))
            {
                colors.Insert(0, editing);
                locked.Insert(0, true);
            }
            if (colors.Count > NewColors)
            {
                colors.RemoveRange(NewColors, colors.Count - NewColors);
                locked.RemoveRange(NewColors, locked.Count - NewColors);
            }
            Open(null, colors, locked);
        }

        /// <summary>自分のセットを直す。保存しても id は変わらない</summary>
        internal static void OpenEdit(string setId)
        {
            var set = UserColorSetsStore.Get().Find(setId);
            if (set == null || set.kind != ColorSetKind.User) return;
            Open(setId, set.colors.ToList(), set.colors.Select(_ => false).ToList());
        }

        private static void Open(string setId, List<Color> colors, List<bool> locked)
        {
            var window = CreateInstance<PresetMakerWindow>();
            window._setId = setId;
            window._colors = colors;
            window._locked = locked;
            window.titleContent = new GUIContent(Locales.Tr("ColorSet:Maker:Title"));
            window.minSize = new Vector2(PerRow * (SwatchWidth + Gap) + 24f, MinHeight);
            window.ShowUtility();
        }

        private static bool TryEditingColor(out Color color)
        {
            color = default;
            if (!ToolPanelOverlay.ResolveEditingColor(out _, out var edit, out var target).CanApply) return false;
            var c = ToolPanelOverlay.EditingColor(edit, target);
            color = new Color(c.r, c.g, c.b, 1f);
            return true;
        }

        /// <summary>
        /// 押された操作は覚えておき、描き終えてから実行する。描いている途中で色・鍵・候補を変えると、
        /// レイアウトのときと描くときでコントロールの数が食い違い、IMGUI が描画の途中で失敗する
        /// </summary>
        private void OnGUI()
        {
            if (_locked.Count != _colors.Count) SyncLocks();

            EditorGUILayout.Space(6f);
            var colors = new List<Color>(_colors);
            var locked = new List<bool>(_locked);
            DrawColors(colors, locked, out bool add, out bool remove, out int dropIndex, out Color dropColor);
            EditorGUILayout.Space(6f);
            var append = DrawPickRows(colors);
            EditorGUILayout.Space(6f);
            var image = DrawImageSection(colors, locked, out bool autoPick);
            append = append ?? image.picked;
            EditorGUILayout.Space(6f);
            bool suggest = DrawSuggestButton();
            var picked = DrawSuggestions();
            GUILayout.FlexibleSpace();
            var save = DrawSaveButtons();
            EditorGUILayout.Space(6f);

            bool changed = !colors.SequenceEqual(_colors) || !locked.SequenceEqual(_locked) || add || remove || picked != null || append.HasValue || dropIndex >= 0 || autoPick;
            _colors = colors;
            _locked = locked;
            if (add) AddColor();
            if (remove)
            {
                _colors.RemoveAt(_colors.Count - 1);
                _locked.RemoveAt(_locked.Count - 1);
            }
            if (picked != null) Take(picked);
            if (append.HasValue) PresetMakerColors.Append(_colors, _locked, append.Value);
            if (dropIndex >= 0) PresetMakerColors.Replace(_colors, dropIndex, dropColor);
            if (autoPick) RunAutoPick();
            bool imageChanged = image.texture != _image;
            if (imageChanged)
            {
                _image = image.texture;
                FitHeight();
            }
            if (changed) ClearSuggestions();
            if (Event.current.rawType == EventType.MouseUp) _pickDownId = -1;
            if (suggest) RunSuggest();
            if (save.HasValue) Save(save.Value);
            if (changed || suggest || save.HasValue || imageChanged) Repaint();
        }

        /// <summary>
        /// 「画像から」の欄。テクスチャ・押された所は返すだけにし、描き終えてから反映する（OnGUI の説明のとおり）。
        /// プレビューは今の _image で描く
        /// </summary>
        private (Texture2D texture, Color? picked) DrawImageSection(IReadOnlyList<Color> colors, IReadOnlyList<bool> locked, out bool autoPick)
        {
            autoPick = false;
            Color? picked = null;
            GUILayout.Label(Locales.Tr("ColorSet:Maker:Image"), EditorStyles.miniLabel);

            var texture = (Texture2D)EditorGUILayout.ObjectField(_image, typeof(Texture2D), false);
            EnsureImagePixels();
            bool anyUnlocked = locked.Any(l => !l);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(8f);
                using (new EditorGUI.DisabledScope(_imagePixels == null || !anyUnlocked))
                {
                    var tip = anyUnlocked ? Locales.Tr("ColorSet:Maker:ImageAutoTooltip") : Locales.Tr("ColorSet:Maker:ImageAllLocked");
                    autoPick = GUILayout.Button(new GUIContent(Locales.Tr("ColorSet:Maker:ImageAuto"), tip), GUILayout.Width(160f));
                }
                GUILayout.FlexibleSpace();
            }
            if (_imagePixels == null)
            {
                GUILayout.Label(Locales.Tr("ColorSet:Maker:ImageEmpty"), EditorStyles.centeredGreyMiniLabel);
                return (texture, null);
            }
            GUILayout.Label(Locales.Tr("ColorSet:Maker:ImageHint"), EditorStyles.miniLabel);
            DrawImagePreview(colors, ref picked);
            return (texture, picked);
        }

        private void EnsureImagePixels()
        {
            if (_imageRead == _image && (_image == null || _imagePixels != null)) return;
            _imageRead = _image;
            _imagePixels = _image == null ? null : PresetMakerImage.Read(_image, PresetMakerImage.ReadMaxSize, out _imageWidth, out _imageHeight);
        }

        /// <summary>プレビューを押して離すと末尾に足し、動かすと色のドラッグを始める（最近使った色の行と同じ操作）</summary>
        private void DrawImagePreview(IReadOnlyList<Color> colors, ref Color? picked)
        {
            float available = position.width - 16f;
            float aspect = _image.height / (float)Mathf.Max(1, _image.width);
            float height = Mathf.Min(ImageMaxHeight, available * aspect);
            float width = height / Mathf.Max(0.0001f, aspect);
            var area = GUILayoutUtility.GetRect(position.width, height);
            var rect = new Rect(area.x + 8f, area.y, width, height);
            var e = Event.current;
            if (e.type == EventType.Repaint) GUI.DrawTexture(rect, _image, ScaleMode.StretchToFill);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Arrow);

            Color ColorUnder(Vector2 mouse) => PresetMakerImage.ColorAt(_imagePixels, _imageWidth, _imageHeight,
                new Vector2((mouse.x - rect.x) / rect.width, 1f - (mouse.y - rect.y) / rect.height));

            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            {
                _pickDownId = ImagePickId;
                _pickDownPosition = e.mousePosition;
                _imageDownColor = ColorUnder(e.mousePosition);
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && _pickDownId == ImagePickId && (e.mousePosition - _pickDownPosition).magnitude > DragThreshold)
            {
                _pickDownId = -1;
                StartColorDrag(_imageDownColor);
                e.Use();
            }
            else if (e.type == EventType.MouseUp && _pickDownId == ImagePickId && rect.Contains(e.mousePosition))
            {
                _pickDownId = -1;
                PickOrNotify(colors, _imageDownColor, ref picked);
                e.Use();
            }
        }

        /// <summary>固定していない枠を、画像の多い色で左から入れ替える。足りなければ知らせる</summary>
        private void RunAutoPick()
        {
            EnsureImagePixels();
            if (_imagePixels == null) return;
            int unlocked = _locked.Count(l => !l);
            var avoid = _colors.Where((_, i) => _locked[i]).ToList();
            var picks = PresetMakerImage.AutoColors(_imagePixels, unlocked, avoid);
            PresetMakerImage.FillUnlocked(_colors, _locked, picks);
            if (picks.Count == 0) ShowNotification(new GUIContent(Locales.Tr("ColorSet:Maker:ImageNone")));
            else if (picks.Count < unlocked) ShowNotification(new GUIContent(Locales.Tr("ColorSet:Maker:ImageFew", picks.Count)));
        }

        /// <summary>
        /// 画像を入れたときは、プレビューの分だけ窓を高くする。高くしないと保存のボタンが窓の外へ押し出される
        /// </summary>
        private void FitHeight()
        {
            float minHeight = MinHeight + (_image != null ? ImagePreviewHeight : 0f);
            minSize = new Vector2(minSize.x, minHeight);
            if (position.height < minHeight) position = new Rect(position.x, position.y, position.width, minHeight);
        }

        /// <summary>保存データの食い違い（鍵の数が色の数と違う）を直す。足りない分は固定しない</summary>
        private void SyncLocks()
        {
            while (_locked.Count < _colors.Count) _locked.Add(false);
            if (_locked.Count > _colors.Count) _locked.RemoveRange(_colors.Count, _locked.Count - _colors.Count);
        }

        private void DrawColors(List<Color> colors, List<bool> locked, out bool add, out bool remove, out int dropIndex, out Color dropColor)
        {
            dropIndex = -1;
            dropColor = default;
            int rows = Mathf.CeilToInt(colors.Count / (float)PerRow);
            var area = GUILayoutUtility.GetRect(position.width, rows * (SwatchHeight + LockHeight + Gap));
            for (int i = 0; i < colors.Count; i++)
            {
                float x = area.x + 8f + (i % PerRow) * (SwatchWidth + Gap);
                float y = area.y + (i / PerRow) * (SwatchHeight + LockHeight + Gap);
                var swatchRect = new Rect(x, y, SwatchWidth, SwatchHeight);
                // 色の欄より先に見る（欄に渡すと、欄が受け取らない色のドラッグは捨てられる）
                if (TryTakeDroppedColor(swatchRect, out var dropped))
                {
                    dropIndex = i;
                    dropColor = dropped;
                }
                var next = EditorGUI.ColorField(swatchRect, GUIContent.none, colors[i], true, false, false);
                if (next != colors[i]) colors[i] = new Color(next.r, next.g, next.b, 1f);
                var lockRect = new Rect(x + (SwatchWidth - 14f) / 2f, y + SwatchHeight + 1f, 14f, LockHeight - 2f);
                locked[i] = GUI.Toggle(lockRect, locked[i], new GUIContent(string.Empty, Locales.Tr("ColorSet:Maker:Lock")), "IN LockButton");
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(8f);
                using (new EditorGUI.DisabledScope(colors.Count >= UserColorSets.MaxColors))
                {
                    add = GUILayout.Button("+", EditorStyles.miniButtonLeft, GUILayout.Width(28f));
                }
                using (new EditorGUI.DisabledScope(colors.Count <= MinColors))
                {
                    remove = GUILayout.Button("-", EditorStyles.miniButtonRight, GUILayout.Width(28f));
                }
                GUILayout.FlexibleSpace();
            }
        }

        /// <summary>最近使った色・お気に入りから運んできた色が、この枠の上で離されたら true</summary>
        private static bool TryTakeDroppedColor(Rect rect, out Color color)
        {
            color = default;
            var e = Event.current;
            if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !rect.Contains(e.mousePosition)) return false;
            if (!(DragAndDrop.GetGenericData(DragKey) is Color carried)) return false;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            bool performed = e.type == EventType.DragPerform;
            if (performed)
            {
                DragAndDrop.AcceptDrag();
                color = carried;
            }
            e.Use();
            return performed;
        }

        /// <summary>
        /// 最近使った色とお気に入りの行。押した色を返す（足すのは描き終えてから）。
        /// 足せない色（同じ色がもうある・数が上限）も押せる見た目のまま残す: 枠へのドラッグで置き換える元としては使えるため。押したときに理由を出す
        /// </summary>
        private Color? DrawPickRows(IReadOnlyList<Color> colors)
        {
            Color? clicked = null;
            GUILayout.Label(Locales.Tr("Scene:Color:Recent"), EditorStyles.miniLabel);
            DrawPickRow(RecentColors.Get(), colors, 0, "Scene:ColorBar:Empty", ref clicked);
            GUILayout.Label(Locales.Tr("Scene:ColorBar:Favorites"), EditorStyles.miniLabel);
            // 番号の幅を分けておく（最近使った色とお気に入りの同じ番目を、押した所として取り違えない）
            DrawPickRow(UserColorSetsStore.Get().Favorites.colors, colors, 10000, "Scene:ColorBar:FavoritesEmpty", ref clicked);
            return clicked;
        }

        private void DrawPickRow(IReadOnlyList<Color> source, IReadOnlyList<Color> colors, int idBase, string emptyKey, ref Color? clicked)
        {
            if (source.Count == 0)
            {
                GUILayout.Label(Locales.Tr(emptyKey), EditorStyles.centeredGreyMiniLabel);
                return;
            }
            int perRow = Mathf.Max(1, Mathf.FloorToInt((position.width - 16f) / (PickWidth + Gap)));
            int rows = Mathf.CeilToInt(source.Count / (float)perRow);
            var area = GUILayoutUtility.GetRect(position.width, rows * (PickHeight + Gap));
            var e = Event.current;
            for (int i = 0; i < source.Count; i++)
            {
                var color = source[i];
                var rect = new Rect(area.x + 8f + (i % perRow) * (PickWidth + Gap), area.y + (i / perRow) * (PickHeight + Gap), PickWidth, PickHeight);
                int id = idBase + i;
                if (e.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(rect, new Color(0f, 0f, 0f, 0.6f));
                    EditorGUI.DrawRect(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, rect.height - 2f), new Color(color.r, color.g, color.b, 1f));
                }
                GUI.Label(rect, new GUIContent(string.Empty, Locales.Tr("ColorSet:Maker:PickTooltip", AvatarColors.Hex(color))));
                if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
                {
                    _pickDownId = id;
                    _pickDownPosition = e.mousePosition;
                    e.Use();
                }
                else if (e.type == EventType.MouseDrag && _pickDownId == id && (e.mousePosition - _pickDownPosition).magnitude > DragThreshold)
                {
                    _pickDownId = -1;
                    StartColorDrag(color);
                    e.Use();
                }
                else if (e.type == EventType.MouseUp && _pickDownId == id && rect.Contains(e.mousePosition))
                {
                    _pickDownId = -1;
                    PickOrNotify(colors, color, ref clicked);
                    e.Use();
                }
            }
        }

        private static void StartColorDrag(Color color)
        {
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = new Object[0];
            DragAndDrop.SetGenericData(DragKey, new Color(color.r, color.g, color.b, 1f));
            DragAndDrop.StartDrag("#" + AvatarColors.Hex(color));
        }

        /// <summary>足せる色なら clicked にする（足すのは描き終えてから）。足せなければ理由を出す</summary>
        private void PickOrNotify(IReadOnlyList<Color> colors, Color color, ref Color? clicked)
        {
            if (PresetMakerColors.CanAppend(colors, color)) clicked = color;
            else ShowNotification(new GUIContent(colors.Count >= UserColorSets.MaxColors
                ? Locales.Tr("ColorSet:Maker:PickFull", UserColorSets.MaxColors)
                : Locales.Tr("ColorSet:Maker:PickSame")));
        }

        /// <summary>
        /// 末尾に色を足す。今ある色と違う色にする（同じ色があると保存できない: Save が断る）
        /// </summary>
        private void AddColor()
        {
            var used = new HashSet<string>(_colors.Select(AvatarColors.Hex));
            Color color = Color.gray;
            for (int step = 0; step < 256 && used.Contains(AvatarColors.Hex(color)); step++)
                color = new Color32((byte)(128 + step), (byte)(128 + step), (byte)(128 + step), 255);
            _colors.Add(color);
            _locked.Add(false);
        }

        private bool DrawSuggestButton()
        {
            string blocked = !_locked.Any(l => l) ? Locales.Tr("ColorSet:Maker:SuggestNoLock")
                : _locked.All(l => l) ? Locales.Tr("ColorSet:Maker:SuggestAllLocked")
                : string.Empty;
            bool pressed;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Space(8f);
                using (new EditorGUI.DisabledScope(blocked.Length > 0))
                {
                    pressed = GUILayout.Button(new GUIContent(Locales.Tr("ColorSet:Maker:Suggest"), blocked), GUILayout.Width(160f));
                }
                // 押せる・押せないで項目の数を変えない（同じイベントの中で鍵が変わると、レイアウトと数が食い違う）
                GUILayout.Label(blocked, EditorStyles.wordWrappedMiniLabel);
            }
            return pressed;
        }

        private List<Color> DrawSuggestions()
        {
            if (!_searched) return null;
            if (_suggestions == null || _suggestions.Count == 0)
            {
                EditorGUILayout.LabelField(Locales.Tr("ColorSet:Maker:NoSuggestion"), EditorStyles.centeredGreyMiniLabel);
                return null;
            }
            List<Color> picked = null;
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var suggestion in _suggestions)
            {
                var row = GUILayoutUtility.GetRect(position.width - 24f, SuggestionHeight + Gap);
                GUI.Label(new Rect(row.x + 8f, row.y, NameWidth, SuggestionHeight), TemplateName(suggestion.templateId), EditorStyles.miniLabel);
                var band = new Rect(row.x + 8f + NameWidth, row.y, row.width - NameWidth - 16f, SuggestionHeight);
                if (ColorSetPickerPopup.DrawBand(band, suggestion.colors, false, widestFirst: false)) picked = suggestion.colors;
            }
            EditorGUILayout.EndScrollView();
            return picked;
        }

        /// <summary>候補の色を、鍵の無い場所にだけ入れる。数が違う候補（出したあとに数を変えた）は入れない</summary>
        private void Take(List<Color> picked)
        {
            if (picked.Count != _colors.Count) return;
            for (int i = 0; i < _colors.Count; i++)
                if (!_locked[i]) _colors[i] = picked[i];
        }

        private void ClearSuggestions()
        {
            _suggestions = null;
            _searched = false;
        }

        private static string TemplateName(string id) => id != null && id.StartsWith("builtin.") ? id.Substring("builtin.".Length) : id;

        private void RunSuggest()
        {
            var templates = BuiltinColorSets.All.Select(s => (s.id, s.colors)).ToList();
            _suggestions = PresetSuggest.Suggest(_colors, _locked, templates, CostumeLightness());
            _searched = true;
        }

        /// <summary>適用先の衣装の明るさ。バーの適用先が空なら、今選んでいるプリセットの編集の適用先。どちらも無ければ null（手本の順に並ぶ）</summary>
        private static List<float> CostumeLightness()
        {
            if (!ToolSession.TryGetActiveRoot(out var root)) return null;
            var component = root.GetComponent<ClickRecolor>();
            if (component == null) return null;
            var range = PresetRangeField.Alive(ToolSession.PresetTargets, root);
            if (range.Count == 0)
            {
                var preset = component.presetEdits?.FirstOrDefault(p => p != null && p.id == ToolSession.CurrentPresetId);
                if (preset?.targets != null) range = preset.targets.Where(t => t != null).ToList();
            }
            return range.Count > 0 ? PresetApply.CostumeLightness(component, range) : null;
        }

        /// <summary>保存のボタン。押されたら当てるかどうか、押されなければ null</summary>
        private bool? DrawSaveButtons()
        {
            // 当てる側（ColorBarOverlay.ApplyPreset）と同じ判定で押せるかを決める（違うと押しても黙って何も起きない）
            bool canApply = ToolSession.TryGetActiveRoot(out var root)
                && PresetRangeField.Block(root.GetComponent<ClickRecolor>(), PresetRangeField.Alive(ToolSession.PresetTargets, root), _colors.Count) == PresetApplyBlock.None;
            bool? result = null;
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button(Locales.Tr("ColorSet:Maker:Save"), GUILayout.Width(100f))) result = false;
                using (new EditorGUI.DisabledScope(!canApply))
                {
                    var content = new GUIContent(Locales.Tr("ColorSet:Maker:SaveApply"), canApply ? null : Locales.Tr("ColorSet:Maker:NoRange"));
                    if (GUILayout.Button(content, GUILayout.Width(140f))) result = true;
                }
                GUILayout.Space(8f);
            }
            return result;
        }

        private void Save(bool apply)
        {
            if (_colors.Select(AvatarColors.Hex).Distinct().Count() != _colors.Count)
            {
                ShowNotification(new GUIContent(Locales.Tr("ColorSet:Maker:Duplicate")));
                return;
            }
            string id = _setId;
            string failure = null;
            UserColorSetsStore.Update(sets =>
            {
                // 直しているセットが消されていたら、新しいセットとして残す（作った色を失わないように）
                if (id != null && sets.Find(id) != null)
                {
                    if (sets.ReplaceSet(id, _colors)) return true;
                    failure = Locales.Tr("ColorSet:Picker:SameExists");
                    return false;
                }
                var result = sets.AddSet(_colors, out id);
                if (result == UserColorSets.AddSetResult.Added) return true;
                failure = result == UserColorSets.AddSetResult.Full ? Locales.Tr("ColorSet:Picker:SetsFull") : Locales.Tr("ColorSet:Picker:SameExists");
                return false;
            });
            if (failure != null)
            {
                ShowNotification(new GUIContent(failure));
                return;
            }
            // 続けて直したときに新しいセットを作らず、同じセットを書き換える
            _setId = id;
            ColorSetSelection.SelectedId = id;
            if (apply) ColorBarOverlay.ApplyPreset(SceneView.lastActiveSceneView, rotate: false);
            SceneView.RepaintAll();
            ShowNotification(new GUIContent(Locales.Tr("ColorSet:Maker:Saved")));
        }
    }
}
