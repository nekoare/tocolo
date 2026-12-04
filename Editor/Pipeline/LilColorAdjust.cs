using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Picking;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Pipeline
{
    /// <summary>
    /// 「色調補正をテクスチャに焼き込む」の補正の値: lilToon のメインカラーの色調補正（HSVG）・グラデーションマップ・補正マスク。
    /// 焼き込む式は ColorShift.compute の CSLilColorAdjust（GPU）と Apply（CPU 版。テストの基準）。
    /// lilToon は色調補正をメインカラー（_Color）より前、テクスチャの色だけに掛けるので、テクスチャへ同じ式で焼けば見た目が変わらない。
    /// 設計 docs/plans/2026-12-04-tocolo-bake-color-adjust-design.md
    /// </summary>
    internal sealed class LilColorAdjust
    {
        private const string HsvgProperty = "_MainTexHSVG";
        private const string GradationProperty = "_MainGradationTex";
        private const string GradationStrengthProperty = "_MainGradationStrength";
        private const string MaskProperty = "_MainColorAdjustMask";

        /// <summary>色調補正が効かない HSVG（色相 0・彩度 1・明度 1・ガンマ 1）。外すときはこの値にする</summary>
        internal static readonly Vector4 DefaultHsvg = new Vector4(0f, 1f, 1f, 1f);

        public Vector4 hsvg;
        /// <summary>グラデーションマップ（null なら掛けない。lilToon もテクスチャが無ければ掛けない）</summary>
        public Texture gradation;
        public float gradationStrength;
        /// <summary>補正マスク（赤を使う。null なら全体に掛ける）</summary>
        public Texture mask;

        /// <summary>material が lilToon で、色調補正かグラデーションマップが効く値なら、その値。そうでなければ null</summary>
        internal static LilColorAdjust From(Material material)
        {
            if (material == null || !material.HasProperty(HsvgProperty)) return null;
            var hsvg = material.GetVector(HsvgProperty);
            var gradation = material.HasProperty(GradationProperty) ? material.GetTexture(GradationProperty) : null;
            float strength = material.HasProperty(GradationStrengthProperty) ? material.GetFloat(GradationStrengthProperty) : 0f;
            if (!LilToonLayerOverlap.IsLilToneCorrectionActive(hsvg, strength, gradation != null)) return null;
            return new LilColorAdjust
            {
                hsvg = hsvg,
                gradation = gradation,
                gradationStrength = gradation != null ? strength : 0f,
                mask = material.HasProperty(MaskProperty) ? material.GetTexture(MaskProperty) : null,
            };
        }

        /// <summary>material の色調補正を外す（焼き込んだ後の複製に使う。元のマテリアルには使わない）</summary>
        internal static void RemoveFrom(Material material)
        {
            if (material == null) return;
            if (material.HasProperty(HsvgProperty)) material.SetVector(HsvgProperty, DefaultHsvg);
            if (material.HasProperty(GradationStrengthProperty)) material.SetFloat(GradationStrengthProperty, 0f);
        }

        /// <summary>同じ焼き込みになる値か</summary>
        internal bool SameAs(LilColorAdjust other) =>
            other != null && hsvg == other.hsvg && gradation == other.gradation
            && Mathf.Approximately(gradationStrength, other.gradationStrength) && mask == other.mask;

        /// <summary>結果のキャッシュの鍵に畳む値</summary>
        internal int Hash()
        {
            unchecked
            {
                int h = hsvg.GetHashCode();
                h = h * 31 + TextureHash(gradation);
                h = h * 31 + gradationStrength.GetHashCode();
                h = h * 31 + TextureHash(mask);
                return h;
            }
        }

        /// <summary>テクスチャの識別と中身（描き直して再インポートしたら変わる）</summary>
        private static int TextureHash(Texture texture)
        {
            if (texture == null) return 0;
            unchecked
            {
                int h = texture.GetInstanceID();
                if (texture is Texture2D texture2D) h = h * 31 + texture2D.imageContentsHash.GetHashCode();
                return h;
            }
        }

        /// <summary>
        /// component が texture の色調補正を焼き込む設定で、renderers のうち texture をメインに使うマテリアルの色調補正がすべて同じなら、その値。
        /// 焼かない（設定が OFF・使うマテリアルが無い・どれにも色調補正が無い・色調補正の無いマテリアルも混ざる・値が食い違う）なら null。
        /// conflict は「設定は ON だが、色調補正のあるマテリアルとほかが食い違って焼けない」とき true（パネルの案内に使う）。
        /// どれにも色調補正が無い（手で既定値に戻した等）のは焼くものが無いだけなので conflict にしない
        /// </summary>
        internal static LilColorAdjust Resolve(ClickRecolor component, Texture2D texture, IEnumerable<Renderer> renderers, out bool conflict)
        {
            conflict = false;
            if (component == null || texture == null || renderers == null || !component.BakesColorAdjust(texture)) return null;
            LilColorAdjust found = null;
            bool plain = false;
            bool mismatch = false;
            foreach (var renderer in renderers)
            {
                if (renderer == null) continue;
                foreach (var material in renderer.sharedMaterials)
                {
                    if (!MaterialTextureResolver.TryGetMainTexture(material, out var info) || info.texture != texture) continue;
                    var adjust = From(material);
                    if (adjust == null) plain = true;
                    else if (found == null) found = adjust;
                    else if (!found.SameAs(adjust)) mismatch = true;
                }
            }
            if (found == null) return null;
            // 色調補正の無いマテリアルも同じテクスチャを使うなら、焼くとそちらの色が変わる
            if (plain || mismatch)
            {
                conflict = true;
                return null;
            }
            return found;
        }

        // ── CPU 版（ColorShift.compute の CSLilColorAdjust と同じ式。テストの基準） ──

        /// <summary>線形の色 linear に色調補正を掛けた線形の色。maskValue は補正マスクの赤（無ければ 1）、gradationLookup はグラデーションマップの引き方</summary>
        internal static Vector3 Apply(Vector3 linear, Vector4 hsvg, float maskValue, System.Func<float, int, float> gradationLookup, float gradationStrength)
        {
            var col = ToneCorrection(linear, hsvg);
            if (gradationLookup != null && gradationStrength != 0f)
            {
                var s = new Vector3(LilLinearToSRGB(col.x), LilLinearToSRGB(col.y), LilLinearToSRGB(col.z));
                var mapped = new Vector3(LilSRGBToLinear(gradationLookup(s.x, 0)), LilSRGBToLinear(gradationLookup(s.y, 1)), LilSRGBToLinear(gradationLookup(s.z, 2)));
                var back = new Vector3(LilSRGBToLinear(s.x), LilSRGBToLinear(s.y), LilSRGBToLinear(s.z));
                col = Vector3.LerpUnclamped(back, mapped, gradationStrength);
            }
            return Vector3.LerpUnclamped(linear, col, maskValue);
        }

        /// <summary>lilToon の lilToneCorrection と同じ</summary>
        internal static Vector3 ToneCorrection(Vector3 c, Vector4 hsvg)
        {
            c = new Vector3(Mathf.Pow(Mathf.Abs(c.x), hsvg.w), Mathf.Pow(Mathf.Abs(c.y), hsvg.w), Mathf.Pow(Mathf.Abs(c.z), hsvg.w));
            Vector4 p = c.z > c.y ? new Vector4(c.z, c.y, -1f, 2f / 3f) : new Vector4(c.y, c.z, 0f, -1f / 3f);
            Vector4 q = p.x > c.x ? new Vector4(p.x, p.y, p.w, c.x) : new Vector4(c.x, p.y, p.z, p.x);
            float d = q.x - Mathf.Min(q.w, q.y);
            const float e = 1.0e-10f;
            var hsv = new Vector3(Mathf.Abs(q.z + (q.w - q.y) / (6f * d + e)), d / (q.x + e), q.x);
            hsv = new Vector3(hsv.x + hsvg.x, Mathf.Clamp01(hsv.y * hsvg.y), Mathf.Clamp01(hsv.z * hsvg.z));
            return new Vector3(Channel(hsv, 1f), Channel(hsv, 2f / 3f), Channel(hsv, 1f / 3f));
        }

        private static float Channel(Vector3 hsv, float offset)
        {
            float f = hsv.x + offset;
            f -= Mathf.Floor(f);
            return hsv.z - hsv.z * hsv.y + hsv.z * hsv.y * Mathf.Clamp01(Mathf.Abs(f * 6f - 3f) - 1f);
        }

        private static float LilLinearToSRGB(float c) => Mathf.Clamp01(1.055f * Mathf.Pow(Mathf.Abs(c), 0.416666667f) - 0.055f);

        private static float LilSRGBToLinear(float c) => c * (c * (c * 0.305306011f + 0.682171111f) + 0.012522878f);
    }
}
