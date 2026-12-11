using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Preset;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// 配色を作る窓で、画像から色を取る計算。画素は sRGB の値（画面で見える色）で扱い、左下から行ごとに並べる
    /// </summary>
    internal static class PresetMakerImage
    {
        internal const int ReadMaxSize = 256;

        private const float MinAlpha = 0.5f;
        private const float LineLightness = 0.15f;
        private const float PaperLightness = 0.95f;
        private const float PaperChroma = 0.02f;
        private const int PickRadius = 1;

        /// <summary>
        /// テクスチャを長辺 maxSize 以下に縮めて読む。読み取り不可・圧縮のテクスチャもあるので、GPU で描いてから読み戻す
        /// </summary>
        internal static Color[] Read(Texture2D texture, int maxSize, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (texture == null) return null;
            float scale = Mathf.Min(1f, maxSize / (float)Mathf.Max(texture.width, texture.height));
            width = Mathf.Max(1, Mathf.RoundToInt(texture.width * scale));
            height = Mathf.Max(1, Mathf.RoundToInt(texture.height * scale));

            // sRGB のテクスチャは読むと線形の値になる。sRGB の描き先へ書けば sRGB に戻り、画面で見える値のまま読める。
            // 色空間の設定がリニアのテクスチャは値をそのまま見せているので、線形の描き先へそのまま書く
            bool srgb = GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat);
            var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            var read = new Texture2D(width, height, TextureFormat.RGBA32, false, !srgb);
            // ReadPixels は RenderTexture.active を切り替えたまま戻さないので、最後に元へ戻す
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(texture, rt);
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                read.Apply(false);
                return read.GetPixels();
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(read);
                RenderTexture.ReleaseTemporary(rt);
            }
        }

        /// <summary>
        /// 画像の多い色から count 色まで、広い順に返す（不透明）。透明・線画の黒・余白の白は数えない。
        /// avoid（固定した色）に近い色は返さない: 同じ色が 2 つあると配色を保存できないため
        /// </summary>
        internal static List<Color> AutoColors(IReadOnlyList<Color> pixels, int count, IReadOnlyList<Color> avoid)
        {
            var result = new List<Color>();
            if (pixels == null || count <= 0) return result;
            var lab = new List<Vector3>(pixels.Count);
            foreach (var p in pixels)
            {
                if (p.a < MinAlpha) continue;
                var c = ToOklab(p);
                if (c.x < LineLightness) continue;
                if (c.x > PaperLightness && new Vector2(c.y, c.z).magnitude < PaperChroma) continue;
                lab.Add(c);
            }
            if (lab.Count == 0) return result;

            float lw = RecolorPresetEdit.DefaultLightnessWeight;
            float cw = RecolorPresetEdit.DefaultChromaWeight;
            var avoidLab = (avoid ?? new Color[0]).Select(ToOklab).ToList();
            var seeds = PresetSplit.FindSeeds(lab, lw, cw, RecolorPresetEdit.MaxSeeds);
            // 広さは固定した色に近い種も入れたまま数える。先に除くと、その色の画素がほかの種に数えられ、広い順が変わる
            var areas = PresetSplit.Areas(lab, seeds, lw, cw, RecolorPresetEdit.DefaultMaxDistance);
            var kept = Enumerable.Range(0, seeds.Count)
                .Where(i => avoidLab.All(a => PresetSplit.Distance(seeds[i], a, lw, cw) > PresetSplit.NearDistance));
            foreach (int i in kept.OrderByDescending(i => areas[i]).Take(count))
            {
                var c = OklabConverter.LinearToSRGB(OklabConverter.OklabToLinearRGB(seeds[i]));
                result.Add(new Color(Mathf.Clamp01(c.r), Mathf.Clamp01(c.g), Mathf.Clamp01(c.b), 1f));
            }
            return result;
        }

        /// <summary>uv（0〜1・左下が 0）の所の色。1 画素だと線や縁のにじみを拾いやすいので、まわり 3×3 の平均にする（画像の外は数えない）</summary>
        internal static Color ColorAt(IReadOnlyList<Color> pixels, int width, int height, Vector2 uv)
        {
            if (pixels == null || width <= 0 || height <= 0) return Color.black;
            int cx = Mathf.Clamp(Mathf.FloorToInt(uv.x * width), 0, width - 1);
            int cy = Mathf.Clamp(Mathf.FloorToInt(uv.y * height), 0, height - 1);
            var sum = Vector3.zero;
            int n = 0;
            for (int y = Mathf.Max(0, cy - PickRadius); y <= Mathf.Min(height - 1, cy + PickRadius); y++)
                for (int x = Mathf.Max(0, cx - PickRadius); x <= Mathf.Min(width - 1, cx + PickRadius); x++)
                {
                    var p = pixels[y * width + x];
                    sum += new Vector3(p.r, p.g, p.b);
                    n++;
                }
            sum /= n;
            return new Color(sum.x, sum.y, sum.z, 1f);
        }

        /// <summary>固定していない枠に、左から picks を入れる。入れた数を返す（picks が足りなければ残りの枠はそのまま）</summary>
        internal static int FillUnlocked(List<Color> colors, IReadOnlyList<bool> locked, IReadOnlyList<Color> picks)
        {
            int next = 0;
            for (int i = 0; i < colors.Count && next < picks.Count; i++)
            {
                if (i < locked.Count && locked[i]) continue;
                colors[i] = picks[next++];
            }
            return next;
        }

        private static Vector3 ToOklab(Color srgb) => OklabConverter.LinearRGBToOklab(OklabConverter.SRGBToLinear(srgb));
    }
}
