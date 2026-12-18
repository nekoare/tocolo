using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nekoare.ClickRecolor
{
    /// <summary>
    /// プリセットの編集。適用先（Renderer かその親）の色を自動で分け、プリセットの色を割り当てた結果を 1 つにまとめて持つ。
    /// 枠ごとのマスクは保存しない（種と測り方から毎回作り直す）
    /// </summary>
    [Serializable]
    public sealed class RecolorPresetEdit
    {
        public const int MaxSeeds = 12;
        public const int MaxSlots = 16;

        public string id;
        public string name;
        public bool enabled = true;
        /// <summary>適用先（Renderer の付いた GameObject か、その親）</summary>
        public List<GameObject> targets = new List<GameObject>();
        /// <summary>
        /// targets の中で当てない Renderer。当てたときの除外リストを写す。
        /// 除外リストそのものを毎回見ないのは、当てたあとに除外リストを変えると、種と組は古いまま範囲だけが変わって一部だけ色が変わるため
        /// </summary>
        public List<Renderer> excludedRenderers = new List<Renderer>();
        /// <summary>
        /// パネルの［メッシュ（n/m）］で手で外した Renderer。excludedRenderers に入り、当て直しても外れたまま。
        /// excludedRenderers と別に持つのは、あちらは当てるたびに除外リストから作り直すため
        /// </summary>
        public List<Renderer> offRenderers = new List<Renderer>();
        /// <summary>当てたときに適用先がメインに使っていたテクスチャ（運び役を作る単位）</summary>
        public List<Texture2D> textures = new List<Texture2D>();
        /// <summary>分けた色（Oklab）</summary>
        public List<Vector3> seeds = new List<Vector3>();
        /// <summary>seeds と同じ並び。その種が入る枠の番号</summary>
        public List<int> seedSlots = new List<int>();
        /// <summary>枠ごとの色（sRGB）</summary>
        public List<Color> slotColors = new List<Color>();
        // 当てたときの値を覚える。後で既定値を変えても、既存の編集の範囲が動かないようにするため
        public float lightnessWeight = DefaultLightnessWeight;
        public float chromaWeight = DefaultChromaWeight;
        public float maxDistance = DefaultMaxDistance;

        /// <summary>色を種に分けるときの明るさの重み（当てるときの既定値）</summary>
        public const float DefaultLightnessWeight = 0.3f;
        /// <summary>色を種に分けるときの色味の重み（当てるときの既定値）</summary>
        public const float DefaultChromaWeight = 3f;
        /// <summary>
        /// 「どの種からもこれより遠い画素は、どの枠にも入れない」上限の既定値。実質なし（どの画素もいちばん近い種の枠に入る）。
        /// 上限を設けないのは、適用先が広いと種の数（MaxSeeds）が肌や髪の色で埋まり、面積の小さい衣装の色に種ができず、
        /// その色が元の色のまま残るため。無限大にしないのは、設定のコピーなどで JSON に書くと Infinity が読めなくなるため
        /// </summary>
        public const float DefaultMaxDistance = 1000f;
        /// <summary>適用先の画素の明るさの中央値。明るさ違いの色を見分ける座標の基準</summary>
        public float referenceLightness = 0.6f;
        /// <summary>当てたプリセットの id と、同じプリセットを続けて押した回数（色の当てはめを 1 つずつずらす）</summary>
        public string sourceSetId;
        public int rotation;
        // 当てたあとに「近い色をまとめる」を変えて枠を分け直すための材料（テクスチャを読み直さずに済むように覚える）
        /// <summary>seeds と同じ並び。種ごとの画素数</summary>
        public List<float> seedAreas = new List<float>();
        /// <summary>当てたプリセットの色の並び（sRGB）</summary>
        public List<Color> sourceColors = new List<Color>();
        /// <summary>
        /// 色バーの色見本のドラッグで入れ替えた並び（sourceColors の番号の並べ替え）。入れ替えていなければ空。
        /// sourceColors を並べ替えて覚えないのは、色は明るさの順に当てるので、並びを変えても当たる場所が変わらないため
        /// </summary>
        public List<int> colorOrder = new List<int>();
        /// <summary>枠に分けたときの「近い色をまとめる」の値</summary>
        public float mergeDistance;
        /// <summary>
        /// 1 つの島の中で 2 色に分かれる所をぼかす幅（テクスチャの幅に対する割合、0 でぼかさない）。
        /// 編集に持たせる: アップロード時の作り直しでも同じ幅で作らないと、画面で見た色とずれる。
        /// </summary>
        public float boundaryBlur = DefaultBoundaryBlur;

        public const float DefaultBoundaryBlur = 0.03f;
        public const float MaxBoundaryBlur = 0.1f;

        // 当てたあとにパネルで変える、プリセット全体の調整。どれも初期値で「変えない」。
        // 編集に持たせる理由は boundaryBlur と同じ（アップロード時の作り直しでも同じ色にするため）。
        // 範囲は下の定数に置き、パネルのスライダーと値の収め方（PresetAdjust.Clamped）もこれを使う
        /// <summary>不透明度。0 で元の色、1 で枠の色まで変える</summary>
        [Range(0f, 1f)] public float strength = 1f;
        /// <summary>枠の目標の色の明るさに足す量（Oklab の L）</summary>
        [Range(-MaxBrightness, MaxBrightness)] public float brightness;
        /// <summary>枠の目標の色の彩度に掛ける倍率</summary>
        [Range(0f, MaxSaturation)] public float saturation = 1f;
        /// <summary>変えたあとの色（線形 RGB）に掛けるガンマ。1 で変えない、小さいほど明るい（普通の編集の gamma と同じ式）</summary>
        [Range(MinGamma, MaxGamma)] public float gamma = 1f;
        /// <summary>陰影の暗さ。種より暗い所の、種からの暗くなり方に掛ける倍率（陰影の座標で）。1 で変えない、大きいほど影が濃い</summary>
        [Range(0f, MaxShadowDepth)] public float shadowDepth = 1f;
        /// <summary>
        /// 黒ずみを抑える強さ。枠の目標が種より明るいとき、種より暗い所の暗くなり方（陰影の座標）に「種の明るさ ÷ 目標の明るさ」を掛ける割合。
        /// 0 で掛けない（陰影の比をそのまま残す）
        /// </summary>
        [Range(0f, 1f)] public float smudgeSuppression = 1f;

        public const float MaxBrightness = 0.5f;
        public const float MaxSaturation = 2f;
        public const float MinGamma = 0.1f;
        // 1（変えない）がスライダーの真ん中に来るよう MinGamma と対称にする。ほかの調整のスライダーは初期値が真ん中か端にあり、ここだけずれていると目立つ
        public const float MaxGamma = 1.9f;
        public const float MaxShadowDepth = 2f;

        /// <summary>
        /// 手で「同じ色にする」と決めた組（移す所の種の色 → 合わせる先の種の色）。
        /// 種の番号でなく色で覚える: 当て直すと種を作り直して番号が変わるので、そのたびにいちばん近い種へ付け直す
        /// </summary>
        public List<RecolorPresetJoin> joins = new List<RecolorPresetJoin>();

        /// <summary>
        /// 「同じ色にする」の島の上書き。1 つ目にクリックした所の UV の島だけを、2 つ目にクリックした所の今の色にする（枠は分け直さない）。
        /// 色は種の色で覚え、描くたびにいちばん近い種へ付け直す（joins と同じ）
        /// </summary>
        public List<RecolorPresetIslandJoin> islandJoins = new List<RecolorPresetIslandJoin>();

        /// <summary>islandJoins の上限（シェーダーへ渡す配列の大きさ）</summary>
        public const int MaxIslandJoins = 16;

        public static RecolorPresetEdit CreateNew() => new RecolorPresetEdit { id = RecolorEdit.NewId() };
    }

    /// <summary>
    /// 島の上書き 1 つ。renderer のサブメッシュ submesh の三角形 triangle（サブメッシュの中の番号）を含む UV の島を上書きする。
    /// 色はどれも Oklab の種の色: 1 つ目の島の基準と端、2 つ目の島の基準と端（端は has* が true のときだけ）
    /// </summary>
    [Serializable]
    public struct RecolorPresetIslandJoin
    {
        public Renderer renderer;
        public int submesh;
        public int triangle;
        public Vector3 fromAnchor;
        public bool hasFromEnd;
        public Vector3 fromEnd;
        public Vector3 toAnchor;
        public bool hasToEnd;
        public Vector3 toEnd;
        public float chromaFloor;
        /// <summary>
        /// 2 つ目の基準（toAnchor）を描いている枠を決める種の色（hasToVia が true のときだけ）。toAnchor が島の基準の影なら島の基準の種。
        /// 無い（古い指定）ときは toAnchor 自身の枠で見え方を求める
        /// </summary>
        public bool hasToVia;
        public Vector3 toVia;
    }

    /// <summary>プリセットの編集の「同じ色にする」組。from の種を、to の種と同じ枠に入れる（どちらも Oklab）</summary>
    [Serializable]
    public struct RecolorPresetJoin
    {
        public Vector3 from;
        public Vector3 to;
    }
}
