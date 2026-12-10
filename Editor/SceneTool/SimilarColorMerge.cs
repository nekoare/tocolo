using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// プリセットを当てるとき、どのくらい近い色を最初から同じ組にするか（PC 単位で覚える）。
    /// 当てた編集にも同じ値を残す（RecolorPresetEdit.mergeDistance）。ここは次に当てるときの値
    /// </summary>
    internal static class SimilarColorMerge
    {
        private const string Key = "ClickRecolor.SimilarColorMerge";

        internal const float Max = 0.3f;
        internal const float Default = 0.06f;

        private static bool s_loaded;
        private static float s_distance;

        /// <summary>Oklab での色の差がこれ以下の色どうしをまとめる。0 ならまとめない</summary>
        internal static float Distance
        {
            get
            {
                if (!s_loaded)
                {
                    s_distance = Clamp(EditorPrefs.GetFloat(Key, Default));
                    s_loaded = true;
                }
                return s_distance;
            }
            set
            {
                float distance = Clamp(value);
                if (Mathf.Approximately(Distance, distance)) return;
                s_distance = distance;
                EditorPrefs.SetFloat(Key, distance);
                SceneView.RepaintAll();
            }
        }

        /// <summary>0〜Max に収める。数でない値（壊れた保存値）は最初の値にする</summary>
        internal static float Clamp(float distance) => float.IsNaN(distance) ? Default : Mathf.Clamp(distance, 0f, Max);
    }
}
