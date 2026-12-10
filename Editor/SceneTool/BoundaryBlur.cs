using Nekoare.ClickRecolor.Editor.Preset;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// プリセットを当てるとき、1 つの島の中で 2 色に分かれる所をどのくらいぼかすか（PC 単位で覚える）。
    /// 当てた編集にも同じ値を残す（RecolorPresetEdit.boundaryBlur）。ここは次に当てるときの値
    /// </summary>
    internal static class BoundaryBlur
    {
        private const string Key = "ClickRecolor.BoundaryBlur";

        private static bool s_loaded;
        private static float s_value;

        /// <summary>テクスチャの幅に対する割合。0 ならぼかさない</summary>
        internal static float Value
        {
            get
            {
                if (!s_loaded)
                {
                    s_value = PresetApply.ClampBoundaryBlur(EditorPrefs.GetFloat(Key, RecolorPresetEdit.DefaultBoundaryBlur));
                    s_loaded = true;
                }
                return s_value;
            }
            set
            {
                float clamped = PresetApply.ClampBoundaryBlur(value);
                if (Mathf.Approximately(Value, clamped)) return;
                s_value = clamped;
                EditorPrefs.SetFloat(Key, clamped);
                SceneView.RepaintAll();
            }
        }
    }
}
