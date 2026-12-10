using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Picking;
using Nekoare.ClickRecolor.Editor.Pipeline;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 編集が塗っている広さ（色バーでアバターの色を広い順に並べるため）。ツールの起動中だけ、裏で 1 回に 1 つずつ測る。
    /// 色バーを描くときに測らないのは、編集 1 つを測るのに選択マスクの読み戻しとメッシュの焼き直しが要り、
    /// 全部を 1 回の描画で測ると Scene が止まるため。
    /// 広さはメッシュの面積（ルートから見た座標・今のポーズ）で、どれだけ見えているかは見ない（カメラを回すたびに並びが変わる）。
    /// 保存しない（範囲から求まる値で、ポーズやメッシュの差し替えでも変わる）
    /// </summary>
    internal static class EditAreas
    {
        /// <summary>編集の増減・範囲の変化を見に行く間隔（秒）。毎回見ると、何もしていないときも全編集の鍵を畳み続ける</summary>
        private const double SyncInterval = 0.25;

        private static EditAreaBook s_book = new EditAreaBook();
        private static int s_componentId;
        private static double s_nextSync;
        private static bool s_warned;

        /// <summary>
        /// 先頭の編集 head の連結全体の広さ（単独の編集ならその編集の広さ）。まだ測り終えていないメンバーが 1 つでもあれば null
        /// </summary>
        internal static float? AreaOfHead(ClickRecolor component, RecolorEdit head)
        {
            if (component == null || head == null || component.GetInstanceID() != s_componentId) return null;
            float total = 0f;
            foreach (var member in EditGroups.Members(component, head))
            {
                float? area = s_book.AreaOf(member.id);
                if (!area.HasValue) return null;
                total += area.Value;
            }
            return total;
        }

        /// <summary>ColorSlots.GroupByHex などに渡す形（先頭の編集 → 広さ）</summary>
        internal static System.Func<RecolorEdit, float?> AreaOfHeadIn(ClickRecolor component) => head => AreaOfHead(component, head);

        /// <summary>EditorApplication.update から呼ぶ。測り残しがあれば 1 つだけ測る</summary>
        internal static void Tick()
        {
            if (!RecolorSceneTool.IsActive || !ColorBarOverlay.IsOpen || ToolSession.IsInPrefabMode) return;
            // マウスを押している間（色のホイール・箱のつまみ・なぞり）は測らない。測る 1 回ぶんドラッグが引っかかる
            if (GUIUtility.hotControl != 0) return;
            if (!ToolSession.TryGetActiveRoot(out var root)) return;
            var component = root.GetComponent<ClickRecolor>();
            if (component == null) return;
            if (component.GetInstanceID() != s_componentId)
            {
                s_book = new EditAreaBook();
                s_componentId = component.GetInstanceID();
                s_nextSync = 0;
            }

            bool changed = false;
            double now = EditorApplication.timeSinceStartup;
            if (now >= s_nextSync)
            {
                s_nextSync = now + SyncInterval;
                changed |= s_book.Sync(CollectWanted(component));
            }
            string pending = s_book.NextPending();
            if (pending != null)
            {
                var member = component.FindEdit(pending);
                int shapeKey = EditHash.Shape(17, member);
                changed |= s_book.Store(pending, shapeKey, MeasureOrZero(component, member));
                // 編集が消えた・範囲が変わった直後は Store が受け取らない。次の回で見直す（待つと、その間じゅう同じ編集を測り続ける）
                if (s_book.NextPending() == pending) s_nextSync = 0;
            }
            if (changed) SceneView.RepaintAll();
        }

        /// <summary>ツールの終了時に呼ぶ。次に始めたときは測り直す（終了中にメッシュやポーズが変わっていても古い値を出さない）</summary>
        internal static void Clear()
        {
            s_book = new EditAreaBook();
            s_componentId = 0;
            s_nextSync = 0;
            s_warned = false;
        }

        /// <summary>色の枠が並ぶ編集（ColorSlots.Collect と同じ）の全メンバーと、その範囲の鍵</summary>
        private static List<(string editId, int shapeKey)> CollectWanted(ClickRecolor component)
        {
            var result = new List<(string, int)>();
            var seen = new HashSet<RecolorEdit>();
            foreach (var slot in ColorSlots.Collect(component))
            {
                if (!seen.Add(slot.head)) continue;
                foreach (var member in EditGroups.Members(component, slot.head))
                {
                    if (member != null && !string.IsNullOrEmpty(member.id)) result.Add((member.id, EditHash.Shape(17, member)));
                }
            }
            return result;
        }

        /// <summary>
        /// 測るのに失敗した編集は広さ 0 として控える。例外を外へ出すと、控えに入らないので次の回も同じ編集を測り、毎フレーム失敗し続ける。
        /// 範囲を作れない原因はプレビューが同じ編集で報告するので、ここでは起動中に 1 回だけ知らせる
        /// </summary>
        private static float MeasureOrZero(ClickRecolor component, RecolorEdit member)
        {
            try
            {
                return Measure(component, member);
            }
            catch (System.Exception e)
            {
                if (!s_warned)
                {
                    s_warned = true;
                    string texture = member != null && member.sourceTexture != null ? member.sourceTexture.name : "?";
                    Debug.LogWarning($"[Tocolo] 「{texture}」の範囲の広さを測れなかったため、色バーの並びではこの範囲を広さ0として扱います: {e.Message}");
                }
                return 0f;
            }
        }

        /// <summary>member の範囲に入るメッシュの広さ。範囲を作れない・メッシュを読めないときは 0</summary>
        private static float Measure(ClickRecolor component, RecolorEdit member)
        {
            var texture = member != null ? member.sourceTexture : null;
            if (texture == null) return 0f;
            var mask = StickerSurface.ReadMask(component, member, texture);
            if (mask.bytes == null) return 0f;

            var renderers = RecolorSceneTool.CollectPreviewRenderers(component.gameObject);
            var slots = PositionMap.CollectSlots(renderers, texture);
            var toRootFromWorld = component.transform.worldToLocalMatrix;
            float total = 0f;
            Renderer current = null;
            Vector3[] positions = null;
            Vector2[] uvs = null;
            Mesh mesh = null;
            bool ownsMesh = false;
            try
            {
                foreach (var slot in slots)
                {
                    if (slot.renderer == null) continue;
                    if (slot.renderer != current)
                    {
                        if (ownsMesh && mesh != null) Object.DestroyImmediate(mesh);
                        current = slot.renderer;
                        positions = null;
                        // レイ判定・位置マップと同じ取り方（SkinnedMeshRenderer は今のポーズで焼く）
                        if (!MeshRaycaster.TryGetMeshData(current, out mesh, out var localToWorld, out ownsMesh))
                        {
                            mesh = null;
                            ownsMesh = false;
                            continue;
                        }
                        // 頂点を CPU で読むので、読み取り不可のメッシュ（Read/Write 無効の MeshRenderer）は数えない
                        if (!mesh.isReadable) continue;
                        positions = mesh.vertices;
                        uvs = mesh.uv;
                        var toRoot = toRootFromWorld * localToWorld;
                        for (int i = 0; i < positions.Length; i++) positions[i] = toRoot.MultiplyPoint3x4(positions[i]);
                    }
                    if (positions == null || mesh == null || slot.submesh >= mesh.subMeshCount) continue;
                    total += SurfaceArea.Selected(positions, uvs, mesh.GetTriangles(slot.submesh),
                        slot.uvScale, slot.uvOffset, mask.bytes, mask.width, mask.height);
                }
            }
            finally
            {
                if (ownsMesh && mesh != null) Object.DestroyImmediate(mesh);
            }
            return total;
        }
    }
}
