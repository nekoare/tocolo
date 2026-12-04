using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Pipeline;
using Nekoare.ClickRecolor.Editor.Split;
using UnityEditor;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 「このパーツだけ」が OFF の編集が、選んだパーツの外（同じ絵を使う別のパーツ）にも色を付けるか。小窓「このパーツだけ」を出すかに使う。
    /// 判定は分けるかどうかと同じ（SplitNeed）で、全 Renderer のメッシュをたどるので重い。小窓は毎 Layout で聞くので、編集ごとに覚えておき、
    /// 結果に効く値（種・モード・箱）が変わったときと、シーンの変化（ヒエラルキー・Undo・Tocolo 以外のオブジェクトやマテリアルの変更）の後に判定し直す。
    /// 時間ごとに判定し直さないのは、「箱の中」では判定が全 Renderer の BakeMesh になり、何もしていない間も引っかかるため。
    /// 箱のドラッグ中は判定し直さない（離したら判定し直す。ドラッグ中は統計なども省いて軽くしているのと同じ）
    /// </summary>
    internal static class SharedPartHint
    {
        private static readonly Dictionary<string, (int key, bool shared, int version)> s_results =
            new Dictionary<string, (int, bool, int)>();

        /// <summary>シーンが変わるたびに進める番号。覚えた判定はこの番号が同じ間だけ使う</summary>
        private static int s_version;

        [InitializeOnLoadMethod]
        private static void Subscribe()
        {
            EditorApplication.hierarchyChanged += Invalidate;
            Undo.undoRedoPerformed += Invalidate;
            ObjectChangeEvents.changesPublished += OnChangesPublished;
        }

        private static void Invalidate() => s_version++;

        /// <summary>Tocolo のコンポーネント自身の変更は鍵（KeyOf）で見分けるので数えない（スライダーを動かすたびに判定し直さない）</summary>
        private static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            for (int i = 0; i < stream.length; i++)
            {
                if (stream.GetEventType(i) == ObjectChangeKind.ChangeGameObjectOrComponentProperties)
                {
                    stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out var change);
                    if (EditorUtility.InstanceIDToObject(change.instanceId) is ClickRecolor) continue;
                }
                Invalidate();
                return;
            }
        }

        /// <summary>edit が「このパーツだけ」OFF で、ほかのパーツにも色が付くか（ON なら、または分けられない影響範囲なら false）</summary>
        internal static bool Shows(ClickRecolor component, RecolorEdit edit)
        {
            if (component == null || edit == null || edit.separatePart || !SplitSelection.CanSeparate(edit) || string.IsNullOrEmpty(edit.id)) return false;
            bool cached = s_results.TryGetValue(edit.id, out var last);
            if (cached && BoxDragState.Selection.IsFor(edit)) return last.shared;
            int key = KeyOf(component, edit);
            if (cached && last.key == key && last.version == s_version) return last.shared;

            bool shared = Compute(component, edit);
            s_results[edit.id] = (key, shared, s_version);
            return shared;
        }

        /// <summary>判定の結果に効く値だけの畳み込み（しきい値・ぼかしなどの範囲のスライダーでは判定し直さない）</summary>
        private static int KeyOf(ClickRecolor component, RecolorEdit edit)
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (edit.sourceTexture != null ? edit.sourceTexture.GetInstanceID() : 0);
                h = h * 31 + (int)edit.mode;
                h = h * 31 + (edit.seedRenderer != null ? edit.seedRenderer.GetInstanceID() : 0);
                h = h * 31 + edit.seedSubmesh;
                h = h * 31 + edit.seedTriangle;
                h = h * 31 + RecolorPipeline.HashExtraSeeds(edit);
                if (edit.mode == SelectionMode.Box)
                {
                    h = h * 31 + edit.boxPosition.GetHashCode();
                    h = h * 31 + edit.boxRotation.GetHashCode();
                    h = h * 31 + edit.boxSize.GetHashCode();
                }
                // 箱の中は除外リストの Renderer を外して調べる
                if (component.excludedRenderers != null)
                {
                    foreach (var renderer in component.excludedRenderers) h = h * 31 + (renderer != null ? renderer.GetInstanceID() : 0);
                }
                return h;
            }
        }

        private static bool Compute(ClickRecolor component, RecolorEdit edit)
        {
            var renderers = RecolorSceneTool.CollectPreviewRenderers(component.gameObject);
            // 箱の中は「箱の中」のマスクと同じく、除外リストの Renderer を外して調べる（RecolorPreview.PlanSplit と同じ）
            var boxRenderers = MaskContext.For(component, renderers)?.RenderersWithoutExcluded() ?? renderers;
            var parts = SplitSelection.CollectParts(edit, component.transform, boxRenderers);
            // 何も選べない（種のメッシュが読めない等）ときは、分けても変わらないので出さない
            if (parts.Count == 0) return false;
            return SplitNeed.IsNeeded(edit, parts, renderers);
        }

        /// <summary>覚えた判定を消す（RecolorPreview.ClearCaches から呼ぶ）</summary>
        internal static void Clear() => s_results.Clear();
    }
}
