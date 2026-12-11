using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Localization;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.NDMF;
using Nekoare.ClickRecolor.Editor.Picking;
using Nekoare.ClickRecolor.Editor.Pipeline;
using Nekoare.ClickRecolor.Editor.UpdateCheck;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.Overlays;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>オーバーレイ（パネル・操作の案内）の表示と置き場所</summary>
    internal sealed partial class RecolorSceneTool
    {
        private static float PanelDefaultWidth => ToolPanelOverlay.PanelWidth;

        private static void SetOverlaysDisplayed(bool displayed)
        {
            foreach (SceneView view in SceneView.sceneViews)
            {
                if (view.TryGetOverlay(ToolPanelOverlay.Id, out Overlay panel))
                {
                    panel.displayed = displayed;
                    if (displayed) PlacePanelOnce(view, panel);
                }
                if (view.TryGetOverlay(HintOverlay.Id, out Overlay hint))
                {
                    // 案内はパネルの［操作］で閉じられる（閉じていればツールを始めても出さない。終了は Esc でできる）
                    hint.displayed = displayed && HintOverlay.IsOpen;
                    // 案内は初回限定ではなく、表示のたびに右下へ置く
                    if (hint.displayed) PlaceHintAtBottomRight(view, hint);
                }
                // 除外リスト・編集一覧はボタンで開くので、ツールの終了時に閉じるだけ（小窓「表示切替」は SyncDisplayed が開く）
                if (!displayed) PanelSideOverlay.CloseAll(view);
                if (!displayed && view.TryGetOverlay(BoxToggleOverlay.Id, out Overlay boxes)) boxes.displayed = false;
                if (!displayed && view.TryGetOverlay(SeparatePartOverlay.Id, out Overlay separate)) separate.displayed = false;
                // 色バーは開いているときだけ KeepColorBarAtBottom が出す
                if (!displayed && view.TryGetOverlay(ColorBarOverlay.Id, out Overlay colorBar)) colorBar.displayed = false;
                if (!displayed && view.TryGetOverlay(ColorBarImageOverlay.Id, out Overlay colorBarImage)) colorBarImage.displayed = false;
                // 更新のお知らせは出す物があるときだけ KeepNoticeAboveHint が開く
                if (!displayed && view.TryGetOverlay(UpdateNoticeOverlay.Id, out Overlay notice)) notice.displayed = false;
            }
        }

        /// <summary>案内オーバーレイの中身が未測定のときの推定の高さ（miniLabel 3 行＋余白＋対象行＋ボタン）</summary>
        private const float HintEstimatedContentHeight = 92f;
        /// <summary>オーバーレイの枠（見出しと余白）が中身に足す高さの概算</summary>
        private const float OverlayFrameHeight = 26f;

        /// <summary>SceneView ごとの、前回案内を置いたときの大きさと案内の高さ（リサイズ・中身の増減の検知用）</summary>
        private static readonly Dictionary<int, Vector3> s_hintPlacedKey = new Dictionary<int, Vector3>();

        /// <summary>案内オーバーレイの高さ（実測した中身＋枠）</summary>
        private static float HintHeight =>
            (HintOverlay.LastContentHeight > 0f ? HintOverlay.LastContentHeight : HintEstimatedContentHeight) + OverlayFrameHeight;

        private const string HintPosXKey = "ClickRecolor.HintPos.x";
        private const string HintPosYKey = "ClickRecolor.HintPos.y";
        /// <summary>見切れ防止・右下配置でこちらが最後に設定した案内の位置（ユーザーの移動と区別するため）</summary>
        private static Vector2? s_lastAppliedHintPos;

        /// <summary>
        /// 案内オーバーレイの位置合わせ（Layout ごと）。ユーザーが動かしていれば EditorPrefs に覚え（パネルと同じ。ユーザー要望 2026-09-26）、
        /// 覚えた位置があればそれを Scene に収まる範囲で使い、無ければ右下に置く。Scene の大きさや中身の高さが変わったら置き直す
        /// </summary>
        private static void KeepHintAtBottomRight(SceneView view)
        {
            int id = view.GetInstanceID();
            // 閉じている間は置いた記録を捨てる（［操作］で開き直したとき、その時点の Scene に合わせて置き直す）
            if (!HintOverlay.SyncDisplayed(view)) { s_hintPlacedKey.Remove(id); return; }
            if (!view.TryGetOverlay(HintOverlay.Id, out Overlay hint)) return;
            SaveHintPositionIfMoved(hint);
            var key = new Vector3(view.position.width, view.position.height, HintHeight);
            if (s_hintPlacedKey.TryGetValue(id, out var last) && last == key) return;
            PlaceHintAtBottomRight(view, hint);
        }

        /// <summary>ユーザーが案内を動かしたら位置を保存する（こちらが設定した位置のままなら何もしない）</summary>
        private static void SaveHintPositionIfMoved(Overlay hint)
        {
            if (!hint.floating) return;
            var pos = hint.floatingPosition;
            if (s_lastAppliedHintPos.HasValue && (pos - s_lastAppliedHintPos.Value).sqrMagnitude < 0.25f) return;
            if (!s_lastAppliedHintPos.HasValue) return; // まだこちらで置いていない（復元前）なら判定しない
            EditorPrefs.SetFloat(HintPosXKey, pos.x);
            EditorPrefs.SetFloat(HintPosYKey, pos.y);
            s_lastAppliedHintPos = pos;
        }

        /// <summary>
        /// 案内オーバーレイを浮動にして置く。覚えた位置があればそれを Scene に収まるよう詰めて使い、無ければ右下
        /// （中身の高さが変わっても下に見切れないよう、高さぶん上にずらす）
        /// </summary>
        private static void PlaceHintAtBottomRight(SceneView view, Overlay hint)
        {
            float height = HintHeight;
            s_hintPlacedKey[view.GetInstanceID()] = new Vector3(view.position.width, view.position.height, height);
            try
            {
                hint.Undock();
                float hintWidth = HintOverlay.LastContentWidth > 0f ? HintOverlay.LastContentWidth : HintOverlay.Width;
                float maxX = Mathf.Max(0f, view.position.width - hintWidth - 12f);
                float maxY = Mathf.Max(0f, view.position.height - height - 12f);
                Vector2 pos;
                if (EditorPrefs.HasKey(HintPosXKey))
                {
                    pos = new Vector2(
                        Mathf.Clamp(EditorPrefs.GetFloat(HintPosXKey), 0f, maxX),
                        Mathf.Clamp(EditorPrefs.GetFloat(HintPosYKey), ToolPanelOverlay.TopMargin, Mathf.Max(ToolPanelOverlay.TopMargin, maxY)));
                }
                else
                {
                    pos = new Vector2(maxX, maxY);
                }
                hint.floatingPosition = pos;
                s_lastAppliedHintPos = pos;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[Tocolo] 操作案内の位置を設定できませんでした: {e.Message}");
            }
        }

        private const string NoticePosXKey = "ClickRecolor.UpdateNoticePos.x";
        private const string NoticePosYKey = "ClickRecolor.UpdateNoticePos.y";
        /// <summary>「操作」の小窓との縦の間隔</summary>
        private const float NoticeGap = 6f;
        /// <summary>お知らせの中身が未測定のときの推定の高さ（説明 4 行＋ボタン 2 行）</summary>
        private const float NoticeEstimatedContentHeight = 110f;
        /// <summary>SceneView ごとの、前回お知らせを置いたときの Scene の大きさ・お知らせの高さ・「操作」の y（置き直しの検知用）</summary>
        private static readonly Dictionary<int, Vector4> s_noticePlacedKey = new Dictionary<int, Vector4>();
        /// <summary>
        /// SceneView ごとの、見切れ防止・既定位置でこちらが最後に設定したお知らせの位置（ユーザーの移動と区別するため）。
        /// 全 Scene で 1 つにすると、大きさの違う Scene を 2 つ開いたとき互いの位置を「動かされた」と取り違え、毎回保存し合う
        /// </summary>
        private static readonly Dictionary<int, Vector2> s_lastAppliedNoticePos = new Dictionary<int, Vector2>();

        private static float NoticeHeight =>
            (UpdateNoticeOverlay.LastContentHeight > 0f ? UpdateNoticeOverlay.LastContentHeight : NoticeEstimatedContentHeight) + OverlayFrameHeight;

        /// <summary>
        /// 更新のお知らせの出し入れと位置合わせ（Layout ごと）。「操作」の小窓と同じく、動かされたら覚え、
        /// Scene の大きさ・中身の高さ・「操作」の位置が変わったら置き直す
        /// </summary>
        private static void KeepNoticeAboveHint(SceneView view)
        {
            int id = view.GetInstanceID();
            // 隠れている間は置いた記録を捨てる（次に出たとき、その時点の Scene に合わせて置き直す）
            if (!UpdateNoticeOverlay.SyncDisplayed(view)) { s_noticePlacedKey.Remove(id); s_lastAppliedNoticePos.Remove(id); return; }
            if (!view.TryGetOverlay(UpdateNoticeOverlay.Id, out Overlay notice)) return;
            SaveNoticePositionIfMoved(id, notice);
            float hintTop = view.TryGetOverlay(HintOverlay.Id, out Overlay hint) && hint.displayed && hint.floating
                ? hint.floatingPosition.y
                : view.position.height;
            var key = new Vector4(view.position.width, view.position.height, NoticeHeight, hintTop);
            if (s_noticePlacedKey.TryGetValue(id, out var last) && last == key) return;
            s_noticePlacedKey[id] = key;
            PlaceNoticeAboveHint(view, notice, hintTop);
        }

        // その Scene でまだこちらが置いていない間（出した直後・レイアウトの復元直後）は判定しない。復元された位置を「動かされた」と保存してしまうため
        private static void SaveNoticePositionIfMoved(int viewId, Overlay notice)
        {
            if (!notice.floating || !s_lastAppliedNoticePos.TryGetValue(viewId, out var applied)) return;
            var pos = notice.floatingPosition;
            if ((pos - applied).sqrMagnitude < 0.25f) return;
            EditorPrefs.SetFloat(NoticePosXKey, pos.x);
            EditorPrefs.SetFloat(NoticePosYKey, pos.y);
            s_lastAppliedNoticePos[viewId] = pos;
        }

        /// <summary>
        /// 覚えた位置があれば Scene に収まるよう詰めて使い、無ければ右下の「操作」のすぐ上に置く。
        /// 下・右に見切れず、上はツールバーに重ならない範囲に収める
        /// </summary>
        private static void PlaceNoticeAboveHint(SceneView view, Overlay notice, float hintTop)
        {
            try
            {
                notice.Undock();
                float height = NoticeHeight;
                float width = OverlayScaler.ActualWidth(notice,
                    UpdateNoticeOverlay.LastContentWidth > 0f ? UpdateNoticeOverlay.LastContentWidth : UpdateNoticeOverlay.Width);
                float maxX = Mathf.Max(0f, view.position.width - width - 12f);
                float maxY = Mathf.Max(ToolPanelOverlay.TopMargin, view.position.height - height - 12f);
                var pos = EditorPrefs.HasKey(NoticePosXKey)
                    ? new Vector2(EditorPrefs.GetFloat(NoticePosXKey), EditorPrefs.GetFloat(NoticePosYKey))
                    : new Vector2(maxX, hintTop - height - NoticeGap);
                pos = new Vector2(Mathf.Clamp(pos.x, 0f, maxX), Mathf.Clamp(pos.y, ToolPanelOverlay.TopMargin, maxY));
                notice.floatingPosition = pos;
                s_lastAppliedNoticePos[view.GetInstanceID()] = pos;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[Tocolo] 更新のお知らせの位置を設定できませんでした: {e.Message}");
            }
        }

        private const string ColorBarPosXKey = "ClickRecolor.ColorBarPos.x";
        private const string ColorBarPosYKey = "ClickRecolor.ColorBarPos.y";
        /// <summary>Scene の端との間隔</summary>
        private const float ColorBarMargin = 12f;
        /// <summary>「操作」の小窓との縦の間隔</summary>
        private const float ColorBarHintGap = 6f;
        /// <summary>色バーの幅が未測定のときの推定の幅</summary>
        private const float ColorBarEstimatedWidth = 300f;

        /// <summary>Scene ビュー 1 枚ぶんの、色バーを最後に置いたときの記録</summary>
        internal struct ColorBarPlacement
        {
            /// <summary>この Scene でこちらが一度でも置いたか</summary>
            internal bool placed;
            /// <summary>こちらが最後に確かめた（置いた）位置</summary>
            internal Vector2 applied;
            internal Vector2 viewSize;
        }

        internal readonly struct ColorBarStep
        {
            /// <summary>今の位置を、ユーザーが動かした位置として覚える</summary>
            internal readonly bool save;
            /// <summary>target へ置き直す</summary>
            internal readonly bool place;
            internal readonly Vector2 target;

            internal ColorBarStep(bool save, bool place, Vector2 target)
            {
                this.save = save;
                this.place = place;
                this.target = target;
            }
        }

        /// <summary>SceneView ごとの記録（全 Scene で 1 つにすると、大きさの違う Scene が互いの位置を「動かされた」と取り違える）</summary>
        private static readonly Dictionary<int, ColorBarPlacement> s_colorBarPlacement = new Dictionary<int, ColorBarPlacement>();
        private static bool s_colorBarSavedLoaded;
        private static Vector2? s_colorBarSaved;

        /// <summary>ユーザーが色バーを置いた位置（PC 単位）。無ければ null。Layout のたびに読むので控えを持つ</summary>
        private static Vector2? ColorBarSavedPosition
        {
            get
            {
                if (!s_colorBarSavedLoaded)
                {
                    s_colorBarSavedLoaded = true;
                    s_colorBarSaved = EditorPrefs.HasKey(ColorBarPosXKey)
                        ? new Vector2(EditorPrefs.GetFloat(ColorBarPosXKey), EditorPrefs.GetFloat(ColorBarPosYKey))
                        : (Vector2?)null;
                }
                return s_colorBarSaved;
            }
        }

        /// <summary>
        /// 色バーの出し入れと位置合わせ（Layout ごと）。置く先を毎回求め、今の位置と違えば置き直す。
        /// Scene の大きさなどの鍵が変わったときだけ置き直す作りにしない: 置く先はバーの幅（色見本の数）でも変わり、
        /// 色が増えて「操作」の小窓に届いても置き直されない
        /// </summary>
        private static void KeepColorBarAtBottom(SceneView view)
        {
            int id = view.GetInstanceID();
            // 隠れている間は記録を捨てる（次に出たとき、その時点の Scene に合わせて置き直す）
            if (!ColorBarOverlay.SyncDisplayed(view))
            {
                s_colorBarPlacement.Remove(id);
                ColorBarImageOverlay.Sync(view, null);
                return;
            }
            if (!view.TryGetOverlay(ColorBarOverlay.Id, out Overlay overlay) || !(overlay is ColorBarOverlay bar)) return;

            s_colorBarPlacement.TryGetValue(id, out var state);
            // ドッキングされていたら、置いていないものとして浮動に戻す
            if (!bar.floating) state.placed = false;
            var viewSize = new Vector2(view.position.width, view.position.height);
            float width = OverlayScaler.ActualWidth(bar, bar.LastContentWidth > 0f ? bar.LastContentWidth : ColorBarEstimatedWidth);
            float height = (bar.LastContentHeight > 0f ? bar.LastContentHeight : ColorBarOverlay.EstimatedHeight) + OverlayFrameHeight;
            Rect? hintRect = null;
            if (view.TryGetOverlay(HintOverlay.Id, out Overlay hint) && hint.displayed && hint.floating)
            {
                float hintWidth = HintOverlay.LastContentWidth > 0f ? HintOverlay.LastContentWidth : HintOverlay.Width;
                hintRect = new Rect(hint.floatingPosition.x, hint.floatingPosition.y, hintWidth, HintHeight);
            }
            Vector2? kept = OverlayScaler.TryGetKeptInsidePosition(bar, out var keptPos) ? keptPos : (Vector2?)null;
            var current = bar.floating ? bar.floatingPosition : Vector2.zero;

            var step = StepColorBar(state, current, kept, viewSize, new Vector2(width, height), hintRect, ColorBarSavedPosition);
            if (step.save)
            {
                EditorPrefs.SetFloat(ColorBarPosXKey, current.x);
                EditorPrefs.SetFloat(ColorBarPosYKey, current.y);
                s_colorBarSaved = current;
                s_colorBarSavedLoaded = true;
            }
            if (step.place)
            {
                try
                {
                    bar.Undock();
                    bar.floatingPosition = step.target;
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning($"[Tocolo] 色バーの位置を設定できませんでした: {e.Message}");
                }
            }
            var placedAt = step.place ? step.target : current;
            s_colorBarPlacement[id] = new ColorBarPlacement { placed = true, applied = placedAt, viewSize = viewSize };
            ColorBarImageOverlay.Sync(view, new Rect(placedAt, new Vector2(width, height)));
        }

        /// <summary>
        /// 色バーを覚えるか・置き直すかを決める（barSize は枠込み、saved はユーザーが置いた位置）。
        /// 今の位置がこちらの最後に置いた位置と違っても、次の場合は「ユーザーが動かした」としない:
        /// まだこの Scene で置いていない（復元された位置）、Scene の大きさが変わった直後（Unity が端からの距離で位置を持ち直す）、
        /// 拡大縮小の部品がはみ出しを寄せた位置（keptInside）
        /// </summary>
        internal static ColorBarStep StepColorBar(
            ColorBarPlacement state, Vector2 current, Vector2? keptInside, Vector2 viewSize, Vector2 barSize, Rect? hint, Vector2? saved)
        {
            bool moved = state.placed && !SamePosition(current, state.applied);
            bool byUser = moved && state.viewSize == viewSize && !(keptInside.HasValue && SamePosition(current, keptInside.Value));
            if (byUser) saved = current;

            var target = saved ?? DefaultColorBarPosition(viewSize, barSize, hint);
            float maxX = Mathf.Max(0f, viewSize.x - barSize.x - ColorBarMargin);
            float maxY = Mathf.Max(ToolPanelOverlay.TopMargin, viewSize.y - barSize.y - ColorBarMargin);
            target = new Vector2(Mathf.Clamp(target.x, 0f, maxX), Mathf.Clamp(target.y, ToolPanelOverlay.TopMargin, maxY));
            return new ColorBarStep(byUser, !state.placed || !SamePosition(current, target), target);
        }

        private static bool SamePosition(Vector2 a, Vector2 b) => (a - b).sqrMagnitude < 0.25f;

        /// <summary>
        /// 覚えた位置が無いときの色バーの置き場所（barSize は枠込み）。Scene の左下。「操作」の小窓と重なるときは、そのすぐ上。
        /// 色パネルとの重なりは避けない: パネルは Scene の上から下まであり、避ける先が無い
        /// </summary>
        internal static Vector2 DefaultColorBarPosition(Vector2 viewSize, Vector2 barSize, Rect? hint)
        {
            float x = ColorBarMargin;
            float y = viewSize.y - barSize.y - ColorBarMargin;
            if (hint.HasValue && new Rect(x, y, barSize.x, barSize.y).Overlaps(hint.Value)) y = hint.Value.y - barSize.y - ColorBarHintGap;
            return new Vector2(x, Mathf.Max(ToolPanelOverlay.TopMargin, y));
        }

        /// <summary>
        /// 初めて表示するときだけ、パネルを浮動にして Scene の右上に置く（ユーザー要望）。
        /// 以後はユーザーが動かした位置を Unity が保存するので上書きしない（EditorPrefs で「置いた」ことを覚える）。
        /// [Overlay] 属性には既定のドック位置を指定する引数が無い（2022.3）ため座標で置く
        /// </summary>
        private static void PlacePanelOnce(SceneView view, Overlay panel)
        {
            // Unity は浮動オーバーレイの位置を再起動後に保持しないことがある（実機で左上に戻る）ので、
            // 位置は EditorPrefs に自前で保存し、表示のたびに復元する。保存が無ければ右上に置く
            try
            {
                panel.Undock();
                if (EditorPrefs.HasKey(PanelPosXKey))
                {
                    panel.floatingPosition = new Vector2(EditorPrefs.GetFloat(PanelPosXKey), EditorPrefs.GetFloat(PanelPosYKey));
                }
                else
                {
                    float x = Mathf.Max(0f, view.position.width - PanelDefaultWidth - 12f);
                    panel.floatingPosition = new Vector2(x, ToolPanelOverlay.TopMargin);
                }
                s_lastSavedPanelPos = panel.floatingPosition;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[Tocolo] パネルの初期位置を設定できませんでした: {e.Message}");
            }
        }

        private const string PanelPosXKey = "ClickRecolor.PanelPos.x";
        private const string PanelPosYKey = "ClickRecolor.PanelPos.y";
        /// <summary>ユーザーが置いた位置（保存値）。見切れ防止でずらした位置はここに入れない</summary>
        private static Vector2 s_lastSavedPanelPos;
        /// <summary>見切れ防止で最後にこちらから設定した位置（ユーザーの移動と区別するため）</summary>
        private static Vector2? s_lastAppliedPanelPos;

        /// <summary>ユーザーがパネルを動かしたら位置を保存する（Layout イベントごとに差分を見る）。見切れ防止でこちらが動かした分は保存しない</summary>
        private static void SavePanelPositionIfMoved(SceneView view)
        {
            if (!view.TryGetOverlay(ToolPanelOverlay.Id, out Overlay panel) || !panel.displayed || !panel.floating) return;
            var pos = panel.floatingPosition;
            if (s_lastAppliedPanelPos.HasValue && (pos - s_lastAppliedPanelPos.Value).sqrMagnitude < 0.25f) return;
            if ((pos - s_lastSavedPanelPos).sqrMagnitude < 0.25f) return;
            s_lastSavedPanelPos = pos;
            s_lastAppliedPanelPos = null;
            EditorPrefs.SetFloat(PanelPosXKey, pos.x);
            EditorPrefs.SetFloat(PanelPosYKey, pos.y);
        }

        /// <summary>
        /// パネルが Scene の下に見切れないよう、中身の高さ（グラデーション ON 等で伸びる）に応じて上へずらす。
        /// 収まるようになったらユーザーが置いた位置（保存値）へ戻す（ユーザー報告 2026-09-25）
        /// </summary>
        private static void KeepPanelInView(SceneView view)
        {
            if (!view.TryGetOverlay(ToolPanelOverlay.Id, out Overlay panel) || !panel.displayed || !panel.floating) return;
            if (ToolPanelOverlay.LastContentHeight <= 0f) return;
            float height = ToolPanelOverlay.LastContentHeight + OverlayFrameHeight;
            var desired = s_lastSavedPanelPos;
            float maxY = view.position.height - height - 12f;
            // 上端のツールバーには重ねない（TopMargin より上へは寄せない）
            var clamped = new Vector2(desired.x, Mathf.Max(ToolPanelOverlay.TopMargin, Mathf.Min(desired.y, maxY)));
            var pos = panel.floatingPosition;
            if ((pos - clamped).sqrMagnitude < 0.25f) return;
            try
            {
                panel.floatingPosition = clamped;
                // 保存値と同じ位置に戻したときは「こちらが動かした」扱いを解く
                s_lastAppliedPanelPos = (clamped - desired).sqrMagnitude < 0.25f ? (Vector2?)null : clamped;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[Tocolo] パネルの位置を調整できませんでした: {e.Message}");
            }
        }
    }
}
