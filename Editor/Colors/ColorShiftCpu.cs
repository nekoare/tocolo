// 流用元: com.nekoare.chimera-hair-master/Editor/Processing/ColorProcessor.cs（TransformHueShiftOklab）
using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Pipeline;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Colors
{
    /// <summary>
    /// ColorShift.compute の 1 画素の式と 1:1 のパラメータ。値の意味は compute の同名 uniform を参照
    /// </summary>
    internal struct ShiftParams
    {
        /// <summary>目標色の OKLCh（L, C, h ラジアン, 未使用）</summary>
        public Vector4 targetOklch;
        public float darkEndRatio;
        /// <summary>ガンマ（ApplyGamma。1 で恒等）。compute の _Gamma</summary>
        public float gamma;
        /// <summary>色 2（箱の上端 t=1）のガンマ。useGradient のとき t で gamma と混ぜる。compute の _Gamma2</summary>
        public float gamma2;
        public float lToTarget;
        public float chromaToTarget;
        public float hueRetain;
        public float strength;
        public float lP05;
        public float lP95;
        public float hDominant;
        /// <summary>陰影の強調（L のリマップ側の重みの下限）。compute の _ShadingStretch。色 1・色 2 で共通</summary>
        public float shadingStretch;
        /// <summary>塗りつぶし（0 = 従来、1 = 新しい色そのもの）。compute の _Fill。色 1・色 2 で共通</summary>
        public float fill;
        /// <summary>「元のグラデーションを打ち消す」の帯の統計（null なら使わない）。GPU だけが使う（CPU 版は未対応・実験的）</summary>
        public BandStats bands;
        /// <summary>打ち消す強さ（全体の統計と帯の統計を混ぜる割合）</summary>
        public float flattenStrength;

        // ── グラデーション（compute の UseGradient / WorldToBox / BoxSize / TargetOklab2）──
        /// <summary>true なら画素の位置（対象ルートのローカル）で目標色を混ぜる。位置マップが無ければ呼び出し側で false にする</summary>
        public bool useGradient;
        /// <summary>対象ルートのローカル座標 → 箱のローカル座標（箱の位置と回転の逆。大きさは boxSize で割る）</summary>
        public Matrix4x4 rootToBox;
        /// <summary>箱の大きさ（Y で混ぜる。gradientInsideOnly の内外判定も Y だけ）</summary>
        public Vector3 boxSize;
        /// <summary>true ならグラデーション方向（Y）で箱の外にある画素は色変えしない（元の色のまま）。横方向は切らない。compute の GradientInsideOnly</summary>
        public bool gradientInsideOnly;
        /// <summary>色 2（箱の上端 t=1 の目標色）の Oklab</summary>
        public Vector3 targetOklab2;
        /// <summary>色 2（箱の上端 t=1）の暗部の明るさ。useGradient のとき t で darkEndRatio と混ぜる。compute の _DarkEndRatio2</summary>
        public float darkEndRatio2;
        /// <summary>色 2（箱の上端 t=1）の不透明度。useGradient のとき t で strength と混ぜる。compute の _Strength2</summary>
        public float strength2;
        /// <summary>
        /// 途中の色（xyz = Oklab、w = 位置 0..1）を位置の順に並べたもの。null か空なら色 1 → 色 2 だけ。
        /// 長さは RecolorGradientStop.MaxCount まで。compute の GradientMidStops / GradientMidStopCount
        /// </summary>
        public Vector4[] midStops;

        // ── 毛先から（compute の GradientShape / TipMap / TipLength / TipRatio）──
        /// <summary>混ぜ具合の決め方。Tips なら position には毛先マップの画素（x = 毛先からの距離、y = 房の長さ、w &gt; 0 なら描かれた画素）を渡す</summary>
        public GradientShape gradientShape;
        /// <summary>毛先から色 2 になるまでの距離（m）。tipRatio &gt; 0 のときは使わない</summary>
        public float tipLength;
        /// <summary>0 より大きければ、毛先から色 2 になるまでの距離 = 房の長さ × tipRatio</summary>
        public float tipRatio;
        /// <summary>
        /// 毛先マップ（TipMap。GPU だけが使う）。呼び出し側が編集の「てっぺん」で作って入れる。
        /// 毛先からで null ならグラデーションは掛けない（色 1）
        /// </summary>
        public Texture tipMap;

        /// <summary>編集の色設定と、選択内の統計（元テクスチャ基準）から作る</summary>
        internal static ShiftParams FromEdit(RecolorEdit edit, in Stats stats)
        {
            // targetColor は sRGB（ColorField の値）
            Vector3 lch = OklabConverter.SRGBToOklch(edit.targetColor);
            bool gradient = edit.gradientEnabled;
            return new ShiftParams
            {
                useGradient = gradient,
                rootToBox = gradient
                    ? Matrix4x4.TRS(edit.gradientBoxPosition, Quaternion.Normalize(edit.gradientBoxRotation), Vector3.one).inverse
                    : Matrix4x4.identity,
                boxSize = edit.gradientBoxSize,
                // 毛先からでは使わない: 長さの所で色 2 から元の色へ段差になるだけで、元の色に戻したいなら色 2 の強さ 0 でなめらかに戻せる
                gradientInsideOnly = gradient && edit.gradientShape == GradientShape.Box && edit.gradientInsideOnly,
                targetOklab2 = gradient
                    ? OklabConverter.LinearRGBToOklab(OklabConverter.SRGBToLinear(edit.gradientColor))
                    : Vector3.zero,
                targetOklch = new Vector4(lch.x, lch.y, lch.z, 0f),
                darkEndRatio = edit.darkEndRatio,
                darkEndRatio2 = gradient ? edit.gradientDarkEndRatio : edit.darkEndRatio,
                gamma = edit.gamma,
                gamma2 = gradient ? edit.gradientGamma : edit.gamma,
                lToTarget = edit.lightnessToTarget,
                chromaToTarget = edit.chromaToTarget,
                hueRetain = edit.hueRetain,
                strength = edit.strength,
                strength2 = gradient ? edit.gradientStrength : edit.strength,
                midStops = gradient ? SortedMidStops(edit.gradientMidStops) : null,
                gradientShape = gradient ? edit.gradientShape : GradientShape.Box,
                tipLength = edit.gradientTipLength,
                tipRatio = edit.gradientTipUseRatio ? edit.gradientTipRatio : 0f,
                lP05 = stats.lP05,
                lP95 = stats.lP95,
                hDominant = stats.hDominant,
                shadingStretch = edit.shadingStretch,
                fill = edit.fill,
            };
        }

        /// <summary>
        /// 途中の色を位置の順（同じ位置なら足した順）に並べて Oklab にしたもの。上限を超えた分は捨てる。無ければ null。
        /// List.Sort は同じ位置の順番を保たない（同じ位置に 2 つ置いて段差にしたとき、どちらが下か入れ替わりうる）ので、番号も比べる
        /// </summary>
        internal static Vector4[] SortedMidStops(List<RecolorGradientStop> stops)
        {
            if (stops == null || stops.Count == 0) return null;
            int count = Mathf.Min(stops.Count, RecolorGradientStop.MaxCount);
            var order = new int[count];
            for (int i = 0; i < count; i++) order[i] = i;
            System.Array.Sort(order, (a, b) =>
            {
                int c = Mathf.Clamp01(stops[a].position).CompareTo(Mathf.Clamp01(stops[b].position));
                return c != 0 ? c : a.CompareTo(b);
            });
            var result = new Vector4[count];
            for (int i = 0; i < count; i++)
            {
                var stop = stops[order[i]];
                Vector3 lab = OklabConverter.LinearRGBToOklab(OklabConverter.SRGBToLinear(stop.color));
                result[i] = new Vector4(lab.x, lab.y, lab.z, Mathf.Clamp01(stop.position));
            }
            return result;
        }
    }

    /// <summary>
    /// ColorShift.compute（CSShift）と同じ 1 画素の式の CPU 版。GPU/CPU 一致テストの基準に使う。
    /// ※ Editor/Shader/ColorShift.compute と式・定数・手順を必ず一致させること
    /// </summary>
    internal static class ColorShiftCpu
    {
        /// <summary>L のリマップを加算オフセットへ切り替える分布の幅</summary>
        internal const float RangeThreshold = 0.20f;

        /// <summary>箱の高さの下限（0 で割らない）。compute の MinBoxHeight と同じ</summary>
        private const float MinBoxHeight = 1e-5f;

        /// <summary>混ぜた目標色の彩度がこれ未満なら色相を 0 とみなす。compute の MinGradientChroma と同じ</summary>
        private const float MinGradientChroma = 1e-6f;

        /// <summary>
        /// 線形 RGB の画素 srcLinear を、マスク値 mask（0..1）× strength の割合で目標色へ寄せた線形 RGB を返す。α は変えない。
        /// 位置は渡さない（グラデーション ON なら t = 0 ＝「新しい色」側）
        /// </summary>
        internal static Color ShiftLinear(Color srcLinear, float mask, in ShiftParams p) =>
            ShiftLinear(srcLinear, mask, p, default);

        /// <summary>
        /// ShiftLinear の位置つき版。position は位置マップの画素（xyz = 対象ルートのローカル位置、w &gt; 0 なら描かれた画素）。毛先からなら毛先マップの画素。
        /// グラデーション ON なら位置から t を求め、目標色・暗部の明るさ・強さを「新しい色」→「終了色」で混ぜてから変換する
        /// </summary>
        internal static Color ShiftLinear(Color srcLinear, float mask, in ShiftParams p, Vector4 position)
        {
            // 強さも t で混ぜるので、マスクの重み w より先に t を求める（OFF なら 0 ＝色 1 の値だけ。compute と同じ）
            // 「箱の中だけ」で箱の外（上下方向）なら色変えしない（元の色のまま。compute と同じ）
            if (p.useGradient && GradientOutsideBox(p, position)) return srcLinear;
            float t = p.useGradient ? GradientT(p, position) : 0f;
            float strength = p.useGradient ? LerpUnclamped(p.strength, p.strength2, t) : p.strength;
            float darkEndRatio = p.useGradient ? LerpUnclamped(p.darkEndRatio, p.darkEndRatio2, t) : p.darkEndRatio;
            float gamma = p.useGradient ? LerpUnclamped(p.gamma, p.gamma2, t) : p.gamma;

            float w = Mathf.Clamp01(mask * strength);
            // マスク外は元の値をそのまま返す（式の途中の誤差や NaN を持ち込まない。compute と同じ）
            if (w <= 0f) return srcLinear;

            Vector3 targetLch = new Vector3(p.targetOklch.x, p.targetOklch.y, p.targetOklch.z);
            if (p.useGradient)
            {
                // 目標色は Oklab で混ぜる（色相の回り方で遠回りしない）。混ぜた後に Oklch へ戻して従来の式へ
                Vector3 lab1 = OklabConverter.OklchToOklab(targetLch);
                targetLch = OklabConverter.OklabToOklch(GradientTargetOklab(lab1, p, t));
                // 彩度 0 の atan2(0, 0) は GPU で NaN になりうるので色相を 0 に決める（compute と同じ）
                if (targetLch.y < MinGradientChroma) targetLch.z = 0f;
            }

            Vector3 shifted = ApplyGamma(ShiftToTargetLinear(new Vector3(srcLinear.r, srcLinear.g, srcLinear.b), targetLch, darkEndRatio, p), gamma);
            if (p.fill > 0f)
            {
                Vector3 flat = OklabConverter.SRGBToLinear(OklabConverter.OklchToSRGBGamutMapped(targetLch));
                shifted = Vector3.Lerp(shifted, flat, Mathf.Clamp01(p.fill));
            }
            return new Color(
                srcLinear.r + (shifted.x - srcLinear.r) * w,
                srcLinear.g + (shifted.y - srcLinear.g) * w,
                srcLinear.b + (shifted.z - srcLinear.b) * w,
                srcLinear.a);
        }

        /// <summary>
        /// t の目標色（Oklab）。色 1（t=0）・途中の色（位置の順）・色 2（t=1）の隣り合う 2 色のあいだを Oklab でまっすぐ混ぜる。
        /// 同じ位置に 2 色あれば、その位置ちょうどは先の色、それより上は後の色（段差になる）。compute の GradientTargetOklab と同じ
        /// </summary>
        internal static Vector3 GradientTargetOklab(Vector3 lab1, in ShiftParams p, float t)
        {
            Vector3 fromLab = lab1;
            float fromT = 0f;
            int count = p.midStops != null ? Mathf.Min(p.midStops.Length, RecolorGradientStop.MaxCount) : 0;
            for (int i = 0; i < count; i++)
            {
                var stop = p.midStops[i];
                var stopLab = new Vector3(stop.x, stop.y, stop.z);
                if (t <= stop.w) return LerpSegment(fromLab, fromT, stopLab, stop.w, t);
                fromLab = stopLab;
                fromT = stop.w;
            }
            return LerpSegment(fromLab, fromT, p.targetOklab2, 1f, t);
        }

        private static Vector3 LerpSegment(Vector3 fromLab, float fromT, Vector3 toLab, float toT, float t)
        {
            float span = toT - fromT;
            // 幅 0 の区間（同じ位置の 2 色・端と同じ位置の色）は割らずに後の色
            if (span < MinStopSpan) return toLab;
            return fromLab + (toLab - fromLab) * ((t - fromT) / span);
        }

        /// <summary>途中の色の区間の幅の下限（これ未満は幅 0 として割らない）。compute の MinStopSpan と同じ</summary>
        private const float MinStopSpan = 1e-6f;

        /// <summary>毛先から色 2 になるまでの距離の下限（0 で割らない）。compute の MinTipSpan と同じ</summary>
        private const float MinTipSpan = 1e-5f;

        /// <summary>毛先から色 2 になるまでの距離（m）。tip は毛先マップの画素。compute の TipSpan と同じ</summary>
        internal static float TipSpan(in ShiftParams p, Vector4 tip) =>
            Mathf.Max(p.tipRatio > 0f ? p.tipRatio * tip.y : p.tipLength, MinTipSpan);

        /// <summary>
        /// 「箱の中だけ」でグラデーション方向（y）の箱の外なら true（その画素は色変えしない）。横方向は切らない。描かれていない画素は箱の中扱い。
        /// </summary>
        internal static bool GradientOutsideBox(in ShiftParams p, Vector4 position)
        {
            if (!p.gradientInsideOnly || position.w <= 0f) return false;
            Vector3 local = p.rootToBox.MultiplyPoint3x4(new Vector3(position.x, position.y, position.z));
            return Mathf.Abs(local.y) > Mathf.Abs(p.boxSize.y) * 0.5f;
        }

        /// <summary>混ぜ具合 t（0 = 色 1、1 = 色 2）。箱なら箱のローカル y、毛先からなら毛先で 0・毛先から TipSpan 離れた所で 1</summary>
        internal static float GradientT(in ShiftParams p, Vector4 position)
        {
            if (position.w <= 0f) return 0f;
            if (p.gradientShape == GradientShape.Tips) return Mathf.Clamp01(position.x / TipSpan(p, position));
            Vector3 local = p.rootToBox.MultiplyPoint3x4(new Vector3(position.x, position.y, position.z));
            // 高さは符号付き（箱の上下反転でグラデーションも反転。compute と同じ）
            float height = p.boxSize.y;
            if (Mathf.Abs(height) < MinBoxHeight) height = height < 0f ? -MinBoxHeight : MinBoxHeight;
            return Mathf.Clamp01(local.y / height + 0.5f);
        }

        /// <summary>線形 RGB を目標色 targetLch（OKLCh）へ寄せた線形 RGB（マスクを掛ける前の値）。darkEndRatio は暗部の明るさ</summary>
        private static Vector3 ShiftToTargetLinear(Vector3 lin, Vector3 targetLch, float darkEndRatio, in ShiftParams p)
        {
            Vector3 lch = OklabConverter.OklabToOklch(OklabConverter.LinearRGBToOklab(lin));

            float targetL = targetLch.x;
            float targetC = targetLch.y;
            float targetH = targetLch.z;

            // L: 選択内の [p05, p95] を [L_t × darkEndRatio, L_t] へ線形リマップ。
            //    分布が狭い（range < 0.20）ときは傾き 1 の加算オフセットと幅に比例した重みで混ぜる（傾きは 1 に戻らない。理由は compute と同じ）。
            //    陰影の強調（shadingStretch）はリマップ側の重みの下限（1 なら幅に関係なく目標範囲いっぱいへ広げる）
            float range = p.lP95 - p.lP05;
            float mid = (p.lP05 + p.lP95) * 0.5f;
            // range ≈ 0 ならリマップ側の重みもほぼ 0 なので、割り算だけ避けて中央に置く
            float n = range > 1e-5f ? (lch.x - p.lP05) / range : 0.5f;
            float remap = LerpUnclamped(targetL * darkEndRatio, targetL, n);
            float offset = lch.x - mid + targetL;
            float mapped = LerpUnclamped(offset, remap, Mathf.Max(Mathf.Clamp01(range / RangeThreshold), p.shadingStretch));
            float newL = OklabConverter.SoftClip01(LerpUnclamped(lch.x, mapped, p.lToTarget), 0.05f);

            // C: 目標の彩度へ寄せる（chromaToTarget = 0 なら元のまま）
            float newC = Mathf.Max(0f, LerpUnclamped(lch.y, targetC, p.chromaToTarget));

            // h: 目標色相に統一。hueRetain > 0 なら代表色相からの差を一部残す（残す量は元の彩度で弱める。HueRetainWeight）
            float newH = OklabConverter.WrapHueRadians(
                targetH + OklabConverter.WrapHueRadians(lch.z - p.hDominant) * p.hueRetain * HueRetainWeight(lch.y));

            // ガマット外は L と h を保って C だけ縮める。戻り値は sRGB なので線形に戻す
            Color srgb = OklabConverter.OklchToSRGBGamutMapped(new Vector3(newL, newC, newH));
            return OklabConverter.SRGBToLinear(srgb);
        }

        /// <summary>この彩度（Oklab の C）以上の画素は、代表色相からの差をそのまま残す。それ未満は 0 へ滑らかに弱める</summary>
        private const float HueRetainChromaRange = 0.02f;

        /// <summary>
        /// 色相を残す量の、元の彩度による重み（0〜1。ColorShift.compute の HueRetainWeight と同じ式）。
        /// 灰色・白・黒の色相は丸め誤差で決まるでたらめな向きで、C は目標の彩度へ寄せられるので、残すと明るさごとに色相が跳ぶ色ムラになる
        /// </summary>
        private static float HueRetainWeight(float chroma)
        {
            float t = Mathf.Clamp01(chroma / HueRetainChromaRange);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// ガンマ（ColorShift.compute の ApplyGamma と同じ式）。色を変えた後の線形 RGB の各チャンネルに pow(c, gamma) を掛ける
        /// （lilToon の色調補正のガンマと同じ。lilToon も線形の色に掛ける）。1 なら恒等、小さいほど明るい。gamma は 0.01 未満にしない。
        /// 0 以下は未設定（ShiftParams を手で作ったときの既定値）として恒等にする
        /// </summary>
        internal static Vector3 ApplyGamma(Vector3 lin, float gamma)
        {
            if (gamma <= 0f || Mathf.Approximately(gamma, 1f)) return lin;
            float g = Mathf.Max(gamma, 0.01f);
            return new Vector3(Mathf.Pow(Mathf.Abs(lin.x), g), Mathf.Pow(Mathf.Abs(lin.y), g), Mathf.Pow(Mathf.Abs(lin.z), g));
        }

        /// <summary>HLSL の lerp と同じく t を切り詰めない（n は選択外の画素で 0..1 をはみ出す）</summary>
        private static float LerpUnclamped(float a, float b, float t) => a + (b - a) * t;
    }
}
