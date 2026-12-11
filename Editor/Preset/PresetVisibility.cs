using System;
using System.Collections.Generic;
using nadena.dev.ndmf.preview;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Preset
{
    /// <summary>配色の適用先に入れたメッシュが、そのとき Scene で見えているか</summary>
    internal static class PresetVisibility
    {
        /// <summary>
        /// 目のアイコンで隠した物は見えていない。NDMF のプレビューで描かれている物は、プレビューの表示（shownInPreview）で決める
        /// （元の GameObject・Renderer の有効は、プレビューの表示の切り替えでは変わらない）。描かれていない物は元の有効で決める
        /// </summary>
        internal static bool IsVisible(bool activeInHierarchy, bool enabled, bool hiddenInScene, bool? shownInPreview) =>
            !hiddenInScene && (shownInPreview ?? (activeInHierarchy && enabled));

        /// <summary>今の見え方で判定する関数。プレビューの代わりの Renderer は作るときに 1 回だけ集める</summary>
        internal static Func<Renderer, bool> CurrentFilter()
        {
            var preview = ShownInPreview();
            var scene = SceneVisibilityManager.instance;
            return renderer => renderer != null && IsVisible(renderer.gameObject.activeInHierarchy, renderer.enabled,
                scene.IsHidden(renderer.gameObject), preview.TryGetValue(renderer.gameObject, out var shown) ? shown : (bool?)null);
        }

        /// <summary>
        /// NDMF のプレビューが描いている元の GameObject と、その代わりの Renderer が描かれているか。
        /// 代わりの Renderer は保存しない一時の物（DontSave）で、enabled に前のフレームで決めた表示（他のプレビューの表示の切り替えと目のアイコン込み）が残る。
        /// 元から代わりを引く公開の手段が無いので、代わりから元を引く公開の関数で表を作る。1 つの元に代わりが複数あるときは、どれか描かれていれば描かれているとする
        /// </summary>
        private static Dictionary<GameObject, bool> ShownInPreview()
        {
            var result = new Dictionary<GameObject, bool>();
            foreach (var proxy in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (proxy == null || (proxy.gameObject.hideFlags & HideFlags.DontSave) == 0) continue;
                var original = NDMFPreview.GetOriginalObjectForProxy(proxy.gameObject);
                if (original == null) continue;
                result[original] = (result.TryGetValue(original, out var shown) && shown) || proxy.enabled;
            }
            return result;
        }
    }
}
