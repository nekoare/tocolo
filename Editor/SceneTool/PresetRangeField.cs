using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Preset;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>プリセットを当てられない理由（None なら当てられる）</summary>
    internal enum PresetApplyBlock { None, NoRange, EmptyPreset, NoRenderer }

    /// <summary>
    /// 色バーのプリセットの区画の適用先の欄の判定（描画から切り離した部分）。
    /// root はコンポーネントの付く対象ルート
    /// </summary>
    internal static class PresetRangeField
    {
        /// <summary>
        /// ドロップされた物のうち、適用先に入れられる物（root とその子孫のシーンの GameObject。重複なし・ドロップの順）。
        /// root の外を受け取らないのは、プレビュー・ビルド・書き出しが色を変えるのがコンポーネントの配下の Renderer だけで、外に当てても何も変わらないため
        /// </summary>
        internal static List<GameObject> Acceptable(GameObject root, IEnumerable<Object> dropped)
        {
            var result = new List<GameObject>();
            if (root == null || dropped == null) return result;
            foreach (var o in dropped)
            {
                if (!(o is GameObject go) || go == null || EditorUtility.IsPersistent(go)) continue;
                if (!go.transform.IsChildOf(root.transform) || result.Contains(go)) continue;
                result.Add(go);
            }
            return result;
        }

        /// <summary>range の後ろに accepted を足す（入っている物は足さない）。足した数</summary>
        internal static int Add(List<GameObject> range, IEnumerable<GameObject> accepted)
        {
            int added = 0;
            foreach (var go in accepted)
            {
                if (go == null || range.Contains(go)) continue;
                range.Add(go);
                added++;
            }
            return added;
        }

        /// <summary>適用先のうち、まだあって root の配下にある物（表示と判定はこれで見る）</summary>
        internal static List<GameObject> Alive(IEnumerable<GameObject> range, GameObject root)
        {
            var result = new List<GameObject>();
            if (root == null || range == null) return result;
            foreach (var go in range)
            {
                if (go != null && go.transform.IsChildOf(root.transform)) result.Add(go);
            }
            return result;
        }

        /// <summary>プリセットを当てられない理由。適用先が空 → プリセットが空 → 適用先に色を変えられる Renderer が無い、の順に見る</summary>
        internal static PresetApplyBlock Block(ClickRecolor component, IReadOnlyList<GameObject> alive, int presetColorCount)
        {
            if (alive == null || alive.Count == 0) return PresetApplyBlock.NoRange;
            if (presetColorCount <= 0) return PresetApplyBlock.EmptyPreset;
            return PresetApply.CanApply(component, alive) ? PresetApplyBlock.None : PresetApplyBlock.NoRenderer;
        }
    }
}
