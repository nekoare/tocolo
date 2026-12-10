using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Colors
{
    /// <summary>
    /// パッケージ同梱のシェーダーアセットを固定 GUID から読み込む。
    /// 名前検索（FindAssets）は同名ファイルを拾う恐れがあるので使わない（Locales と同じ流儀）。
    /// GUID は各ファイルに同梱した .meta と一致させること。
    /// </summary>
    internal static class ShaderAssets
    {
        /// <summary>Editor/Shader/OklabConverter.hlsl（compute から相対パスで include する。ここで読み込むことはない）</summary>
        internal const string OklabHlslGuid = "4f47e96b123b42878421bb0e356b8fdf";

        /// <summary>Editor/Shader/Rasterize.compute（UV 三角形をマスクへ塗る）</summary>
        internal const string RasterizeGuid = "6a8fdf7c775b4d80ba21594daac653d5";

        /// <summary>Editor/Shader/Morphology.compute（膨張・収縮・チャート意識パディング・ぼかし・積・最大値）</summary>
        internal const string MorphologyGuid = "c7a80eefae7949009186834d685f613d";

        /// <summary>Editor/Shader/ColorShift.compute（選択マスクの内側を目標色へ寄せる）</summary>
        internal const string ColorShiftGuid = "92aa2394e44840349e61db8ccd8d7687";

        /// <summary>Editor/Shader/ColorSelect.compute（色モードの選択: 種色との Oklab 距離・二値化しながらの縮小）</summary>
        internal const string ColorSelectGuid = "0dfe400d19e0439788e526f6930130f3";

        /// <summary>Editor/Shader/PresetLabel.compute（プリセットの編集の枠の地図: 種への振り分け・すき間への広げ・枠の取り出し）</summary>
        internal const string PresetLabelGuid = "7b3e5c1a9d2f4e86a0c4b7d9e1f23a56";

        /// <summary>Editor/Shader/Highlight.compute（選択範囲のハイライト。プレビュー専用）</summary>
        internal const string HighlightGuid = "fe1c8fbd15fb463d873ec521d81aa203";

        /// <summary>Editor/Shader/IslandId.shader（Ctrl＋ドラッグの矩形選択で、見えている三角形の番号を描く。compute ではない通常のシェーダー）</summary>
        internal const string IslandIdGuid = "4c224652750740a2b3bd851dd3b28c34";

        /// <summary>Editor/Shader/PositionMap.shader（グラデーション用に、UV 空間の各画素へ表面の位置を描く。compute ではない通常のシェーダー）</summary>
        internal const string PositionMapGuid = "dddbdbf0127d497995cd270f39e8f806";

        /// <summary>Editor/Shader/PositionFill.compute（位置マップの描かれていない画素を近傍の位置で埋める膨張）</summary>
        internal const string PositionFillGuid = "21d33dd65755493484f296e2a3f03e8b";

        /// <summary>Editor/Shader/TipMap.shader（グラデーション「毛先から」の毛先マップ。UV 空間の各画素へ毛先からの距離と房の長さを描く。通常のシェーダー）</summary>
        internal const string TipMapGuid = "e8d5fd737a3b4ed6b13c475cd111dcb6";

        /// <summary>Editor/Shader/BoxMask.shader（影響範囲「箱の中」のマスク。UV 空間に描く）</summary>
        internal const string BoxMaskGuid = "28e04ae44c244f389dabfca44561e714";

        /// <summary>Editor/Shader/DecalLayer.shader（「画像を入れる」のデカール層。箱の +Z から投影した画像を UV 空間に描く。通常のシェーダー）</summary>
        internal const string DecalLayerGuid = "aac1fd974c294b7695e508dc2ed40712";

        /// <summary>Editor/Shader/DecalImage.shader（「画像を入れる」の重ね貼りの画像。重ね貼りメッシュを投影 UV の位置に描き、画像 × 選択マスクを作る。通常のシェーダー）</summary>
        internal const string DecalImageGuid = "fce0319e45f249a3a6b78e7cbb0b7189";

        /// <summary>Editor/Shader/DecalDilate.compute（デカール層の縁埋め。α = 0 の画素を近傍の色で埋める）</summary>
        internal const string DecalDilateGuid = "b294bfc706d6440b8223990887eda9c2";

        /// <summary>Editor/Shader/DecalGizmo.shader（Scene で画像の箱の +Z 面に画像を薄く描く。通常のシェーダー）</summary>
        internal const string DecalGizmoGuid = "60a7f497df474d7bbd595e5b709c7c21";

        /// <summary>Editor/Icons/click-recolor-tool.png（ツールバーのアイコン 16×16。シェーダーではないが固定 GUID の同梱アセットなのでここに置く）</summary>
        internal const string IconGuid = "ebc1a884da954d1cb9d18887a57d60fa";

        /// <summary>Editor/Icons/click-recolor-tool@2x.png（高 DPI 用 32×32。LoadAssetAtPath は @2x を自動で選ばないので呼び出し側で選ぶ）</summary>
        internal const string Icon2xGuid = "767da2d807194ff3897aa66151599e1f";

        // 警告を出し済みの GUID。解決できないたびに警告が並ばないよう、GUID ごとに 1 回だけ出す
        private static readonly HashSet<string> WarnedGuids = new HashSet<string>();

        /// <summary>
        /// GUID から ComputeShader を読み込む。解決できなければ null を返し、警告は GUID ごとに 1 回だけ出す。
        /// </summary>
        internal static ComputeShader Load(string guid)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var shader = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<ComputeShader>(path);
            if (shader == null && WarnedGuids.Add(guid))
            {
                Debug.LogWarning($"[Tocolo] シェーダーが読み込めません（GUID: {guid}）。.metaのGUIDを確認してください");
            }
            return shader;
        }

        /// <summary>
        /// GUID から通常のシェーダー（Shader）を読み込む。解決できなければ null を返し、警告は GUID ごとに 1 回だけ出す（Load と同じ）
        /// </summary>
        internal static Shader LoadShader(string guid)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var shader = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader == null && WarnedGuids.Add(guid))
            {
                Debug.LogWarning($"[Tocolo] シェーダーが読み込めません（GUID: {guid}）。.metaのGUIDを確認してください");
            }
            return shader;
        }
    }
}
