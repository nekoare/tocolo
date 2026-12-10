using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nekoare.ClickRecolor
{
    /// <summary>
    /// 1 回のクリック＝1 編集。選択の「仕様」と目標色を持ち、マスクは保存しない
    /// （プレビュー・ビルドのたびに元テクスチャから再計算する）。
    /// </summary>
    [Serializable]
    public sealed class RecolorEdit
    {
        public string id;
        public string name;
        public bool enabled = true;

        // ── 対象 ──
        /// <summary>編集対象＝元テクスチャ資産。同じテクスチャを使う Renderer 全部に効く</summary>
        public Texture2D sourceTexture;
        /// <summary>島の再計算用。色モードのスコープ「テクスチャ全体」では未使用</summary>
        public Renderer seedRenderer;
        public int seedSubmesh;
        /// <summary>クリックした三角形（サブメッシュ内ローカル番号）。島の再計算で seedUv から三角形を探し直さないために持つ</summary>
        public int seedTriangle;
        /// <summary>クリック位置（マテリアルの Tiling/Offset 適用後、0..1）</summary>
        public Vector2 seedUv;
        /// <summary>クリック時の種色（近傍平均・sRGB）。表示と再現性確認用</summary>
        public Color seedColor = Color.white;
        /// <summary>
        /// 色マスクの種色（Oklab）。hasSeedOklab のときだけ使う。「アバター全体」の連結では、クリックしたテクスチャの
        /// 作業 RT から取った 5×5 近傍の平均を全員で共有する（他のテクスチャには種の画素が無いため）
        /// </summary>
        public Vector3 seedOklab;
        public bool hasSeedOklab;
        /// <summary>
        /// Ctrl＋クリックで足した種（主種 seedRenderer 等に加えて選ぶ島・色）。空なら主種だけ。
        /// 種ごとのマスクを合成して 1 つの範囲にする。共有の種色（hasSeedOklab）の編集では使わない
        /// </summary>
        public List<RecolorSeed> extraSeeds = new List<RecolorSeed>();
        /// <summary>
        /// 「アバター全体」で同時に作った編集の連結 id。空なら単独の編集。
        /// 連結の編集は各テクスチャに 1 つずつあり、色・選択の設定をパネルからまとめて変える
        /// </summary>
        public string groupId;
        /// <summary>
        /// プリセットの編集の運び役の印。保存しない: 運び役は並びを作る所とパイプラインにしか渡さない一時物で、
        /// component.edits には入らないため、シリアライズされると「edits にある編集」と取り違える
        /// </summary>
        [NonSerialized] public RecolorPresetEdit preset;

        // ── 選択 ──
        public SelectionMode mode = SelectionMode.Island;
        public ColorScope scope = ColorScope.Contiguous;
        [Range(0f, 1f)] public float threshold = 0.15f;
        [Range(0f, 1f)] public float feather = 0.10f;
        [Range(0, 2)] public int cleanupRadius = 0;
        /// <summary>はみ出し幅（px）。正なら UV の空きへ広げ、負なら選択範囲を縮める（縁を |padding| px 削る。ユーザー要望 2026-09-29）</summary>
        [Range(-5, 32)] public int padding = 8;
        /// <summary>
        /// 種ごとに色を揃えるか。true なら Ctrl＋クリックで足した種ごとに明るさの分布（統計）を取り、種ごとに変換する
        /// （各島がそれぞれ目標の明るさ範囲いっぱいに写る）。false なら選択全体で 1 つの分布を取る（島どうしの明るさの差が保たれる）。
        /// 種が 1 つなら効かない。連結（groupId）の編集では、false なら全メンバーで 1 つの分布を共有し、true ならメンバーごとに取る
        /// </summary>
        public bool perSeedStats = true;
        /// <summary>
        /// このパーツだけ: 選んだパーツの三角形を別のサブメッシュへ移し、元マテリアルとテクスチャの複製で描く（同じ画素を指す他のパーツに広げない）。
        /// 移す三角形は保存せず、マスクと同じく種から毎回求める（SplitSelection）。三角形の番号で持つと、アバターの更新で並びが変わったときにずれるうえ、
        /// アバターが Prefab のときに要素ごとが上書きになるため。
        /// 設計 docs/plans/2026-12-02-tocolo-part-split-design.md
        /// </summary>
        public bool separatePart;
        /// <summary>
        /// 分けたパーツのテクスチャの大きさ。切り出し（使う UV の四角だけ）にしないのは、lilToon などはマスク類もメインと同じ UV で読むので、
        /// メインだけ切り出して UV か Tiling/Offset を変えるとマスクの位置がずれるため。縮めるだけなら UV もマスクも触らずに済む
        /// </summary>
        public SplitTextureScale separateTextureScale = SplitTextureScale.Half;

        // ── なぞって調整（パーツモードだけで使う。設計 docs/plans/2026-10-25-tocolo-paint-select-design.md）──
        /// <summary>
        /// パーツで選んだ範囲を Scene でなぞって足した・消した所。テクスチャ座標（Tiling/Offset 適用後、y = 0 が下）の
        /// paintAdjustWidth×paintAdjustHeight の画像で、画素ごとに 0 = そのまま、1 = 足す、2 = 消す、を Deflate で圧縮して Base64 にしたもの。調整が無ければ空。
        /// 三角形の番号ではなく画像で持つのは、髪を再インポートして三角形の並びや数が変わっても、UV が同じなら範囲がずれないため。
        /// byte[] で持たないのは、アバターが Prefab のときに配列の 1 バイトごとが Prefab の上書きになり（1 万件以上）、
        /// 色を変えるたびの Undo の記録で上書きを作り直すのが重くなるため（文字列なら上書きは 1 件）
        /// </summary>
        public string paintAdjustData;
        public int paintAdjustWidth;
        public int paintAdjustHeight;
        /// <summary>
        /// 調整を変えるたびに振り直す番号。なぞっている間は画像を圧縮せずに手元に持つ（paintAdjustData は離したときに書く）ので、
        /// プレビューとマスクのキャッシュはこの番号で作り直しを判断する
        /// </summary>
        public int paintAdjustRevision;
        /// <summary>
        /// ブラシのはみ出し（px、マスクの解像度）。＋なら、なぞって消した所を内へ削り・足した所を外へ広げる（選択が広がる）。−なら逆（選択が狭まる）。
        /// 毛束の色の境目がメッシュの辺とずれている髪で、なぞった境目だけを合わせる。UV のすき間への広がりは padding（はみ出し幅）で別に決める
        /// （padding を境目にも効かせると、既定の 8px で境目が毛束 1 本ぶんほど動いてしまう）
        /// </summary>
        [Range(-8, 8)] public int paintEdgeOffset;

        /// <summary>なぞって足した・消した所があるか</summary>
        public bool HasPaintAdjust => !string.IsNullOrEmpty(paintAdjustData) && paintAdjustWidth > 0 && paintAdjustHeight > 0;

        // ── 色（CHM の Oklab 変換と同じパラメータ）──
        public Color targetColor = Color.white;
        /// <summary>false の間は見た目を変えない（クリック直後）</summary>
        public bool hasTarget;
        /// <summary>
        /// 一度でも色を決めた編集か。色の指定を取り消して hasTarget が false に戻っても、この編集は自動で捨てない
        /// （選択範囲を残し、再クリックで選び直せる。ユーザー判断 2026-10-03: 案 A）。クリック直後の仮の編集は false
        /// </summary>
        public bool confirmed;

        /// <summary>
        /// 選択範囲を残す編集か（色が決まっている、または一度でも色を決めた、または画像入り）。false なら自動で捨ててよい仮の編集。
        /// 画像入りも残す: 画像を入れた時点で見た目が変わるので、新しい色が未決定でも捨てない。
        /// お手本を指定した編集も残す: 測れなかった（Read/Write 無効など）直後に別の所を触っても、指定ごと捨てない
        /// </summary>
        public bool IsKept => hasTarget || confirmed || HasDecal || (matchEnabled && matchRenderer != null);
        /// <summary>
        /// テクスチャ全体を選ぶ（「テクスチャの残りを選択」で立てる）。立っている間は、モードに関係なく範囲がそのテクスチャを使う
        /// 全メッシュの UV が覆う所すべてになる（はみ出し幅は効く）。影響範囲のモードを選び直すと下ろす（ユーザー要望 2026-10-04）
        /// </summary>
        public bool wholeTexture;
        [Range(0f, 1f)] public float darkEndRatio = 0.7f;
        /// <summary>
        /// ガンマ（0.01〜2、1 で従来どおり）。色を変えた後の線形 RGB に pow(色, ガンマ) を掛ける（lilToon の色調補正のガンマと同じ式。小さいほど明るい）。
        /// 暗い髪のテクスチャを明るい色にすると全体が暗く見えるのを持ち上げる（ユーザー要望 2026-10-04。ColorShiftCpu.ApplyGamma）
        /// </summary>
        [Range(0.01f, 2f)] public float gamma = 1f;
        [Range(0f, 1f)] public float lightnessToTarget = 1f;
        [Range(0f, 1f)] public float chromaToTarget = 1f;
        [Range(0f, 1f)] public float hueRetain = 0f;
        [Range(0f, 1f)] public float strength = 1f;
        /// <summary>
        /// 陰影の強調。0 なら従来どおり（元の明るさの幅が狭いほど傾き 1 の加算オフセット寄り）、1 なら幅に関係なく
        /// 選択内の [p05, p95] を目標の明るさ範囲いっぱいへリマップする。色 1・色 2 で共通
        /// </summary>
        [Range(0f, 1f)] public float shadingStretch;
        /// <summary>
        /// 塗りつぶし。0 なら従来どおり（元の描き込み・陰影を残す）、1 なら範囲を新しい色そのもの（グラデーションならその位置の色）で塗る。
        /// 途中は結果と新しい色を混ぜる。ガンマは新しい色の側に掛けない（見本の色そのものにするため）。色 1・色 2 で共通
        /// </summary>
        [Range(0f, 1f)] public float fill;
        /// <summary>
        /// 元のグラデーションを打ち消す（実験的。ユーザー要望 2026-09-29）: 選択範囲を上下（グラデーション ON なら箱の向き）の帯に分け、
        /// 帯ごとの明るさの幅で目標へ写す。根元〜毛先の明暗差が消え、帯の中の陰影は残る
        /// </summary>
        public bool flattenBase;
        /// <summary>打ち消す強さ（0 = 従来の全体 1 つの分布、1 = 帯ごとに完全に揃える）</summary>
        [Range(0f, 1f)] public float flattenStrength = 1f;

        // ── グラデーション（Scene の箱の Y 軸に沿って「新しい色」→「終了色」）──
        /// <summary>true なら箱の下端（t=0）で targetColor、上端（t=1）で gradientColor になるよう目標色を混ぜる（両端の外は端の色）</summary>
        public bool gradientEnabled;
        /// <summary>終了色（箱の上端の目標色・sRGB）</summary>
        public Color gradientColor = Color.white;
        /// <summary>色 2（箱の上端）の暗部の明るさ。グラデーション ON のとき、テクセルの t で darkEndRatio と混ぜる</summary>
        [Range(0f, 1f)] public float gradientDarkEndRatio = 0.7f;
        /// <summary>色 2（箱の上端）のガンマ。グラデーション ON のとき、テクセルの t で gamma と混ぜる</summary>
        [Range(0.01f, 2f)] public float gradientGamma = 1f;
        /// <summary>色 2（箱の上端）の強さ。グラデーション ON のとき、テクセルの t で strength と混ぜる</summary>
        [Range(0f, 1f)] public float gradientStrength = 1f;
        /// <summary>途中の色（並びは足した順。位置の順に並べるのは色を混ぜるとき）。空なら色 1 → 色 2 の 2 色</summary>
        public List<RecolorGradientStop> gradientMidStops = new List<RecolorGradientStop>();
        /// <summary>箱の中心（対象ルート＝ClickRecolor の GameObject のローカル座標）</summary>
        public Vector3 gradientBoxPosition;
        /// <summary>箱の回転（対象ルートのローカル）</summary>
        public Quaternion gradientBoxRotation = Quaternion.identity;
        /// <summary>箱の大きさ（対象ルートのローカル。Y が混ぜる向きの長さ）</summary>
        public Vector3 gradientBoxSize = Vector3.one;
        /// <summary>true なら箱の外側（上下・横のどこでも）は t=0（新しい色のまま）。false なら箱の Y 方向だけで混ぜ、横の外側にも続く</summary>
        public bool gradientInsideOnly;
        /// <summary>混ぜ具合の決め方（箱の Y 軸／毛先から）</summary>
        public GradientShape gradientShape;
        /// <summary>毛先から: true なら長さを房の長さの割合（gradientTipRatio）で、false なら距離（gradientTipLength）で決める</summary>
        public bool gradientTipUseRatio;
        /// <summary>毛先から: 色 2（毛先）から色 1 になるまでの面に沿った距離（m、対象ルートのローカルの長さ）</summary>
        [Range(0.005f, 0.5f)] public float gradientTipLength = 0.05f;
        /// <summary>毛先から: 色 2（毛先）から色 1 になるまでの長さの、房の長さに対する割合</summary>
        [Range(0.01f, 1f)] public float gradientTipRatio = 0.3f;
        /// <summary>毛先から: てっぺん（対象ルートのローカル座標）。房の中でここから一番遠い所を毛先とする</summary>
        public Vector3 gradientTipTop;
        /// <summary>てっぺんの初期値（選択範囲から決めた位置）を入れたか。「毛先から」に初めて切り替えたときに入れる</summary>
        public bool gradientTipTopInitialized;
        /// <summary>毛先から: 毛先の決め方（てっぺんから一番遠い所／向きへ一番進んだ所）</summary>
        public GradientTipMode gradientTipMode;
        /// <summary>
        /// 毛先から: 毛先のある向きを、真下をこの回転で回した向きとして持つ（対象ルートのローカル）。gradientTipMode が Direction のときだけ使う。
        /// 向きのベクトルで持つと、Scene の回転ギズモの輪の姿勢（向きまわりのひねり）を覚えられず、回している途中で輪がぶれる
        /// </summary>
        public Quaternion gradientTipRotation = Quaternion.identity;
        /// <summary>
        /// グラデーションを一度 ON にして初期値（色 2・箱）を入れたか。OFF→ON では入れ直さず前の内容を使う（ユーザー要望 2026-10-05）。
        /// 初期値に戻すのはパネルの［リセット］（GradientBox.ResetSettings）
        /// </summary>
        public bool gradientInitialized;
        /// <summary>
        /// 「お手本に合わせる」にしたときグラデーション・画像が ON だったか。［色を指定］に戻したら ON に戻す。
        /// 色合わせの間も ON のまま残して処理側で無視させないのは、プレビュー・アップロード時・書き出しの全部で無視させる必要があり、漏れると色が混ざるため
        /// </summary>
        public bool gradientBeforeMatch;
        public bool decalBeforeMatch;

        // ── 選択の箱（影響範囲「箱の中」。グラデーションの箱とは別）──
        /// <summary>選択の箱の中心（対象ルートのローカル座標）</summary>
        public Vector3 boxPosition;
        /// <summary>選択の箱の回転（対象ルートのローカル）</summary>
        public Quaternion boxRotation = Quaternion.identity;
        /// <summary>選択の箱の大きさ（対象ルートのローカル）</summary>
        public Vector3 boxSize = Vector3.one;
        /// <summary>
        /// 箱の中: true なら箱に入るパーツ（UV のまとまり）ごとに明るさの分布を取って、それぞれを目標の色に揃える（パーツ複数選択の「各点の色を揃える」と同じ）。
        /// false（既定）なら箱の中全体で 1 つの分布（パーツどうしの明るさの差が残る）。true は箱のドラッグ中は掛けず、離したときに掛ける（重いため）
        /// </summary>
        public bool boxPerPartStats;

        // ── 画像を入れる（デカール。設計 docs/plans/2026-10-04-tocolo-decal-design.md）──
        /// <summary>true なら decalTexture を専用の箱で表面に投影して貼る。ON の間、色の設定（新しい色・暗部・不透明度・グラデーション）は範囲でなく画像に掛かる</summary>
        public bool decalEnabled;
        /// <summary>貼る画像（Project の Texture2D）。null なら何も貼らない</summary>
        public Texture2D decalTexture;
        /// <summary>true なら画像の縦横比を保って箱の XY に内接させる。false なら箱の XY いっぱいに引き伸ばす</summary>
        public bool decalKeepAspect = true;
        /// <summary>画像の箱の中心（対象ルートのローカル）。+Z 面から −Z 方向へ投影する</summary>
        public Vector3 decalBoxPosition;
        /// <summary>画像の箱の回転（対象ルートのローカル）</summary>
        public Quaternion decalBoxRotation = Quaternion.identity;
        /// <summary>画像の箱の大きさ（対象ルートのローカル。負なら反転）</summary>
        public Vector3 decalBoxSize = Vector3.one;
        /// <summary>
        /// 画像を一度 ON にして箱を置いたか。OFF→ON では置き直さず前の箱を使う（ユーザー要望 2026-10-05）。
        /// 置き直すのはパネルの［リセット］（DecalBox.ResetSettings）
        /// </summary>
        public bool decalInitialized;
        /// <summary>
        /// 画像の置き方がシールか（false なら箱）。シールは箱の中心を面の上に保ち、面に向け、奥行きを画像の長い辺にそろえて扱う。
        /// 箱で置いた箱（中心が体の中・正面向き・奥行きは範囲全体）をシールの操作で触るとこの前提が崩れるので、置き方はツールではなく編集ごとに持つ。
        /// この項目が無い版で作った編集は箱
        /// </summary>
        public bool decalSticker;
        /// <summary>
        /// なめらかに貼る。lilToon・Poiyomi Toon（ロックなし）のマテリアルでは焼き込まずに、箱に入る三角形を複製したサブメッシュとして重ね、
        /// 元マテリアルの複製（透過）で画像を直接サンプリングする（焼き込みは貼る場所のテクスチャ密度より細かくなれないため）。
        /// それ以外のマテリアルが混ざると効かず焼き込みになる（DecalOverlayMaterial.CanOverlay）
        /// </summary>
        public bool decalSmooth = true;
        /// <summary>
        /// 「ノーマルも反映」: なめらかに貼るとき、元の法線マップを画像の座標へ写し直して重ね貼りの面にも使う（服のしわ・陰影が画像に乗る）。
        /// 法線マップ 1 枚ぶんテクスチャが増える（大きさは元の法線マップの密度に合わせる）。焼き込みでは効かない
        /// </summary>
        public bool decalNormal = true;

        // ── お手本に合わせる（設計 docs/plans/2026-11-21-tocolo-color-match-design.md）──
        /// <summary>
        /// true なら目標色の代わりに、お手本の髪の色味（明るさの分布と明るさごとの色）へ範囲を合わせる。
        /// ON の間、グラデーション・画像を入れるは使わない（パネルで切る）
        /// </summary>
        public bool matchEnabled;
        /// <summary>お手本の Renderer（アバターの外の物でもよい）。消えても matchProfileData の控えで同じ色を出す</summary>
        public Renderer matchRenderer;
        /// <summary>お手本の Renderer のマテリアル枠の番号</summary>
        public int matchSlot;
        /// <summary>明るさのずらし（Oklab の L に足す）。0 でお手本どおり</summary>
        [Range(-0.5f, 0.5f)] public float matchLightness;
        /// <summary>色相のずらし（度）。お手本の代表色の色相からの差。0 でお手本どおり</summary>
        [Range(-180f, 180f)] public float matchHue;
        /// <summary>
        /// 彩度のずらし（Oklab の C に足す）。0 でお手本どおり。倍率にしないのは、白・灰色のお手本（彩度ほぼ 0）に色を足せなくなるため
        /// </summary>
        [Range(-0.3f, 0.3f)] public float matchChromaShift;
        /// <summary>陰影の暗さ（−1〜1）。お手本の中央の明るさより暗い側を (1 + 値) 倍に広げる。0 でお手本どおり、正で影が深く、−1 で影が中央の明るさにそろう</summary>
        [Range(-1f, 1f)] public float matchShadow;
        /// <summary>ハイライトの伸び（−1〜1）。お手本の中央の明るさより明るい側を (1 + 値) 倍に広げる。0 でお手本どおり</summary>
        [Range(-1f, 1f)] public float matchHighlight;
        /// <summary>
        /// お手本の色の統計の控え（MatchProfile.Serialize の文字列。未測定なら空）。変換はプレビューもビルドもこれだけを見る。
        /// お手本が見つかる間はプレビューが測り直して書き換える。float[] で持たないのは、アバターが Prefab のとき要素ごとが Prefab の上書きになるため
        /// </summary>
        public string matchProfileData;

        /// <summary>お手本に合わせる編集で、お手本の色を測り終えている（控えがある）か</summary>
        public bool HasMatch => matchEnabled && !string.IsNullOrEmpty(matchProfileData);

        /// <summary>画像を貼る編集か（ON かつ画像あり）</summary>
        public bool HasDecal => decalEnabled && decalTexture != null;

        /// <summary>
        /// 画像を入れる ON で、入れていた画像の資産が消えた（参照切れ）か。この編集は何もしない（範囲の色変えにも化けさせない。
        /// 色の設定は画像に掛けるつもりで決めているため）。一覧に警告アイコンを出す。
        /// 未設定（None）とは区別する: Unity は未設定の欄も偽の null で埋めることがあるが、その InstanceID は 0
        /// </summary>
        public bool HasMissingDecal =>
            decalEnabled && !ReferenceEquals(decalTexture, null) && decalTexture.GetInstanceID() != 0 && decalTexture == null;

        public static string NewId() => Guid.NewGuid().ToString("N");

        public static RecolorEdit CreateNew()
        {
            return new RecolorEdit { id = NewId() };
        }
    }
}
