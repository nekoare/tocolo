using Nekoare.ClickRecolor.Editor.Localization;
using Nekoare.ClickRecolor.Editor.Preset;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// パネルの［メッシュ（n/m）］から開く窓。プリセットの編集の適用先にあるメッシュを並べ、チェックで外す・戻す。
    /// 当てたとき除外リストに入っていたメッシュは並べない（ここでは戻せず、除外リストの方が優先されるので、並べても選べない行が増えるだけ）
    /// </summary>
    internal sealed class PresetMeshesPopup : PopupWindowContent
    {
        private const float Width = 260f;
        private const float MaxHeight = 360f;
        private const float Pad = 6f;
        private const float RowHeight = 18f;
        private const float ToggleWidth = 18f;

        private readonly ClickRecolor _component;
        private readonly string _presetId;
        private Vector2 _scroll;

        internal PresetMeshesPopup(ClickRecolor component, string presetId)
        {
            _component = component;
            _presetId = presetId;
        }

        // 取り消しで編集の List ごと入れ替わるので、控えを持たず毎回引き直す
        private RecolorPresetEdit Preset => _component != null ? PresetEditRows.Find(_component, _presetId) : null;

        public override Vector2 GetWindowSize() =>
            new Vector2(Width, Mathf.Min(Pad * 2f + Mathf.Max(1, PresetApply.ListedRenderers(Preset).Count) * RowHeight, MaxHeight));

        public override void OnOpen()
        {
            // ツールチップを出すため
            if (editorWindow != null) editorWindow.wantsMouseMove = true;
        }

        public override void OnGUI(Rect rect)
        {
            var preset = Preset;
            if (preset == null)
            {
                editorWindow.Close();
                return;
            }
            var renderers = PresetApply.ListedRenderers(preset);
            var list = new Rect(Pad, Pad, rect.width - Pad * 2f, rect.height - Pad * 2f);
            var view = new Rect(0f, 0f, list.width - (renderers.Count * RowHeight > list.height ? 14f : 0f), renderers.Count * RowHeight);

            // 押されたチェックは覚えておき、描き終えてから反映する（描いている途中で編集を書き換えない）
            Renderer changed = null;
            bool changedOn = false;
            _scroll = GUI.BeginScrollView(list, _scroll, view);
            for (int i = 0; i < renderers.Count; i++)
            {
                var renderer = renderers[i];
                var row = new Rect(0f, i * RowHeight, view.width, RowHeight);
                bool on = PresetApply.IsRendererOn(preset, renderer);
                var toggleRect = new Rect(row.x, row.y, ToggleWidth, row.height);
                bool next = GUI.Toggle(toggleRect, on, new GUIContent(string.Empty, Locales.Tr("Scene:Preset:MeshToggleTooltip")));
                if (next != on)
                {
                    changed = renderer;
                    changedOn = next;
                }
                // 名前を押したら Hierarchy で場所を光らせる（どれのことか分かるように）
                var nameRect = new Rect(row.x + ToggleWidth + 2f, row.y, row.width - ToggleWidth - 2f, row.height);
                if (GUI.Button(nameRect, new GUIContent(renderer.name), EditorStyles.label))
                    EditorGUIUtility.PingObject(renderer);
            }
            GUI.EndScrollView();

            if (changed == null) return;
            if (PresetApply.SetRendererOn(_component, preset, changed, changedOn)) SceneView.RepaintAll();
            else if (!changedOn) editorWindow.ShowNotification(new GUIContent(Locales.Tr("Scene:Preset:MeshLastOne")));
            editorWindow.Repaint();
        }
    }
}
