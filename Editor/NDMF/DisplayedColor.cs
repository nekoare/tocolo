using Nekoare.ClickRecolor.Editor.Picking;
using Nekoare.ClickRecolor.Editor.Pipeline;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nekoare.ClickRecolor.Editor.NDMF
{
    /// <summary>
    /// スポイトが取る「見えている色」: プレビューがその面に貼っている結果 RT（Tocolo の編集を全部重ね、縞を掛ける前）の色。
    /// 照明・影は含まない。重ね貼りの画像は別のサブメッシュで上に描くので含まない
    /// </summary>
    internal static class DisplayedColor
    {
        /// <summary>平均する四角の細かさ（テクスチャの幅のこの数分の 1）。見本色の縮小版（RecolorSceneTool.SwatchSampleSize）と同じにして、描き込みの細い線で値が跳ねないようにする</summary>
        internal const int SampleDivisions = 256;

        /// <summary>hit の位置に見えている色（元テクスチャと同じ数え方: sRGB のテクスチャなら sRGB の値）。プレビューがその面を差し替えていなければ null</summary>
        internal static Color? Sample(in PickHit hit)
        {
            if (hit.renderer == null || !hit.hasMainTexture) return null;
            if (!RecolorPreview.TryGetDisplayedTexture(hit.renderer, hit.materialSlot, hit.subMeshIndex, hit.triangleIndex, out var rt, out var source))
            {
                return null;
            }
            var linear = AverageAround(rt, hit.uv);
            if (!linear.HasValue) return null;
            // 結果 RT は線形の作業 RT（sRGB の資産は Blit のサンプリングで線形にしてある）。線形のまま扱う資産は値をそのまま入れてある
            bool srgb = source == null || TextureColorSpaceUtility.IsTextureSRGB(source);
            return srgb ? linear.Value.gamma : linear.Value;
        }

        /// <summary>
        /// rt の uv（0〜1）を中心に、幅・高さの SampleDivisions 分の 1 の四角の平均（rt の値のまま）。読めなければ null。
        /// 部分の ReadPixels は API によって y の数え方が逆になる（FloodFill の注記）ので、四角は CopyTexture で切り出してから全体を読む
        /// </summary>
        internal static Color? AverageAround(RenderTexture rt, Vector2 uv)
        {
            if (rt == null || !rt.IsCreated()) return null;
            int w = Mathf.Max(1, rt.width / SampleDivisions);
            int h = Mathf.Max(1, rt.height / SampleDivisions);
            int cx = Mathf.Clamp(Mathf.FloorToInt(uv.x * rt.width), 0, rt.width - 1);
            int cy = Mathf.Clamp(Mathf.FloorToInt(uv.y * rt.height), 0, rt.height - 1);
            int x0 = Mathf.Clamp(cx - w / 2, 0, rt.width - w);
            int y0 = Mathf.Clamp(cy - h / 2, 0, rt.height - h);

            var desc = new RenderTextureDescriptor(w, h, rt.format, 0)
            {
                sRGB = false,
                useMipMap = false,
                autoGenerateMips = false,
                msaaSamples = 1,
            };
            var region = RenderTexture.GetTemporary(desc);
            if (!region.IsCreated()) region.Create();
            var tex = new Texture2D(w, h, TextureFormat.RGBAHalf, false, true);
            // ReadPixels は RenderTexture.active を切り替えたまま戻さないので、最後に元へ戻す
            var previous = RenderTexture.active;
            try
            {
                Graphics.CopyTexture(rt, 0, 0, x0, y0, w, h, region, 0, 0, 0, 0);
                RenderTexture.active = region;
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                tex.Apply(false);
                var pixels = tex.GetPixels();
                var sum = Color.clear;
                foreach (var p in pixels) sum += p;
                return sum / pixels.Length;
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(tex);
                RenderTexture.ReleaseTemporary(region);
            }
        }
    }
}
