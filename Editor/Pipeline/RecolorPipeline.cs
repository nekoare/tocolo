using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Masks;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Pipeline
{
    /// <summary>1 枚のテクスチャに掛ける編集の一覧</summary>
    internal sealed class PipelineInput
    {
        /// <summary>元テクスチャ資産</summary>
        public Texture2D sourceAsset;
        /// <summary>
        /// 色を掛ける土台（null なら元テクスチャ）。他のツールが先に加工した同じ UV 配置のテクスチャの上に掛けるときに渡す。
        /// 範囲は元テクスチャで選んだまま（jobs のマスク）、作業 RT だけ土台から作る。統計は RebaseStats で土台から取り直しておくこと
        /// </summary>
        public Texture baseTexture;
        /// <summary>作業解像度（長辺の上限。0 = 縮小しない）。PrepareJob に渡した size と同じ値を渡すこと</summary>
        public int workingSize;
        /// <summary>適用順の編集。null・マスクの無い要素は飛ばす</summary>
        public IReadOnlyList<EditJob> jobs;
        /// <summary>
        /// 対象ルート（ClickRecolor の GameObject）。グラデーションの位置マップの座標の基準。null ならグラデーションは効かない（t = 0）
        /// </summary>
        public Transform root;
        /// <summary>
        /// 位置マップを描く Renderer（sourceAsset をメインに持つスロットだけ描く）。SkinnedMeshRenderer はその時点のポーズで焼く。
        /// null・空ならグラデーションは効かない
        /// </summary>
        public IReadOnlyList<Renderer> renderers;
        /// <summary>
        /// 色を変える前に元テクスチャへ焼き込む色調補正（lilToon。null なら焼かない）。土台（baseTexture）があるときは使わない
        /// （土台は髪ツールの出力で、そのマテリアルの色調補正は髪ツール側の話のため）。統計は RebaseStats に同じ値を渡して取り直しておくこと
        /// </summary>
        public LilColorAdjust colorAdjust;
        /// <summary>
        /// グラデーションの位置マップ・毛先マップに描く三角形の絞り込み（「このパーツだけ」で分けたテクスチャ用。null なら全部描く）。
        /// 同じ UV を使う別のパーツの位置で色が混ざらないようにする
        /// </summary>
        public TriangleFilter triangleFilter;
    }

    /// <summary>
    /// マスク作りに Scene の情報が要るモード（影響範囲「箱の中」）のための文脈。
    /// root は対象ルート（ClickRecolor の GameObject）、renderers は位置マップを描く Renderer、excluded は除外リスト（位置マップに描かない）。
    /// PrepareJob に渡さなければ「箱の中」の編集はマスクを作れない（null）
    /// </summary>
    internal sealed class MaskContext
    {
        public Transform root;
        public IReadOnlyList<Renderer> renderers;
        public IReadOnlyList<Renderer> excluded;

        /// <summary>root の ClickRecolor の除外リストを excluded にした文脈。root が null なら null</summary>
        public static MaskContext For(Transform root, IReadOnlyList<Renderer> renderers)
        {
            if (root == null) return null;
            var component = root.GetComponent<ClickRecolor>();
            return new MaskContext { root = root, renderers = renderers, excluded = component != null ? component.excludedRenderers : null };
        }

        public static MaskContext For(ClickRecolor component, IReadOnlyList<Renderer> renderers) =>
            component == null ? null : new MaskContext { root = component.transform, renderers = renderers, excluded = component.excludedRenderers };

        /// <summary>除外リストを外した Renderer（除外が無ければ renderers そのもの）</summary>
        public IReadOnlyList<Renderer> RenderersWithoutExcluded()
        {
            if (renderers == null) return null;
            if (excluded == null || excluded.Count == 0) return renderers;
            var result = new List<Renderer>(renderers.Count);
            foreach (var renderer in renderers)
            {
                if (renderer == null) continue;
                bool isExcluded = false;
                foreach (var ex in excluded)
                {
                    if (ex == renderer) { isExcluded = true; break; }
                }
                if (!isExcluded) result.Add(renderer);
            }
            return result;
        }
    }

    /// <summary>1 編集ぶんの準備済みデータ</summary>
    internal sealed class EditJob
    {
        /// <summary>色を変える単位 1 つ: マスクと、そのマスクの内側の統計</summary>
        internal struct Part
        {
            /// <summary>この部分の選択マスク（R8・Linear）。MaskCache 所有なので呼び出し側で解放しないこと</summary>
            public RenderTexture mask;
            /// <summary>この部分の内側の統計（元テクスチャ基準）</summary>
            public Stats stats;
            /// <summary>「元のグラデーションを打ち消す」の帯ごとの統計（OFF・作れないときは null）</summary>
            public BandStats bands;
            /// <summary>
            /// プリセットの編集の枠の地図（PresetLabels。MaskCache 所有）。あれば mask は null で、色は ApplyOffset で地図から一度に変え、マスクの書き出しのときだけ枠 slot を取り出す。
            /// 同じ編集の部分はみな同じ地図を指す
            /// </summary>
            public RenderTexture labels;
            /// <summary>「同じ色にする」の島の上書きの地図（PresetLabels.BuildIslands。MaskCache 所有。上書きが無ければ null）。同じ編集の部分はみな同じ地図を指す</summary>
            public RenderTexture islands;
            /// <summary>labels から取り出す枠の番号（preset.slotColors の添字）</summary>
            public int slot;

            /// <summary>この部分の RT（地図を持つなら地図、無ければマスク）がまだ中身を持っているか</summary>
            internal bool IsAlive
            {
                get
                {
                    var rt = ReferenceEquals(labels, null) ? mask : labels;
                    return rt != null && rt.IsCreated();
                }
            }
        }

        public RecolorEdit edit;
        /// <summary>
        /// 合成した選択マスク（R8・Linear。全部分の最大値）。再クリックの判定・ハイライト・書き出しの合成に使う。
        /// MaskCache 所有なので呼び出し側で解放しないこと
        /// </summary>
        public RenderTexture mask;
        /// <summary>選択内の統計（元テクスチャ基準）。部分があれば先頭の部分の統計（互換のため残す）</summary>
        public Stats stats;
        /// <summary>
        /// 色を変える部分（適用順）。種ごとに色を揃えない・種が 1 つなら 1 つ（mask と同じ RT、stats と同じ統計）。
        /// 種ごとに色を揃えるなら種ごとに 1 つ。null・空なら (mask, stats) の 1 つとして扱う
        /// </summary>
        public IReadOnlyList<Part> parts;
        /// <summary>
        /// 「画像を入れる」のデカール層（ARGBHalf・Linear・ストレート α。作業 RT と同じ大きさ。画像の箱のドラッグ中は長辺 DecalLayerCache.DragMaxSize 以下に縮めたもの）。
        /// DecalLayerCache 所有なので呼び出し側で解放しないこと。
        /// null なら画像なし。画像入りなら色の設定はこの層に掛かり、元には「マスク × 層の α × 不透明度」で合成する（選択範囲の色は変えない）。
        /// 画像入りの部分（parts）は合成マスク 1 つで、統計は層 ∩ マスクから取ったもの（MaskCache の部分は書き換えず、新しい一覧にする）
        /// </summary>
        public RenderTexture decal;
        /// <summary>
        /// 重ね貼りで貼る編集（DecalOverlayMaterial.UseOverlay）。テクスチャには何もしない（IsActive で素通し。デカール層も作らない）。
        /// 選択マスクと部分は従来どおり持つ（重ね貼りの画像を作る DecalImageBuilder とハイライトが使う）
        /// </summary>
        public bool overlay;
        /// <summary>
        /// お手本に合わせる編集の写し方（対象テクスチャの統計 × 編集の控え）。お手本に合わせる編集で値が無ければ、
        /// 控えが無い・統計が取れないので素通し。色を変える部分ごとではなく合成マスク（mask）に 1 回掛ける（どの部分も同じ写し方）
        /// </summary>
        public MatchParams? match;

        /// <summary>色を変える部分（parts が空なら (mask, stats) の 1 つ）</summary>
        internal IReadOnlyList<Part> ShiftParts =>
            parts != null && parts.Count > 0 ? parts : new[] { new Part { mask = mask, stats = stats } };
    }

    /// <summary>
    /// 色変えの唯一の入口: 元テクスチャ → 線形の作業 RT → 編集を順に ColorShift → 結果 RT。
    /// 使い方: 全テクスチャの編集ごとの PrepareJob を先に済ませ、ShareGroupStats(全 Job) で連結の統計を共有してから
    /// テクスチャごとに Run を呼び、マスクを使い終えたら MaskCache.Trim() を 1 回呼ぶ
    /// （Run はマスクのキャッシュを減らさない。Run の途中で減らすと、まだ Run に渡していない編集のマスクを捨ててしまう）
    /// </summary>
    internal static class RecolorPipeline
    {
        private const int ThreadGroupSize = 16;

        private static ComputeShader s_shader;
        private static int s_kernelShift;
        private static int s_kernelComposite;
        private static int s_kernelOverlayOpacity;
        private static bool s_warnedUnavailable;
        private static bool s_warnedLostMask;
        private static bool s_warnedLostDecal;
        private static bool s_warnedMissingExtraSeed;

        private static readonly int SrcId = Shader.PropertyToID("Src");
        private static readonly int BaseId = Shader.PropertyToID("Base");
        private static readonly int UseBaseId = Shader.PropertyToID("UseBase");
        private static readonly int MaskId = Shader.PropertyToID("Mask");
        private static readonly int DstId = Shader.PropertyToID("Dst");
        private static readonly int WidthId = Shader.PropertyToID("Width");
        private static readonly int HeightId = Shader.PropertyToID("Height");
        private static readonly int MaskWidthId = Shader.PropertyToID("MaskWidth");
        private static readonly int MaskHeightId = Shader.PropertyToID("MaskHeight");
        private static readonly int TargetOklchId = Shader.PropertyToID("_TargetOklch");
        private static readonly int DarkEndRatioId = Shader.PropertyToID("_DarkEndRatio");
        private static readonly int LToTargetId = Shader.PropertyToID("_LToTarget");
        private static readonly int ChromaToTargetId = Shader.PropertyToID("_ChromaToTarget");
        private static readonly int HueRetainId = Shader.PropertyToID("_HueRetain");
        private static readonly int StrengthId = Shader.PropertyToID("_Strength");
        private static readonly int DarkEndRatio2Id = Shader.PropertyToID("_DarkEndRatio2");
        private static readonly int GammaId = Shader.PropertyToID("_Gamma");
        private static readonly int FillId = Shader.PropertyToID("_Fill");
        private static readonly int Gamma2Id = Shader.PropertyToID("_Gamma2");
        private static readonly int Strength2Id = Shader.PropertyToID("_Strength2");
        private static readonly int LP05Id = Shader.PropertyToID("_LP05");
        private static readonly int LP95Id = Shader.PropertyToID("_LP95");
        private static readonly int HDominantId = Shader.PropertyToID("_HDominant");
        private static readonly int ShadingStretchId = Shader.PropertyToID("_ShadingStretch");
        private static readonly int FlattenBandsId = Shader.PropertyToID("FlattenBands");
        private static readonly int FlattenStrengthId = Shader.PropertyToID("FlattenStrength");
        private static readonly int FlattenAxisId = Shader.PropertyToID("FlattenAxis");
        private static readonly int FlattenMinId = Shader.PropertyToID("FlattenMin");
        private static readonly int FlattenMaxId = Shader.PropertyToID("FlattenMax");
        private static readonly int FlattenStatsId = Shader.PropertyToID("_FlattenStats");
        private static readonly int PosMapId = Shader.PropertyToID("PosMap");
        private static readonly int WeightOutId = Shader.PropertyToID("WeightOut");
        private static int s_kernelWeight;
        private static readonly int PosWidthId = Shader.PropertyToID("PosWidth");
        private static readonly int PosHeightId = Shader.PropertyToID("PosHeight");
        private static readonly int TipMapId = Shader.PropertyToID("TipMap");
        private static readonly int TipWidthId = Shader.PropertyToID("TipWidth");
        private static readonly int TipHeightId = Shader.PropertyToID("TipHeight");
        private static readonly int GradientShapeId = Shader.PropertyToID("GradientShape");
        private static readonly int TipLengthId = Shader.PropertyToID("TipLength");
        private static readonly int TipRatioId = Shader.PropertyToID("TipRatio");
        private static readonly int UseGradientId = Shader.PropertyToID("UseGradient");
        private static readonly int WorldToBoxId = Shader.PropertyToID("WorldToBox");
        private static readonly int BoxSizeId = Shader.PropertyToID("BoxSize");
        private static readonly int GradientInsideOnlyId = Shader.PropertyToID("GradientInsideOnly");
        private static readonly int TargetOklab2Id = Shader.PropertyToID("TargetOklab2");
        private static readonly int GradientMidStopsId = Shader.PropertyToID("GradientMidStops");
        private static readonly int GradientMidStopCountId = Shader.PropertyToID("GradientMidStopCount");
        /// <summary>途中の色を compute に渡す入れ物（使わない所は 0 のまま。長さは compute の配列と同じ）</summary>
        private static readonly Vector4[] s_midStops = new Vector4[RecolorGradientStop.MaxCount];
        private static readonly int LayerId = Shader.PropertyToID("Layer");
        private static readonly int LayerWidthId = Shader.PropertyToID("LayerWidth");
        private static readonly int LayerHeightId = Shader.PropertyToID("LayerHeight");
        private static readonly int UseLayerId = Shader.PropertyToID("UseLayer");
        private static int s_kernelMatch;
        private static int s_kernelLilColorAdjust;
        private static readonly int AdjustHsvgId = Shader.PropertyToID("AdjustHSVG");
        private static readonly int AdjustGradationId = Shader.PropertyToID("AdjustGradation");
        private static readonly int AdjustGradationStrengthId = Shader.PropertyToID("AdjustGradationStrength");
        private static readonly int UseAdjustGradationId = Shader.PropertyToID("UseAdjustGradation");
        private static readonly int AdjustMaskId = Shader.PropertyToID("AdjustMask");
        private static readonly int UseAdjustMaskId = Shader.PropertyToID("UseAdjustMask");
        private static readonly int MatchLCurveId = Shader.PropertyToID("_MatchLCurve");
        private static readonly int MatchTargetBandsId = Shader.PropertyToID("_MatchTargetBands");
        private static readonly int MatchRefBandsId = Shader.PropertyToID("_MatchRefBands");
        private static readonly int MatchKId = Shader.PropertyToID("_MatchK");
        private static readonly int MatchLightnessId = Shader.PropertyToID("_MatchLightness");
        private static readonly int MatchHueId = Shader.PropertyToID("_MatchHue");
        private static readonly int MatchMoveId = Shader.PropertyToID("_MatchMove");
        private static readonly int MatchShadowId = Shader.PropertyToID("_MatchShadow");
        private static readonly int MatchHighlightId = Shader.PropertyToID("_MatchHighlight");
        private static readonly int MatchPivotId = Shader.PropertyToID("_MatchPivot");

        private static ComputeShader Compute
        {
            get
            {
                if (s_shader == null)
                {
                    s_shader = ShaderAssets.Load(ShaderAssets.ColorShiftGuid);
                    if (s_shader != null)
                    {
                        s_kernelShift = s_shader.FindKernel("CSShift");
                        s_kernelWeight = s_shader.FindKernel("CSWeight");
                        s_kernelComposite = s_shader.FindKernel("CSComposite");
                        s_kernelOverlayOpacity = s_shader.FindKernel("CSOverlayOpacity");
                        s_kernelMatch = s_shader.FindKernel("CSMatch");
                        s_kernelLilColorAdjust = s_shader.FindKernel("CSLilColorAdjust");
                    }
                }
                return s_shader;
            }
        }

        /// <summary>ColorShift.compute が使えるか（compute 対応・ARGBHalf へ書ける・シェーダーが読める）</summary>
        internal static bool IsShiftAvailable =>
            SystemInfo.supportsComputeShaders
            && SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGBHalf)
            && Compute != null;

        // ── 編集の準備 ──

        /// <summary>
        /// 編集の選択マスク（島モードは島、色モードは種色との距離＋スコープ）と統計を用意する。
        /// どちらも元テクスチャ基準で、MaskCache に載せて使い回す。
        /// users はそのテクスチャをメインに持つ全スロットの (メッシュ, サブメッシュ, Tiling, Offset)（全チャート被覆 A と、
        /// 種の Tiling/Offset の引き当てに使う）。size は作業解像度（長辺の上限、0 = 縮小しない）。
        /// fromExport は書き出しで作るとき true（MaskCache.RemoveExportMasks で書き出しの後に捨てる）。
        /// 追加の種（edit.extraSeeds）があれば、種ごとに従来の方法でマスクを作って最大値で合成した 1 枚にする
        /// （色モードは種ごとにその種の色で選ぶ。共有の種色 hasSeedOklab の編集は主種だけ）。
        /// 種ごとに色を揃える（edit.perSeedStats）なら、種ごとのマスクとその統計を部分（EditJob.parts）として残し、
        /// 合成したマスクは別の RT に作る。揃えない・種が 1 つなら部分は合成マスクと同じ 1 つ。
        /// 種の Renderer・メッシュが無い、メッシュが読めない、GPU が使えない等で主種のマスクが作れなければ null
        /// （追加の種で作れないものは飛ばす）
        /// </summary>
        internal static EditJob PrepareJob(
            RecolorEdit edit,
            Texture2D sourceAsset,
            int size,
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users,
            bool fromExport = false,
            MaskContext context = null)
        {
            if (edit == null || sourceAsset == null) return null;
            if (edit.preset != null) return PreparePresetJob(edit, sourceAsset, size, users, fromExport);
            // 画像の資産が消えた画像入りの編集は何もしない（範囲の色変えに化けさせない）
            if (edit.HasMissingDecal) return null;
            // 共有の種色で選ぶ編集（アバター全体の連結）は種のメッシュを使わないので、種の Renderer が無くてもよい
            var seedMesh = RendererMeshAccess.GetSharedMesh(edit.seedRenderer);
            if (seedMesh == null && NeedsSeedRenderer(edit)) return null;

            int usersHash = UsersHash(seedMesh, users);
            var seeds = CollectSeeds(edit, seedMesh);
            // 追加の種のメッシュの形が変わったら別の鍵にする（主種のメッシュは usersHash に入っている）
            int foldedHash = FoldExtraSeedMeshes(usersHash, seeds);
            // 箱のドラッグ中は軽く作る（パーツごとの統計・スーパーサンプリングを掛けない）。書き出し・ビルドは常に仕上がりの品質で作るので、
            // ドラッグ中の印が残っていても見ない
            bool boxDragging = BoxDragState.Selection.IsFor(edit) && !fromExport;
            // 「箱の中」は箱と位置マップ（姿勢・除外リスト）で範囲が決まるので鍵に畳み込む
            if (edit.mode == SelectionMode.Box) foldedHash = FoldBox(foldedHash, edit, sourceAsset, context, boxDragging);
            // 「元のグラデーションを打ち消す」は帯の統計を部分に持つので、向きと位置（姿勢）を鍵に畳み込む
            if (edit.flattenBase) foldedHash = FoldFlatten(foldedHash, edit, sourceAsset, context);
            // なぞって調整（パーツモードだけ）。なぞっている間は手元の画像を番号で区別する
            var paintAdjust = UsesPaintAdjust(edit) ? PaintAdjustStore.Get(edit) : null;
            if (paintAdjust != null) foldedHash = FoldPaintAdjust(foldedHash, edit);
            // 「画像を入れる」の画像と箱は選択マスクの鍵に入れない（層は DecalLayerCache に別に持つ。箱を動かしても選択マスクを作り直さない）
            var key = new MaskCache.Key(edit, sourceAsset, size, foldedHash, fromExport);
            if (MaskCache.TryGet(key, out var cachedMask, out var cachedParts))
            {
                return WithMatch(
                    WithDecalLayer(NewJob(edit, cachedMask, cachedParts, null), sourceAsset, size, fromExport, context, key),
                    sourceAsset, size, users);
            }

            // マスクの大きさは作業 RT と揃える
            var source = CreateSourceWorkTexture(sourceAsset, size);
            if (source == null) return null;
            // 種ごとに色を揃えるなら種ごとのマスクを残す（合成は最後に別の RT へ）。揃えないなら 1 枚へ順に合成する
            // 画像入りなら統計は画像から取るので、種ごとの部分は要らない（部分は常に合成マスク 1 つ）
            bool perSeed = edit.perSeedStats && seeds.Count > 1 && !edit.HasDecal && !edit.wholeTexture;
            var seedMasks = new List<RenderTexture>();
            // 種ごとのマスクの 0 でない範囲（統計の読み戻しをそこだけにする。分からなければ null＝全体）。seedMasks と同じ並び
            var seedBounds = new List<RectInt?>();
            RenderTexture mask = null;
            try
            {
                // 全チャート被覆 A はマスク（＝作業 RT）と同じ大きさで作る（縁を画素単位で揃える）。
                // 読み取り不可のメッシュの件数は Inspector 側で警告するのでここでは使わない
                var coverage = users != null
                    ? CoverageMask.GetOrBuild(sourceAsset, users, source.width, source.height, out _)
                    : null;

                if (edit.wholeTexture)
                {
                    // テクスチャ全体（「テクスチャの残りを選択」）: モードに関係なく、そのテクスチャを使う全メッシュの UV が覆う所すべて
                    mask = BuildWholeTextureMask(source, coverage, edit.padding);
                    if (mask == null) return null;
                }
                else if (edit.mode == SelectionMode.Box)
                {
                    // 箱の中: 種は使わない（クリック位置はテクスチャの特定と「元の色」のためだけ）。
                    // 「パーツごとに色を揃える」なら箱マスクをパーツ（チャート）ごとに分けて、パーツ複数選択と同じく部分ごとの統計にする
                    mask = BuildBoxMask(edit, sourceAsset, source, context, coverage, boxDragging);
                    if (mask == null) return null;
                    // パーツごとの統計は重いので、箱のドラッグ中は掛けない（離したときに掛ける。ユーザー要望 2026-09-29）
                    // 画像入りなら統計は画像から取るので、パーツごとにも分けない（種ごとの部分と同じ理由）
                    if (edit.boxPerPartStats && !edit.HasDecal && !boxDragging)
                    {
                        var partMasks = SplitBoxMaskByChart(mask, users, source, coverage, edit);
                        if (partMasks.Count > 1)
                        {
                            seedMasks.AddRange(partMasks);
                            foreach (var _ in partMasks) seedBounds.Add(null);
                            MaskTextures.Destroy(mask);
                            mask = null;
                        }
                        else
                        {
                            foreach (var partMask in partMasks) MaskTextures.Destroy(partMask);
                        }
                    }
                }
                else if (edit.mode == SelectionMode.Island && !perSeed && seeds.Count > 1)
                {
                    // パーツを合成するだけなら、同じメッシュ・サブメッシュのパーツをまとめて 1 回で描く
                    // （種ごとに作ると、［テクスチャの残りを選択］で全パーツを足した編集で数百回の GPU 処理と読み戻しになる）
                    mask = BuildIslandUnion(seeds, users, source, coverage, edit.padding, edit.cleanupRadius, raw: paintAdjust != null);
                    if (mask == null) return null;
                    if (paintAdjust != null) FinishWithPaintAdjust(mask, paintAdjust, coverage, edit.padding, edit.paintEdgeOffset, add: true);
                }
                else
                for (int i = 0; i < seeds.Count; i++)
                {
                    var seed = seeds[i];
                    FindSeedTransform(users, seed.mesh, seed.submesh, out var uvScale, out var uvOffset);
                    RectInt? bounds = null;
                    RenderTexture seedMask;
                    if (edit.mode == SelectionMode.Color)
                    {
                        seedMask = BuildColorMask(edit, seed, source, uvScale, uvOffset, coverage, usersHash);
                    }
                    else
                    {
                        seedMask = BuildIslandMask(seed, source, uvScale, uvOffset, coverage, edit.padding, edit.cleanupRadius, out var islandBounds,
                            raw: paintAdjust != null);
                        bounds = islandBounds;
                        if (seedMask != null && paintAdjust != null)
                        {
                            // 種ごとに揃えるなら、足した所は種のマスクに入れず別の部分にする（同じ画素を 2 つの部分で二重に変えない）
                            FinishWithPaintAdjust(seedMask, paintAdjust, coverage, edit.padding, edit.paintEdgeOffset, add: !perSeed);
                            // 足した所は種の範囲の外にもあるので、読み戻しの範囲で絞らない
                            bounds = null;
                        }
                    }
                    if (seedMask == null)
                    {
                        // 主種のマスクが作れなければ従来どおり反映しない。追加の種は飛ばす
                        if (i == 0) return null;
                        continue;
                    }
                    if (perSeed)
                    {
                        seedMasks.Add(seedMask);
                        seedBounds.Add(bounds);
                        continue;
                    }
                    if (mask == null)
                    {
                        mask = seedMask;
                        continue;
                    }
                    // 種ごとのマスクは同じ大きさ（作業 RT）なので、画素ごとの最大値で合成する
                    try
                    {
                        Morphology.Max(mask, seedMask);
                    }
                    finally
                    {
                        MaskTextures.Destroy(seedMask);
                    }
                }

                if (perSeed && paintAdjust != null && seedMasks.Count > 0)
                {
                    var added = BuildPaintAddedPart(paintAdjust, seedMasks, coverage, edit.padding, edit.paintEdgeOffset);
                    if (added != null)
                    {
                        seedMasks.Add(added);
                        seedBounds.Add(null);
                    }
                }

                // 統計は色を変える前の作業 RT から取る（スライダーで揺れない）。
                // 画像入りの統計（画像から取る）は WithDecalLayer が層と一緒に別に取る
                var statsSource = source;
                List<EditJob.Part> parts;
                if (seedMasks.Count == 1)
                {
                    // 追加の種がすべて作れなかった: 種が 1 つのときと同じにする
                    mask = seedMasks[0];
                    seedMasks.Clear();
                    seedBounds.Clear();
                }
                if (seedMasks.Count > 1)
                {
                    // 種ごとに統計を取り、合成マスク（最大値）は別の RT に作る
                    var first = seedMasks[0];
                    mask = MaskTextures.Create(first.width, first.height, "ClickRecolor_CombinedMask");
                    Graphics.CopyTexture(first, mask);
                    for (int i = 1; i < seedMasks.Count; i++) Morphology.Max(mask, seedMasks[i]);
                    // 色の読み戻しは 1 回にまとめ、マスクは種ごとの範囲だけ読む（1 つずつ Compute するのと同じ結果）
                    var partStats = SelectionStats.ComputeParts(statsSource, seedMasks, seedBounds);
                    // 部分は順に前の部分の結果の上に掛かる（ApplyJobs）。重なる所（同じ UV を使う別のパーツを両方種にしたとき等）を残すと
                    // 色変えが 2 回掛かるので、後の部分から先の部分の範囲を引いて、重なりは先の部分だけで変換する。統計は引く前の範囲で取ってある
                    SubtractEarlierParts(seedMasks);
                    parts = new List<EditJob.Part>(seedMasks.Count);
                    for (int i = 0; i < seedMasks.Count; i++)
                    {
                        parts.Add(new EditJob.Part { mask = seedMasks[i], stats = partStats[i] });
                    }
                }
                else
                {
                    if (mask == null) return null;
                    parts = new List<EditJob.Part> { new EditJob.Part { mask = mask, stats = SelectionStats.Compute(statsSource, mask) } };
                }

                if (edit.flattenBase) AttachBandStats(edit, sourceAsset, statsSource, context, parts);

                MaskCache.Add(key, mask, parts);
                var job = NewJob(edit, mask, parts, null);
                // 所有権はキャッシュへ移った
                mask = null;
                seedMasks.Clear();
                return WithMatch(WithDecalLayer(job, sourceAsset, size, fromExport, context, key), sourceAsset, size, users);
            }
            finally
            {
                if (mask != null) MaskTextures.Destroy(mask);
                foreach (var seedMask in seedMasks) MaskTextures.Destroy(seedMask);
                DestroyWorkTexture(source);
            }
        }

        /// <summary>
        /// プリセットの編集の運び役（edit.preset あり）の Job: 範囲（preset の targets の Renderer のうち sourceAsset を使う所）の画素を枠の地図に振り分け、
        /// 画素のある枠ごとに部分（地図＋枠の番号＋統計）を作る。合成マスクはどれかの枠に入る所。
        /// 地図と統計は種・範囲・測り方で決まり、枠の色は鍵に入れない（色だけ変えても作り直さない）。
        /// 画像・お手本合わせは持たない（WithDecalLayer・WithMatch は通さない）。
        /// 範囲の Renderer が無い・GPU が使えない・どの枠にも画素が無ければ null
        /// </summary>
        private static EditJob PreparePresetJob(
            RecolorEdit edit, Texture2D sourceAsset, int size,
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users, bool fromExport)
        {
            var preset = edit.preset;
            var rangeUsers = NDMF.RecolorPreview.CollectUsers(Preset.PresetCarriers.RangeRenderers(preset), sourceAsset);
            if (rangeUsers.Count == 0) return null;
            // 利用者が渡されないときは範囲だけを全体とみなす（すき間へ広げる先が範囲のパーツの周りだけになる）
            var allUsers = users != null && users.Count > 0 ? users : rangeUsers;

            int foldedHash;
            unchecked
            {
                foldedHash = UsersHash(null, allUsers);
                foldedHash = foldedHash * 31 + UsersHash(null, rangeUsers);
                foldedHash = Preset.PresetCarriers.ShapeHash(foldedHash, preset);
            }
            var key = new MaskCache.Key(edit, sourceAsset, size, foldedHash, fromExport);
            if (MaskCache.TryGet(key, out var cachedMask, out var cachedParts)) return NewJob(edit, cachedMask, cachedParts, null);
            if (!Preset.PresetLabels.IsAvailable) return null;

            var source = CreateSourceWorkTexture(sourceAsset, size);
            if (source == null) return null;
            RenderTexture rangeCoverage = null, anchors = null, labels = null, islands = null, combined = null;
            var slotMasks = new List<RenderTexture>();
            try
            {
                var fullCoverage = CoverageMask.GetOrBuild(sourceAsset, allUsers, source.width, source.height, out _);
                if (fullCoverage == null) return null;
                // 範囲の被覆はキャッシュに入れない: CoverageMask のキャッシュは同じテクスチャ・大きさの別の利用者の組を捨てるので、
                // 入れると今取った全体の被覆を壊す。作るのは地図を作り直すときだけ
                rangeCoverage = CoverageMask.Build(rangeUsers, source.width, source.height);
                if (rangeCoverage == null) return null;
                anchors = BuildPresetAnchors(source, rangeCoverage, rangeUsers, preset);
                labels = Preset.PresetLabels.Build(source, rangeCoverage, fullCoverage, anchors, preset);
                if (labels == null) return null;
                islands = Preset.PresetLabels.BuildIslands(labels.width, labels.height, Preset.PresetCarriers.RangeRenderers(preset), rangeUsers, preset);

                combined = MaskTextures.Create(labels.width, labels.height, "ClickRecolor_PresetMask");
                Preset.PresetLabels.Extract(labels, -1, combined);
                var slots = UsedSlots(preset);
                foreach (int slot in slots)
                {
                    var slotMask = MaskTextures.Create(labels.width, labels.height, "ClickRecolor_PresetSlot");
                    slotMasks.Add(slotMask);
                    Preset.PresetLabels.Extract(labels, slot, slotMask);
                }
                var stats = slotMasks.Count > 0 ? SelectionStats.ComputeParts(source, slotMasks, null) : new Stats[0];
                var parts = new List<EditJob.Part>(slots.Count);
                for (int i = 0; i < slots.Count; i++)
                {
                    if (stats[i].count == 0) continue;
                    parts.Add(new EditJob.Part { labels = labels, islands = islands, slot = slots[i], stats = stats[i] });
                }
                if (parts.Count == 0) return null;

                MaskCache.Add(key, combined, parts);
                var job = NewJob(edit, combined, parts, null);
                // 所有権はキャッシュへ移った
                combined = null;
                labels = null;
                islands = null;
                return job;
            }
            finally
            {
                foreach (var slotMask in slotMasks) MaskTextures.Destroy(slotMask);
                MaskTextures.Destroy(rangeCoverage);
                MaskTextures.Destroy(anchors);
                MaskTextures.Destroy(labels);
                MaskTextures.Destroy(islands);
                MaskTextures.Destroy(combined);
                DestroyWorkTexture(source);
            }
        }

        /// <summary>
        /// 島の基準の種の地図（PresetLabels.BuildAnchors）。種の地図は数え終わったら捨てる。
        /// 作れなければ null（島ごとの置き換えをせず、色だけで枠を分けた地図になる）
        /// </summary>
        private static RenderTexture BuildPresetAnchors(
            RenderTexture source, RenderTexture rangeCoverage,
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> rangeUsers, RecolorPresetEdit preset)
        {
            var seedMap = Preset.PresetLabels.BuildSeedMap(source, rangeCoverage, preset);
            try
            {
                return Preset.PresetLabels.BuildAnchors(seedMap, rangeUsers, preset);
            }
            finally
            {
                MaskTextures.Destroy(seedMap);
            }
        }

        /// <summary>地図に現れうる枠の番号（使う種 MaxSeeds 個の枠のうち 0〜MaxSlots−1 のもの。小さい順・重複なし）</summary>
        private static List<int> UsedSlots(RecolorPresetEdit preset)
        {
            var used = new SortedSet<int>();
            if (preset.seeds != null && preset.seedSlots != null)
            {
                int count = Mathf.Min(preset.seeds.Count, preset.seedSlots.Count, RecolorPresetEdit.MaxSeeds);
                for (int i = 0; i < count; i++)
                {
                    int slot = preset.seedSlots[i];
                    if (slot >= 0 && slot < RecolorPresetEdit.MaxSlots) used.Add(slot);
                }
            }
            return new List<int>(used);
        }

        /// <summary>
        /// 画像入り（HasDecal）の編集なら、デカール層とその統計（層 ∩ 選択マスク）を DecalLayerCache から取り（無ければ作り）、
        /// 部分を「合成マスク 1 つ＋層の統計」にした Job を返す（MaskCache の部分の一覧は書き換えない）。画像なしなら job のまま。
        /// 層の大きさは選択マスク（＝作業 RT）と同じ。画像の箱のドラッグ中（BoxDragState.Decal.IsActive）は長辺 DecalLayerCache.DragMaxSize 以下に縮める
        /// （層は正規化座標で引くので小さくても合成できる。離したら鍵が変わってフル解像度で作り直す）。
        /// 層が作れなければ decal は null のまま（その編集は IsActive で素通し）
        /// </summary>
        private static EditJob WithDecalLayer(
            EditJob job, Texture2D sourceAsset, int size, bool fromExport, MaskContext context, in MaskCache.Key maskKey)
        {
            var edit = job.edit;
            if (!edit.HasDecal || job.mask == null) return job;
            // 重ね貼りの編集は画像を元テクスチャに焼き込まないので、デカール層を作らない（画像は DecalImageBuilder が画像の空間に作る）
            if (IsOverlay(edit, context))
            {
                job.overlay = true;
                return job;
            }
            var mask = job.mask;
            int width = mask.width, height = mask.height;
            // 書き出し・ビルドはドラッグ中のフラグが立っていても低解像度の層を焼かない（FoldDecal の鍵も同じ条件）
            bool dragging = BoxDragState.Decal.IsFor(edit) && !fromExport;
            if (dragging) ScaleToFit(mask.width, mask.height, DecalLayerCache.DragMaxSize, out width, out height);

            // 統計は層 ∩ 選択マスクから取るので、選択が変われば層の統計も変わる: 選択マスクの鍵も畳み込む
            var decalKey = new DecalLayerCache.Key(
                edit.id, sourceAsset.GetInstanceID(), size, fromExport, FoldDecal(maskKey.GetHashCode(), edit, sourceAsset, context, fromExport));
            RenderTexture Build(out Stats stats, out BandStats bands)
            {
                stats = default;
                bands = null;
                // 画像の縁の 2 倍スーパーサンプリングはドラッグ中（低解像度の層）は掛けない（書き出しは常に掛ける）
                var built = BuildDecalLayer(edit, sourceAsset, width, height, context, supersample: !dragging, selectionMask: mask);
                if (built == null) return null;
                try
                {
                    // ドラッグ中は箱が動くたびに統計の読み戻し（GPU→CPU）をしない: 直前にフル解像度で取った統計を使い回す
                    // （離したら鍵が変わって取り直す。レビュー指摘 2026-10-04）
                    if (dragging && s_lastDecalStats.TryGetValue(edit.id, out var last) && last.flattenBase == edit.flattenBase)
                    {
                        stats = last.stats;
                        bands = last.bands;
                        return built;
                    }
                    // 色の設定は画像に掛かるので、統計は画像（デカール層）から取る。層とマスクの大きさは違ってよい（同じ大きさに縮めて読み戻す）
                    var parts = new List<EditJob.Part> { new EditJob.Part { mask = mask, stats = SelectionStats.Compute(built, mask) } };
                    if (edit.flattenBase) AttachBandStats(edit, sourceAsset, built, context, parts);
                    stats = parts[0].stats;
                    bands = parts[0].bands;
                    if (!dragging && !fromExport) s_lastDecalStats[edit.id] = (stats, bands, edit.flattenBase);
                    return built;
                }
                catch
                {
                    DestroyWorkTexture(built);
                    throw;
                }
            }
            var layer = DecalLayerCache.GetOrBuild(decalKey, Build, out var layerStats, out var layerBands);
            if (layer == null) return job;
            return NewJob(edit, mask, new List<EditJob.Part> { new EditJob.Part { mask = mask, stats = layerStats, bands = layerBands } }, layer);
        }

        /// <summary>
        /// お手本に合わせる編集なら、対象テクスチャの統計（MatchTargetProfile）と編集の控え（matchProfileData）から写し方を付ける。
        /// 画像入りの編集には付けない（画像を入れるとは組み合わせない）。控えが無い・読めない・統計が取れなければ付けない（素通し）
        /// </summary>
        private static EditJob WithMatch(
            EditJob job, Texture2D sourceAsset, int size,
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users)
        {
            var edit = job?.edit;
            if (edit == null || !edit.matchEnabled || edit.HasDecal) return job;
            if (!MatchProfile.TryParse(edit.matchProfileData, out var reference)) return job;
            var target = MatchTargetProfile(sourceAsset, size, users);
            if (MatchParams.TryBuild(target, reference, edit, out var p)) job.match = p;
            return job;
        }

        /// <summary>
        /// お手本に合わせるの統計を読み戻す大きさ（長辺）。時間の大半は読み戻しと CPU の集計で、512 だと 1 回 70ms を超える。
        /// 分位点 7 個と帯 16 本は 256 でも 512 とほぼ同じ値になる（実測: 分位点の差 0.003）
        /// </summary>
        internal const int MatchReadbackSize = 256;

        private static readonly Dictionary<(int texture, Hash128 contents, int users, int size), MatchProfile> s_matchTargets =
            new Dictionary<(int, Hash128, int, int), MatchProfile>();
        private const int MaxMatchTargets = 32;

        /// <summary>
        /// テクスチャの「髪全体」の統計: users（そのテクスチャを使う全メッシュ）が UV 上で覆う所の、元テクスチャの色。
        /// テクスチャ・中身・利用者・作業サイズごとに覚えておく（スライダーで変わらない）。作れなければ null
        /// </summary>
        internal static MatchProfile MatchTargetProfile(
            Texture2D sourceAsset, int size, IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users)
        {
            if (sourceAsset == null || users == null || users.Count == 0) return null;
            var key = (sourceAsset.GetInstanceID(), sourceAsset.imageContentsHash, UsersHash(null, users), size);
            if (s_matchTargets.TryGetValue(key, out var cached)) return cached;
            var profile = MeasureCoverage(sourceAsset, sourceAsset, size, users);
            if (profile == null) return null;
            if (s_matchTargets.Count >= MaxMatchTargets) s_matchTargets.Clear();
            s_matchTargets[key] = profile;
            return profile;
        }

        /// <summary>
        /// colorSource（線形にして読む。Run の結果 RT でもよい）のうち、texture を使う users が UV 上で覆う所の色の統計。
        /// 被覆は colorSource と同じ大きさで texture について作る。読めなければ null
        /// </summary>
        internal static MatchProfile MeasureCoverage(
            Texture colorSource, Texture2D texture, int size,
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users, int readbackSize = MatchReadbackSize)
        {
            if (colorSource == null || texture == null || users == null || users.Count == 0) return null;
            RenderTexture work = colorSource as RenderTexture;
            bool owned = false;
            if (work == null)
            {
                work = colorSource is Texture2D asset && asset == texture
                    ? CreateSourceWorkTexture(texture, size)
                    : CreateBaseWorkTexture(colorSource, texture, size);
                owned = true;
            }
            if (work == null) return null;
            try
            {
                var coverage = CoverageMask.GetOrBuild(texture, users, work.width, work.height, out _);
                if (coverage == null) return null;
                return MatchProfile.FromOklab(SelectionStats.ReadbackOklab(work, coverage, readbackSize));
            }
            finally
            {
                if (owned) DestroyWorkTexture(work);
            }
        }

        /// <summary>
        /// texture を長辺 size 以下の作業 RT（線形）にし、users が UV 上で覆う所の画素の Oklab を読む。
        /// users はテクスチャの利用者の一部でよい（被覆はキャッシュしない）。読めなければ null
        /// </summary>
        internal static List<Vector3> ReadCoveredOklab(
            Texture2D texture, int size, IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users)
        {
            if (texture == null || size <= 0 || users == null || users.Count == 0) return null;
            var work = CreateSourceWorkTexture(texture, size);
            if (work == null) return null;
            RenderTexture coverage = null;
            try
            {
                // GetOrBuild は同じテクスチャ・大きさの別の利用者の組を捨てるので、利用者の一部で引くとプレビューが使う全体の被覆を壊す
                coverage = CoverageMask.Build(users, work.width, work.height);
                if (coverage == null) return null;
                return SelectionStats.ReadbackOklab(work, coverage, 0);
            }
            finally
            {
                MaskTextures.Destroy(coverage);
                DestroyWorkTexture(work);
            }
        }

        /// <summary>
        /// プリセットの編集 preset の種の地図（PresetLabels.BuildSeedMap）を、texture を長辺 size 以下にした作業 RT で作って読み戻す。
        /// 値は種の番号（範囲 rangeUsers の外・どの種からも遠い画素は PresetLabels.NoSeed）、y = 0 が下。作れなければ null
        /// </summary>
        internal static byte[] ReadPresetSeedMap(Texture2D texture, int size,
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> rangeUsers, RecolorPresetEdit preset,
            out int width, out int height)
        {
            width = height = 0;
            if (texture == null || size <= 0 || rangeUsers == null || rangeUsers.Count == 0 || preset == null) return null;
            var work = CreateSourceWorkTexture(texture, size);
            if (work == null) return null;
            RenderTexture coverage = null, seedMap = null;
            try
            {
                // ReadCoveredOklab と同じく被覆はキャッシュに入れない（プレビューの全体の被覆を壊さないため）
                coverage = CoverageMask.Build(rangeUsers, work.width, work.height);
                if (coverage == null) return null;
                seedMap = Preset.PresetLabels.BuildSeedMap(work, coverage, preset);
                if (seedMap == null) return null;
                width = seedMap.width;
                height = seedMap.height;
                return FloodFill.ReadR8(seedMap);
            }
            finally
            {
                MaskTextures.Destroy(seedMap);
                MaskTextures.Destroy(coverage);
                DestroyWorkTexture(work);
            }
        }

        /// <summary>
        /// 編集 id → 最後にフル解像度の層から取った統計（画像の箱のドラッグ中に使い回す）。プレビュー専用の近似なので、ドメインリロードで消えてよい
        /// </summary>
        private static readonly Dictionary<string, (Stats stats, BandStats bands, bool flattenBase)> s_lastDecalStats =
            new Dictionary<string, (Stats, BandStats, bool)>();

        /// <summary>
        /// 重ね貼りで貼る編集か（対象ルートの属するアバターから編集を持つ ClickRecolor を探し、DecalOverlayMaterial.UseOverlay を見る）。
        /// 文脈が無ければ重ね貼りの判定ができないので false（従来どおり焼き込み）
        /// </summary>
        private static bool IsOverlay(RecolorEdit edit, MaskContext context)
        {
            if (context == null || context.root == null) return false;
            // 基準は MaskContext の root（そのテクスチャに最初に効くコンポーネント）でなく編集を持つコンポーネント（全呼び手で判定を揃える）
            var owner = Decal.DecalOverlayMaterial.FindOwner(edit, context.root);
            return owner != null && Decal.DecalOverlayMaterial.UseOverlay(owner, edit);
        }

        /// <summary>合成マスクと部分（とデカール層）から EditJob を作る（stats は互換のため先頭の部分の統計）</summary>
        private static EditJob NewJob(RecolorEdit edit, RenderTexture mask, IReadOnlyList<EditJob.Part> parts, RenderTexture decal)
        {
            return new EditJob
            {
                edit = edit,
                mask = mask,
                stats = parts != null && parts.Count > 0 ? parts[0].stats : default,
                parts = parts,
                decal = decal,
            };
        }

        /// <summary>masks[i]（i ≥ 1）から masks[0..i−1] の範囲を引く（masks[i] × (1 − それまでの最大値)）。同じ大きさであること</summary>
        private static void SubtractEarlierParts(List<RenderTexture> masks)
        {
            if (masks == null || masks.Count < 2) return;
            var covered = MaskTextures.Create(masks[0].width, masks[0].height, "ClickRecolor_PartsCovered");
            try
            {
                Graphics.CopyTexture(masks[0], covered);
                for (int i = 1; i < masks.Count; i++)
                {
                    var original = MaskTextures.Create(masks[i].width, masks[i].height, "ClickRecolor_PartOriginal");
                    try
                    {
                        Graphics.CopyTexture(masks[i], original);
                        Morphology.Subtract(masks[i], covered);
                        Morphology.Max(covered, original);
                    }
                    finally
                    {
                        MaskTextures.Destroy(original);
                    }
                }
            }
            finally
            {
                MaskTextures.Destroy(covered);
            }
        }

        /// <summary>
        /// 連結（groupId）の全メンバーで明るさの統計を共有する編集か: 連結あり・各点の色を揃えない（perSeedStats = false）・目標色あり。
        /// 目標色が未設定の編集（ハイライト中だけプレビューに入る）は、ビルドと結果を揃えるため共有に入れない。
        /// 画像入り（HasDecal）の編集も共有に入れない: 色の設定は範囲でなく画像に掛かり、明るさの統計は画像から取るので、連結の他のメンバーの範囲と混ぜると結果がずれる
        /// </summary>
        internal static bool SharesGroupStats(RecolorEdit edit) =>
            edit != null && !string.IsNullOrEmpty(edit.groupId) && !edit.perSeedStats && edit.hasTarget && !edit.HasDecal
            // プリセットの部分はマスクを持たず地図で範囲を持つので、部分を作り直す共有には入れない（運び役は groupId を持たないが、持たせたときの守り）
            && edit.preset == null;

        /// <summary>
        /// 連結の統計を共有する: SharesGroupStats の編集の Job を groupId ごとに集め、全部の部分の統計を SelectionStats.Merge で
        /// 1 つにまとめて、その連結の全 Job の部分（と stats）に上書きする。黒い髪と白い髪を一緒に色変えしても、
        /// 黒は暗いまま・白は明るいままで同じ色相になる（メンバーごとに目標の明るさ範囲いっぱいへ写さない）。
        /// 部分の一覧は新しい一覧に差し替える（PrepareJob が返す一覧は MaskCache の持ち物なので書き換えない）。
        /// 使い方: 全テクスチャの PrepareJob を済ませてから、Run の前に全 Job を渡して 1 回呼ぶ。
        /// Job が 1 つだけの連結は変えない
        /// </summary>
        internal static void ShareGroupStats(IReadOnlyList<EditJob> jobs)
        {
            if (jobs == null) return;
            var groups = new Dictionary<string, List<EditJob>>();
            foreach (var job in jobs)
            {
                if (job == null || !SharesGroupStats(job.edit)) continue;
                if (!groups.TryGetValue(job.edit.groupId, out var members))
                {
                    members = new List<EditJob>();
                    groups.Add(job.edit.groupId, members);
                }
                // 同じ Job が二重に渡されても 1 回だけ数える
                if (!members.Contains(job)) members.Add(job);
            }

            var all = new List<Stats>();
            foreach (var members in groups.Values)
            {
                if (members.Count < 2) continue;
                all.Clear();
                foreach (var job in members)
                {
                    foreach (var part in job.ShiftParts) all.Add(part.stats);
                }
                var merged = SelectionStats.Merge(all);
                foreach (var job in members)
                {
                    var source = job.ShiftParts;
                    var parts = new List<EditJob.Part>(source.Count);
                    foreach (var part in source) parts.Add(new EditJob.Part { mask = part.mask, stats = merged, bands = part.bands });
                    job.parts = parts;
                    job.stats = merged;
                }
            }
        }

        /// <summary>
        /// 土台 baseTexture（または色調補正 colorAdjust を焼き込んだ元テクスチャ）の上に掛けるための Job の一覧:
        /// 範囲マスクはそのまま、各部分の明るさの統計（と帯の統計）を土台から取り直した新しい Job。
        /// 統計を元テクスチャのままにすると、土台で明るさが変わっていたとき陰影の写し方がずれる。
        /// 画像入り（統計は画像から取る）・重ね貼り（テクスチャを変えない）の Job は元のまま。PrepareJob が返した Job と部分の一覧は
        /// MaskCache の持ち物なので書き換えない。baseTexture が null なら jobs をそのまま返す。
        /// 連結の統計を共有するなら、この後で ShareGroupStats に渡す
        /// </summary>
        internal static List<EditJob> RebaseStats(
            IReadOnlyList<EditJob> jobs, Texture baseTexture, Texture2D sourceAsset, int size, MaskContext context = null,
            LilColorAdjust colorAdjust = null)
        {
            var result = new List<EditJob>(jobs?.Count ?? 0);
            if (jobs == null) return result;
            if (baseTexture == null && colorAdjust == null || sourceAsset == null)
            {
                result.AddRange(jobs);
                return result;
            }

            RenderTexture work = null;
            try
            {
                foreach (var job in jobs)
                {
                    if (job == null) continue;
                    // プリセットの部分はマスクを持たず地図で範囲を持つので、マスクから統計を取り直せない。土台の上でどう見えるかは決めていないので元のまま
                    if (job.edit == null || job.decal != null || job.overlay || job.edit.preset != null)
                    {
                        result.Add(job);
                        continue;
                    }
                    work ??= baseTexture != null
                        ? CreateBaseWorkTexture(baseTexture, sourceAsset, size)
                        : ApplyLilColorAdjust(CreateSourceWorkTexture(sourceAsset, size), colorAdjust, sourceAsset, useMipMap: false);
                    if (work == null)
                    {
                        result.Add(job);
                        continue;
                    }

                    var source = job.ShiftParts;
                    var masks = new List<RenderTexture>(source.Count);
                    foreach (var part in source) masks.Add(part.mask);
                    var stats = masks.Count == 1
                        ? new[] { SelectionStats.Compute(work, masks[0]) }
                        : SelectionStats.ComputeParts(work, masks, null);
                    var parts = new List<EditJob.Part>(source.Count);
                    for (int i = 0; i < source.Count; i++)
                    {
                        parts.Add(new EditJob.Part { mask = source[i].mask, stats = stats[i], bands = source[i].bands });
                    }
                    if (job.edit.flattenBase) AttachBandStats(job.edit, sourceAsset, work, context, parts);
                    result.Add(new EditJob
                    {
                        edit = job.edit,
                        mask = job.mask,
                        stats = parts[0].stats,
                        parts = parts,
                        decal = job.decal,
                        overlay = job.overlay,
                        match = job.match,
                    });
                }
            }
            finally
            {
                DestroyWorkTexture(work);
            }
            return result;
        }

        /// <summary>
        /// マスクを作るのに種の Renderer（メッシュ）が要るか。色モード・アバター全体・共有の種色あり（hasSeedOklab）の編集だけは要らない
        /// （種色は保存済み、範囲は色だけで選ぶ）。それ以外で種の Renderer が消えていたら、その編集は反映できない
        /// </summary>
        /// <summary>
        /// クリックしたパーツ（種の Renderer）が削除などで無くなり、反映できない編集か。
        /// 自動では消さない（GameObject の削除を Undo したときに編集ごと戻せるように）。Inspector で印と一括削除を出す
        /// </summary>
        internal static bool IsSeedMissing(RecolorEdit edit) =>
            edit != null && edit.seedRenderer == null && NeedsSeedRenderer(edit);

        internal static bool NeedsSeedRenderer(RecolorEdit edit)
        {
            if (edit == null) return true;
            // 運び役は種のメッシュを使わず、適用先の Renderer の被覆と枠の地図で選ぶ（PreparePresetJob）
            if (edit.preset != null) return false;
            return !(edit.mode == SelectionMode.Color && edit.scope == ColorScope.WholeAvatar && edit.hasSeedOklab);
        }

        /// <summary>
        /// asset の作業 RT（長辺 size 以下・線形）を作り、uv（Tiling/Offset 適用後、0..1）の 5×5 近傍の種色（Oklab）を取る。
        /// 色マスクが作業 RT から種色を取るのと同じ取り方（BuildColorMask）。読めなければ false
        /// </summary>
        internal static bool TrySampleSeedOklab(Texture2D asset, int size, Vector2 uv, out Vector3 oklab)
        {
            oklab = default;
            if (asset == null) return false;
            var source = CreateSourceWorkTexture(asset, size);
            if (source == null) return false;
            try
            {
                oklab = SeedColorSampler.SampleOklab(source, ToSeedTexel(uv, source));
                return true;
            }
            finally
            {
                DestroyWorkTexture(source);
            }
        }

        /// <summary>マスクを作る種 1 つ（主種か追加の種）。mesh は共有の種色で選ぶ編集の主種だけ null のことがある</summary>
        private readonly struct SeedSpec
        {
            public readonly Mesh mesh;
            public readonly int submesh;
            public readonly int triangle;
            public readonly Vector2 uv;

            public SeedSpec(Mesh mesh, int submesh, int triangle, Vector2 uv)
            {
                this.mesh = mesh;
                this.submesh = submesh;
                this.triangle = triangle;
                this.uv = uv;
            }
        }

        /// <summary>
        /// マスクを作る種の一覧（先頭が主種、続いて追加の種）。共有の種色（hasSeedOklab。アバター全体の連結）の編集は主種だけ。
        /// Renderer・メッシュが無い追加の種は飛ばす（警告は 1 セッション 1 回）
        /// </summary>
        private static List<SeedSpec> CollectSeeds(RecolorEdit edit, Mesh seedMesh)
        {
            var seeds = new List<SeedSpec> { new SeedSpec(seedMesh, edit.seedSubmesh, edit.seedTriangle, edit.seedUv) };
            if (edit.hasSeedOklab || edit.extraSeeds == null) return seeds;
            foreach (var extra in edit.extraSeeds)
            {
                if (extra == null) continue;
                var mesh = RendererMeshAccess.GetSharedMesh(extra.renderer);
                if (mesh == null)
                {
                    if (!s_warnedMissingExtraSeed)
                    {
                        s_warnedMissingExtraSeed = true;
                        Debug.LogWarning("[Tocolo] 追加した種のRenderer（メッシュ）が見つからない編集があります。その種は範囲に入りません");
                    }
                    continue;
                }
                seeds.Add(new SeedSpec(mesh, extra.submesh, extra.triangle, extra.uv));
            }
            return seeds;
        }

        /// <summary>usersHash に追加の種（seeds[1..]）のメッシュ（InstanceID と形）を畳み込む。マスクの鍵に使う</summary>
        private static int FoldFlatten(int hash, RecolorEdit edit, Texture2D sourceAsset, MaskContext context)
        {
            unchecked
            {
                int h = hash * 31 + 7919;
                h = h * 31 + BandStats.AxisOf(edit).GetHashCode();
                h = h * 31 + (context != null ? PositionMap.ContextHash(context.root, context.renderers, sourceAsset) : 0);
                return h;
            }
        }

        /// <summary>
        /// 部分ごとに帯の統計（BandStats）を取って parts に入れる。位置マップが描けない（文脈が無い・compute が無い）ときは入れない
        /// （その場合は従来どおり全体 1 つの分布で写す）
        /// </summary>
        private static void AttachBandStats(
            RecolorEdit edit, Texture2D sourceAsset, RenderTexture source, MaskContext context, List<EditJob.Part> parts)
        {
            if (context == null || context.root == null || context.renderers == null) return;
            int fill = Mathf.Min(edit.padding + 2, PositionMap.MaxFillIterations);
            var positionMap = PositionMap.GetOrBuild(context.root, context.renderers, sourceAsset, source.width, source.height, fill);
            if (positionMap == null) return;
            var axis = BandStats.AxisOf(edit);
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                part.bands = BandStats.Compute(source, part.mask, positionMap, axis);
                parts[i] = part;
            }
        }

        /// <summary>「箱の中」の鍵: 箱の位置・回転・大きさ・ぼかしと、位置マップの中身を決める値（姿勢・除外後の Renderer）</summary>
        private static int FoldBox(int hash, RecolorEdit edit, Texture2D sourceAsset, MaskContext context, bool dragging)
        {
            unchecked
            {
                int h = hash;
                h = h * 31 + edit.boxPosition.GetHashCode();
                h = h * 31 + edit.boxRotation.GetHashCode();
                h = h * 31 + edit.boxSize.GetHashCode();
                h = h * 31 + (edit.boxPerPartStats && !dragging ? 1 : 0);
                h = h * 31 + (dragging ? 1 : 0); // ドラッグ中は等倍描画なので別の鍵
                h = h * 31 + (context != null ? PositionMap.ContextHash(context.root, context.RenderersWithoutExcluded(), sourceAsset) : 0);
                return h;
            }
        }

        /// <summary>
        /// 「箱の中」のマスク。除外リストの Renderer を外したスロットを UV 空間に描いて箱の内側を 1 にし、
        /// 島モードと同じくどのチャートにも属さない画素へだけ「はみ出し幅」ぶん広げて縁をならす。
        /// 文脈が無い・描くスロットが無い・シェーダーが無ければ null
        /// </summary>
        private static RenderTexture BuildBoxMask(
            RecolorEdit edit, Texture2D sourceAsset, RenderTexture source, MaskContext context, RenderTexture coverage, bool dragging)
        {
            if (context == null || context.root == null) return null;
            var renderers = context.RenderersWithoutExcluded();
            if (renderers == null || renderers.Count == 0) return null;
            var slots = PositionMap.CollectSlots(renderers, sourceAsset);
            if (slots.Count == 0) return null;
            // スーパーサンプリングは箱のドラッグ中は掛けず、離したときに掛ける（「箱の中の色を揃える」と同じ。ユーザー要望 2026-09-29）
            var mask = BoxMaskBuilder.Build(
                context.root, slots, source.width, source.height, edit.boxPosition, edit.boxRotation, edit.boxSize, edit.feather,
                supersample: !dragging);
            if (mask == null) return null;
            if (coverage != null)
            {
                // GPU の通常描画は三角形の縁の画素（中心が三角形の外）を塗り残すので、まずパーツの内側（被覆あり）へ 1 画素広げて縁を埋める
                // （実機 2026-09-29: UV の縁が元の色の線として残った）。その後は島モードと同じく空きへはみ出し幅ぶん広げる
                Morphology.DilateInto(mask, coverage, 1, invertAllowed: false);
                if (edit.padding > 0) Morphology.DilateInto(mask, coverage, edit.padding, invertAllowed: true);
                else if (edit.padding < 0) Morphology.Erode(mask, -edit.padding); // 負のはみ出し幅: 縁を削る
                Morphology.Blur1(mask, coverage, invertAllowed: true);
            }
            return mask;
        }

        /// <summary>
        /// 「画像を入れる」の層の鍵（DecalLayerCache.Key の decalHash）: 画像（インスタンスと中身）・比率を保つか・画像の箱の位置・回転・大きさと、
        /// 位置マップの中身を決める値（姿勢・除外後の Renderer）、画像の箱をドラッグ中か（層の大きさが変わる。書き出しは除く）。hash には選択マスクの鍵を渡す
        /// </summary>
        private static int FoldDecal(int hash, RecolorEdit edit, Texture2D sourceAsset, MaskContext context, bool fromExport)
        {
            unchecked
            {
                int h = hash;
                h = h * 31 + edit.decalTexture.GetInstanceID();
                // 画像を描き直して再インポートしたら作り直す
                h = h * 31 + edit.decalTexture.imageContentsHash.GetHashCode();
                h = h * 31 + (edit.decalKeepAspect ? 1 : 0);
                // シールは面に沿った展開、箱は平行投影で割り付ける（DecalLayerBuilder.Build の sticker）
                h = h * 31 + (edit.decalSticker ? 1 : 0);
                h = h * 31 + edit.decalBoxPosition.GetHashCode();
                h = h * 31 + edit.decalBoxRotation.GetHashCode();
                h = h * 31 + edit.decalBoxSize.GetHashCode();
                h = h * 31 + (context != null ? PositionMap.ContextHash(context.root, context.RenderersWithoutExcluded(), sourceAsset) : 0);
                // ドラッグ中は低解像度の層なので別の鍵（書き出しは低解像度にしないので畳まない。WithDecalLayer と同じ条件）
                h = h * 31 + (BoxDragState.Decal.IsFor(edit) && !fromExport ? 1 : 0);
                return h;
            }
        }

        /// <summary>
        /// 「画像を入れる」のデカール層（width×height。呼び出し側の所有、DestroyWorkTexture で破棄）。
        /// 箱の中のマスクと同じく、除外リストの Renderer を外したスロットに描く。文脈が無い・描くスロットが無い・シェーダーが無ければ null。
        /// supersample は画像の縁の 2 倍スーパーサンプリング（DecalLayerBuilder.Build）
        /// </summary>
        private static RenderTexture BuildDecalLayer(
            RecolorEdit edit, Texture2D sourceAsset, int width, int height, MaskContext context, bool supersample, RenderTexture selectionMask = null)
        {
            if (context == null || context.root == null) return null;
            var renderers = context.RenderersWithoutExcluded();
            if (renderers == null || renderers.Count == 0) return null;
            var slots = PositionMap.CollectSlots(renderers, sourceAsset);
            if (slots.Count == 0) return null;
            // シールは展開の種を選択範囲の三角形から選ぶ（画像の中心が範囲の外へ出ても範囲に画像が続くように）ので、選択マスクを CPU に読む
            byte[] maskBytes = edit.decalSticker && selectionMask != null ? ReadStickerMask(selectionMask) : null;
            return DecalLayerBuilder.Build(
                context.root, slots, width, height, edit.decalTexture,
                edit.decalBoxPosition, edit.decalBoxRotation, edit.decalBoxSize, edit.decalKeepAspect, supersample, edit.decalSticker ? edit : null,
                maskBytes, selectionMask != null ? selectionMask.width : 0, selectionMask != null ? selectionMask.height : 0);
        }

        /// <summary>シールの展開の種を選ぶための選択マスクの読み戻し（同じ RT なら使い回す。画像の箱をドラッグしている間も選択マスクは変わらない）</summary>
        private static int s_stickerMaskId;
        private static byte[] s_stickerMaskBytes;

        private static byte[] ReadStickerMask(RenderTexture mask)
        {
            if (s_stickerMaskBytes == null || mask.GetInstanceID() != s_stickerMaskId)
            {
                s_stickerMaskBytes = FloodFill.ReadR8(mask);
                s_stickerMaskId = mask.GetInstanceID();
            }
            return s_stickerMaskBytes;
        }

        /// <summary>
        /// 箱マスク boxMask をパーツ（UV のチャート）ごとに分ける。箱マスクを読み戻し、テクスチャの利用者の各チャートについて
        /// 三角形の UV 重心の画素が 0.5 を超えるものを「箱に入るパーツ」とし、そのパーツの島マスク（はみ出し幅つき）に箱マスクを掛けたものを部分にする。
        /// 返す RT は呼び出し側の所有。読み取り不可のメッシュのパーツは飛ばす
        /// </summary>
        private static List<RenderTexture> SplitBoxMaskByChart(
            RenderTexture boxMask,
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users,
            RenderTexture source, RenderTexture coverage, RecolorEdit edit)
        {
            var parts = new List<RenderTexture>();
            if (boxMask == null || users == null) return parts;
            var pixels = FloodFill.ReadR8(boxMask);
            int width = boxMask.width, height = boxMask.height;
            var seen = new HashSet<(int mesh, int submesh, int chart)>();
            foreach (var user in users)
            {
                if (user.mesh == null) continue;
                var table = UvChartDetector.GetOrBuild(user.mesh, user.submesh);
                if (table == null) continue;
                var uv = user.mesh.uv;
                var triangles = user.mesh.GetTriangles(user.submesh);
                var scale = user.uvScale == Vector2.zero ? Vector2.one : user.uvScale;
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    int local = t / 3;
                    if (local >= table.chartOfTriangle.Length) break;
                    var key = (user.mesh.GetInstanceID(), user.submesh, table.chartOfTriangle[local]);
                    if (seen.Contains(key)) continue;
                    var centroid = (uv[triangles[t]] + uv[triangles[t + 1]] + uv[triangles[t + 2]]) / 3f;
                    var coord = Vector2.Scale(centroid, scale) + user.uvOffset;
                    coord = new Vector2(coord.x - Mathf.Floor(coord.x), coord.y - Mathf.Floor(coord.y));
                    int px = Mathf.Clamp(Mathf.FloorToInt(coord.x * width), 0, width - 1);
                    int py = Mathf.Clamp(Mathf.FloorToInt(coord.y * height), 0, height - 1);
                    if (pixels[py * width + px] <= 127) continue;
                    seen.Add(key);
                    var seed = new SeedSpec(user.mesh, user.submesh, local, coord);
                    var islandMask = BuildIslandMask(seed, source, user.uvScale, user.uvOffset, coverage, edit.padding, 0);
                    if (islandMask == null) continue;
                    Morphology.Multiply(islandMask, boxMask);
                    parts.Add(islandMask);
                }
            }
            return parts;
        }

        private static int FoldExtraSeedMeshes(int usersHash, List<SeedSpec> seeds)
        {
            unchecked
            {
                int h = usersHash;
                for (int i = 1; i < seeds.Count; i++)
                {
                    h = h * 31 + seeds[i].mesh.GetInstanceID();
                    h = h * 31 + UvChartDetector.Fingerprint(seeds[i].mesh);
                }
                return h;
            }
        }

        /// <summary>
        /// 追加の種（extraSeeds）の中身（Renderer の InstanceID・サブメッシュ・三角形・UV、順序込み）のハッシュ。
        /// マスクの鍵（MaskCache.Key）とプレビューの編集ハッシュに使う。空なら 0
        /// </summary>
        internal static int HashExtraSeeds(RecolorEdit edit)
        {
            if (edit?.extraSeeds == null || edit.extraSeeds.Count == 0) return 0;
            unchecked
            {
                int h = 17;
                foreach (var seed in edit.extraSeeds)
                {
                    if (seed == null)
                    {
                        h = h * 31 + 1;
                        continue;
                    }
                    h = h * 31 + (seed.renderer != null ? seed.renderer.GetInstanceID() : 0);
                    h = h * 31 + seed.submesh;
                    h = h * 31 + seed.triangle;
                    h = h * 31 + seed.uv.GetHashCode();
                }
                return h;
            }
        }

        /// <summary>uv（0..1）を作業 RT のテクセルにする（クランプ）</summary>
        private static Vector2Int ToSeedTexel(Vector2 uv, RenderTexture source)
        {
            return new Vector2Int(
                Mathf.Clamp(Mathf.FloorToInt(uv.x * source.width), 0, source.width - 1),
                Mathf.Clamp(Mathf.FloorToInt(uv.y * source.height), 0, source.height - 1));
        }

        /// <summary>種のチャートの島マスク（作業 RT と同じ大きさ、padding px のパディング込み）。作れなければ null</summary>
        /// <summary>
        /// テクスチャ全体の選択マスク: 全チャート被覆（coverage。マスクと同じ大きさ）を写し、パーツと同じくはみ出し幅（padding）とぼかしを掛ける
        /// （IslandMaskBuilder の 5. と同じ）。被覆が無ければ null
        /// </summary>
        private static RenderTexture BuildWholeTextureMask(RenderTexture source, RenderTexture coverage, int padding)
        {
            if (coverage == null || coverage.width != source.width || coverage.height != source.height || !Morphology.IsAvailable) return null;
            var rt = MaskTextures.Create(source.width, source.height, "ClickRecolor_WholeTextureMask");
            try
            {
                Graphics.CopyTexture(coverage, rt);
                if (padding > 0) Morphology.DilateInto(rt, coverage, padding, invertAllowed: true);
                else if (padding < 0) Morphology.Erode(rt, -padding);
                Morphology.Blur1(rt, coverage, invertAllowed: true);
                return rt;
            }
            catch
            {
                MaskTextures.Destroy(rt);
                throw;
            }
        }

        private static RenderTexture BuildIslandMask(
            in SeedSpec seed, RenderTexture source, Vector2 uvScale, Vector2 uvOffset,
            RenderTexture coverage, int padding, int cleanupRadius) =>
            BuildIslandMask(seed, source, uvScale, uvOffset, coverage, padding, cleanupRadius, out _);

        /// <summary>なぞって調整を使う編集か（パーツモードだけ。テクスチャ全体に広げている間は範囲が全体なので使わない）</summary>
        internal static bool UsesPaintAdjust(RecolorEdit edit) =>
            edit != null && edit.mode == SelectionMode.Island && !edit.wholeTexture;

        /// <summary>なぞって調整の番号と中身をマスクの鍵に畳み込む（なぞっている間は中身が編集に書かれていないので番号で区別する）</summary>
        private static int FoldPaintAdjust(int hash, RecolorEdit edit)
        {
            unchecked
            {
                hash = hash * 31 + edit.paintAdjustRevision;
                hash = hash * 31 + PaintAdjustStore.DataHash(edit.paintAdjustData);
                hash = hash * 31 + edit.paintEdgeOffset;
                return hash;
            }
        }

        /// <summary>
        /// はみ出し幅・ぼかしの前の島マスク mask に、消した所を引き（add なら足した所も足し）、それから仕上げ（IslandMaskBuilder.Finish）を掛ける。
        /// 仕上げを後にするのは、先に広げると消した三角形の縁のすき間へ広げた分が残るため
        /// </summary>
        private static void FinishWithPaintAdjust(
            RenderTexture mask, PaintAdjustImage adjust, RenderTexture coverage, int padding, int edgeOffset, bool add)
        {
            PaintAdjustMask.Apply(mask, adjust, add: add, remove: true, edgeOffset, coverage);
            IslandMaskBuilder.Finish(mask, coverage, padding);
        }

        /// <summary>
        /// 種ごとに色を揃える編集で、なぞって足した所のうち種のパーツの外の部分（別の部分として色を揃える）。
        /// 種のマスク（仕上げ済み）を引いた残りに仕上げを掛ける。足した所が無ければ null（呼び出し側が MaskTextures.Destroy する）
        /// </summary>
        private static RenderTexture BuildPaintAddedPart(
            PaintAdjustImage adjust, List<RenderTexture> seedMasks, RenderTexture coverage, int padding, int edgeOffset)
        {
            var first = seedMasks[0];
            var added = PaintAdjustMask.CreateStateMask(adjust, PaintState.Add, first.width, first.height);
            if (added == null) return null;
            try
            {
                PaintAdjustMask.ShiftEdge(added, PaintState.Add, edgeOffset, coverage);
                foreach (var seedMask in seedMasks) Morphology.Subtract(added, seedMask);
                IslandMaskBuilder.Finish(added, coverage, padding);
                return added;
            }
            catch
            {
                MaskTextures.Destroy(added);
                throw;
            }
        }

        /// <summary>
        /// 島モードの種 seeds（先頭が主種）のパーツをすべて合わせたマスク。同じメッシュ・サブメッシュの種はまとめて 1 回で描き（IslandMaskBuilder.BuildCharts）、
        /// メッシュ・サブメッシュごとのマスクを画素ごとの最大値で合成する。主種のパーツが作れなければ null（種ごとに作るときと同じ）
        /// </summary>
        private static RenderTexture BuildIslandUnion(
            List<SeedSpec> seeds, IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users,
            RenderTexture source, RenderTexture coverage, int padding, int cleanupRadius, bool raw = false)
        {
            // 主種のメッシュ・サブメッシュを先頭にして、出てきた順にまとめる
            var groups = new List<(Mesh mesh, int submesh, List<int> triangles)>();
            foreach (var seed in seeds)
            {
                if (seed.mesh == null) continue;
                int index = groups.FindIndex(g => g.mesh == seed.mesh && g.submesh == seed.submesh);
                if (index < 0)
                {
                    groups.Add((seed.mesh, seed.submesh, new List<int>()));
                    index = groups.Count - 1;
                }
                groups[index].triangles.Add(seed.triangle);
            }
            RenderTexture mask = null;
            try
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    var (mesh, submesh, triangles) = groups[i];
                    FindSeedTransform(users, mesh, submesh, out var uvScale, out var uvOffset);
                    var part = IslandMaskBuilder.BuildCharts(new IslandRequest
                    {
                        mesh = mesh,
                        submesh = submesh,
                        uvScale = uvScale,
                        uvOffset = uvOffset,
                        padding = padding,
                        cleanupRadius = cleanupRadius,
                        width = source.width,
                        height = source.height,
                        coverage = coverage,
                        skipFinish = raw,
                    }, triangles, out _);
                    if (part == null)
                    {
                        if (i == 0) return null;
                        continue;
                    }
                    if (mask == null)
                    {
                        mask = part;
                        continue;
                    }
                    try
                    {
                        Morphology.Max(mask, part);
                    }
                    finally
                    {
                        MaskTextures.Destroy(part);
                    }
                }
                var result = mask;
                mask = null;
                return result;
            }
            finally
            {
                if (mask != null) MaskTextures.Destroy(mask);
            }
        }

        /// <summary>
        /// BuildIslandMask と同じ。bounds はマスクが 0 でない画素をすべて含む矩形（IslandMaskBuilder.Build）。
        /// raw なら、はみ出し幅とぼかしを掛けずに返す（なぞって調整を掛けてから仕上げる）
        /// </summary>
        private static RenderTexture BuildIslandMask(
            in SeedSpec seed, RenderTexture source, Vector2 uvScale, Vector2 uvOffset,
            RenderTexture coverage, int padding, int cleanupRadius, out RectInt bounds, bool raw = false)
        {
            return IslandMaskBuilder.Build(new IslandRequest
            {
                mesh = seed.mesh,
                submesh = seed.submesh,
                seedTriangle = seed.triangle,
                seedUv = seed.uv,
                uvScale = uvScale,
                uvOffset = uvOffset,
                padding = padding,
                cleanupRadius = cleanupRadius,
                width = source.width,
                height = source.height,
                coverage = coverage,
                skipFinish = raw,
            }, out bounds);
        }

        /// <summary>
        /// 色モードのマスク（種 seed 1 つぶん）。種色は edit.seedColor（クリック時の見本）ではなく、作業 RT（色を変える前）の
        /// 種テクセルの 5×5 近傍から取り直す（常に元テクスチャ基準にして、選択が揺れないようにする）。
        /// 共有の種色（hasSeedOklab。アバター全体の連結）があれば取り直さずにそれを使う。
        /// スコープが島の中なら島マスク（パディング 0）を掛ける。パディングは色マスク側で掛ける
        /// （パディング込みの島マスクを w に掛けると、隙間の画素は w ≈ 0 なのでパディングが消える）。
        /// 島マスクはしきい値等に依らないので IslandMaskCache から取る（無ければ作って入れる。キャッシュ所有なので解放しない）。
        /// 作れなければ null
        /// </summary>
        private static RenderTexture BuildColorMask(
            RecolorEdit edit, in SeedSpec seed, RenderTexture source, Vector2 uvScale, Vector2 uvOffset, RenderTexture coverage,
            int usersHash)
        {
            RenderTexture island = null;
            if (edit.scope == ColorScope.Island)
            {
                var islandKey = new IslandMaskCache.Key(
                    seed.mesh.GetInstanceID(), UvChartDetector.Fingerprint(seed.mesh), seed.submesh, seed.triangle,
                    seed.uv, usersHash, source.width, source.height);
                // ゴマ塩除去とパディングは色マスク側で掛けるので、島マスクには掛けない（チャートのラスタライズに孤立点は無い）
                // （ラムダに in 引数は取り込めないので写す）
                var islandSeed = seed;
                island = IslandMaskCache.GetOrBuild(islandKey,
                    () => BuildIslandMask(islandSeed, source, uvScale, uvOffset, coverage, padding: 0, cleanupRadius: 0));
                if (island == null) return null;
            }

            var seedTexel = ToSeedTexel(seed.uv, source);
            return ColorMaskBuilder.Build(new ColorRequest
            {
                sourceLinear = source,
                // 共有の種色があればそれを使う（アバター全体の連結は、クリックしたテクスチャ以外に種の画素が無い）
                seedOklab = edit.hasSeedOklab ? edit.seedOklab : SeedColorSampler.SampleOklab(source, seedTexel),
                seedTexel = seedTexel,
                threshold = edit.threshold,
                feather = edit.feather,
                scope = edit.scope,
                cleanupRadius = edit.cleanupRadius,
                padding = edit.padding,
                islandMask = island,
                coverage = coverage,
            });
        }

        /// <summary>users の中から種の (メッシュ, サブメッシュ) の Tiling/Offset を引く。見つからなければ (1,1)/(0,0)</summary>
        private static void FindSeedTransform(
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users,
            Mesh seedMesh, int seedSubmesh, out Vector2 uvScale, out Vector2 uvOffset)
        {
            if (users != null)
            {
                for (int i = 0; i < users.Count; i++)
                {
                    if (users[i].mesh != seedMesh || users[i].submesh != seedSubmesh) continue;
                    uvScale = users[i].uvScale;
                    uvOffset = users[i].uvOffset;
                    return;
                }
            }
            uvScale = Vector2.one;
            uvOffset = Vector2.zero;
        }

        /// <summary>種のメッシュと利用者の組（順序込み）の畳み込み。メッシュの形・Tiling/Offset が変わったら別の鍵になる</summary>
        private static int UsersHash(
            Mesh seedMesh, IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users)
        {
            unchecked
            {
                int h = 17;
                // 共有の種色で選ぶ編集は種のメッシュが無いことがある（NeedsSeedRenderer）
                h = h * 31 + (seedMesh != null ? seedMesh.GetInstanceID() : 0);
                h = h * 31 + (seedMesh != null ? UvChartDetector.Fingerprint(seedMesh) : 0);
                if (users == null) return h;
                for (int i = 0; i < users.Count; i++)
                {
                    var (mesh, submesh, uvScale, uvOffset) = users[i];
                    h = h * 31 + (mesh != null ? mesh.GetInstanceID() : 0);
                    h = h * 31 + submesh;
                    h = h * 31 + UvChartDetector.Fingerprint(mesh);
                    h = h * 31 + uvScale.GetHashCode();
                    h = h * 31 + uvOffset.GetHashCode();
                }
                return h;
            }
        }

        // ── 実行 ──

        /// <summary>
        /// 元テクスチャに jobs を順に適用した結果（ARGBHalf・Linear・ミップ生成済みの RT）を返す。返した RT は呼び出し側の所有なので、
        /// 使い終わったら DestroyWorkTexture すること。元テクスチャが読めない・GPU が使えなければ null
        /// </summary>
        internal static RenderTexture Run(PipelineInput input)
        {
            if (input == null || input.sourceAsset == null) return null;
            // ping-pong のどちらが最後になっても結果をそのまま返せるよう、最初からミップ付きで作る（結果を写し直さない）
            var work = input.baseTexture != null
                ? CreateBaseWorkTexture(input.baseTexture, input.sourceAsset, input.workingSize, useMipMap: true)
                : ApplyLilColorAdjust(CreateSourceWorkTexture(input.sourceAsset, input.workingSize, useMipMap: true),
                    input.colorAdjust, input.sourceAsset, useMipMap: true);
            if (work == null) return null;
            // グラデーションの編集があるときだけ位置マップを取る（作業 RT と同じ大きさ。PositionMap のキャッシュ所有なので解放しない）
            RenderTexture positionMap = null;
            if (input.root != null && input.renderers != null && (HasGradient(input.jobs) || HasFlatten(input.jobs)))
            {
                // はみ出し幅（パディング）の画素まで位置を埋める（最大のはみ出し幅＋2 回の膨張）
                positionMap = PositionMap.GetOrBuild(
                    input.root, input.renderers, input.sourceAsset, work.width, work.height, FillIterations(input.jobs), input.triangleFilter);
            }
            // 土台（他のツールが先に加工した髪）の上には、お手本に合わせる編集を掛けない: 対象の統計は元テクスチャで取っているので、
            // 土台で色が変わっていると写し方がずれる（髪ツールの髪は対象外にしている）
            var jobs = input.baseTexture != null ? WithoutMatch(input.jobs) : input.jobs;
            return ApplyJobs(work, jobs, positionMap, TipMapResolver(input, work.width, work.height));
        }

        /// <summary>
        /// 編集 → その編集の毛先の基準（てっぺんか向き）で作った毛先マップ（TipMap。キャッシュ所有）を返す関数。位置マップと同じ Renderer・大きさ・膨張回数で作る。
        /// 文脈（root・renderers）が無ければ null（毛先からのグラデーションは掛けない）
        /// </summary>
        internal static System.Func<RecolorEdit, Texture> TipMapResolver(PipelineInput input, int width, int height)
        {
            if (input == null || input.root == null || input.renderers == null) return null;
            int fill = FillIterations(input.jobs);
            return edit => TipMap.GetOrBuild(input.root, input.renderers, input.sourceAsset, width, height, fill, TipReference.Of(edit), input.triangleFilter);
        }

        /// <summary>
        /// 編集の色の設定から ShiftParams を作り、毛先からのグラデーションなら毛先マップを入れる。
        /// 毛先マップはキャッシュの上限で後から破棄されうるので、使う直前（Dispatch の前）に呼ぶこと
        /// </summary>
        private static ShiftParams ParamsFor(RecolorEdit edit, in Stats stats, System.Func<RecolorEdit, Texture> tipMapOf)
        {
            var p = ShiftParams.FromEdit(edit, stats);
            if (p.useGradient && p.gradientShape == GradientShape.Tips && tipMapOf != null) p.tipMap = tipMapOf(edit);
            return p;
        }

        private static IReadOnlyList<EditJob> WithoutMatch(IReadOnlyList<EditJob> jobs)
        {
            if (jobs == null) return null;
            var result = new List<EditJob>(jobs.Count);
            foreach (var job in jobs)
            {
                if (job?.edit != null && job.edit.matchEnabled && !job.edit.HasDecal) continue;
                result.Add(job);
            }
            return result;
        }

        /// <summary>位置マップの膨張の回数: jobs の編集のはみ出し幅（padding）の最大値＋2（PositionMap.MaxFillIterations まで）</summary>
        internal static int FillIterations(IReadOnlyList<EditJob> jobs)
        {
            int padding = 0;
            if (jobs != null)
            {
                foreach (var job in jobs)
                {
                    if (job?.edit != null) padding = Mathf.Max(padding, job.edit.padding);
                }
            }
            return Mathf.Min(padding + 2, PositionMap.MaxFillIterations);
        }

        /// <summary>jobs にグラデーション ON の編集が 1 つでもあるか</summary>
        /// <summary>帯の統計を持つ部分がある（「元のグラデーションを打ち消す」で位置マップが要る）か</summary>
        private static bool HasFlatten(IReadOnlyList<EditJob> jobs)
        {
            if (jobs == null) return false;
            foreach (var job in jobs)
            {
                if (job?.edit == null || !job.edit.flattenBase) continue;
                foreach (var part in job.ShiftParts) if (part.bands != null) return true;
            }
            return false;
        }

        private static bool HasGradient(IReadOnlyList<EditJob> jobs)
        {
            if (jobs == null) return false;
            foreach (var job in jobs)
            {
                if (job?.edit != null && job.edit.gradientEnabled) return true;
            }
            return false;
        }

        /// <summary>
        /// work（元テクスチャを写した作業 RT）に jobs を順に適用する。work の所有権を受け取り、結果の RT を返す
        /// （work そのものか、ping-pong のもう 1 枚。使わなかった方はここで破棄する）。
        /// ping-pong のもう 1 枚は work とミップの有無を揃え、ミップ付きなら結果のミップを作ってから返す。
        /// 目標色が未設定（画像入りを除く）・無効・マスクの無い編集は素通し（Dispatch しない）。適用する編集があるのに GPU が使えなければ null。
        /// 画像入り（job.decal あり）の編集は範囲を色変えせず、画像を（色が決まっていれば色変えしてから）元の上に合成する。
        /// positionMap はグラデーションの位置マップ（null ならグラデーション ON の編集も t = 0 ＝「新しい色」で塗る）
        /// </summary>
        /// <summary>
        /// 適用の順番: 焼き込みで画像を貼る編集（画像入りで重ね貼りでないもの）を最後にし、それ以外は元の順番のまま（同じ種類どうしの順番も保つ）。
        /// 画像の後にふつうの色変えを掛けると、その範囲に入る貼った画像まで色が変わるため（画像の色は画像の編集側で変える。ユーザー判断 2026-10-04）
        /// </summary>
        internal static List<EditJob> OrderForApply(IReadOnlyList<EditJob> jobs)
        {
            var result = new List<EditJob>(jobs?.Count ?? 0);
            if (jobs == null) return result;
            foreach (var job in jobs)
            {
                if (!IsBakedDecal(job)) result.Add(job);
            }
            foreach (var job in jobs)
            {
                if (IsBakedDecal(job)) result.Add(job);
            }
            return result;
        }

        private static bool IsBakedDecal(EditJob job) => job?.edit != null && job.edit.HasDecal && !job.overlay;

        internal static RenderTexture ApplyJobs(
            RenderTexture work, IReadOnlyList<EditJob> jobs, Texture positionMap = null, System.Func<RecolorEdit, Texture> tipMapOf = null)
        {
            if (work == null) return null;
            RenderTexture current = work;
            RenderTexture spare = null;
            // 画像（デカール層）を色変えした一時 RT（層と同じ大きさ。画像入りで色が決まっている編集があるときだけ作り、層の大きさが同じなら使い回す）
            RenderTexture decalScratch = null;
            // 配色を当てる前の色に普通の編集だけを重ねたもの（配色があるときだけ作る）。普通の編集は色をこちらから作り、current の上へ重ねる。
            // 普通の編集の統計（明るさの幅・代表色相）は配色を当てる前の画像で測るので、配色の色から作ると明るさがずれて配色の色と混ざる
            RenderTexture plain = null;
            RenderTexture plainSpare = null;
            bool succeeded = false;
            try
            {
                if (jobs != null)
                {
                    foreach (var job in OrderForApply(jobs))
                    {
                        if (!IsActive(job)) continue;
                        if (!IsShiftAvailable)
                        {
                            if (!s_warnedUnavailable)
                            {
                                s_warnedUnavailable = true;
                                Debug.LogWarning("[Tocolo] この環境では色変換（compute shader）が使えないため、色を変えられません");
                            }
                            return null;
                        }

                        if (spare == null)
                        {
                            spare = CreateWorkTexture(current.width, current.height, "ClickRecolor_Work", current, current.useMipMap);
                        }
                        if (job.match.HasValue)
                        {
                            // どの部分も同じ写し方なので合成マスクに 1 回だけ掛ける（部分が重なっても二重に掛けない）
                            if (plain != null)
                            {
                                Match(plain, job.mask, spare, job.match.Value, current);
                                Match(plain, job.mask, plainSpare, job.match.Value);
                                (plain, plainSpare) = (plainSpare, plain);
                            }
                            else Match(current, job.mask, spare, job.match.Value);
                            (current, spare) = (spare, current);
                            continue;
                        }
                        var shiftParts = job.ShiftParts;
                        if (shiftParts.Count > 0 && !ReferenceEquals(shiftParts[0].labels, null))
                        {
                            // プリセットの部分はどれも同じ地図を持つので、地図から全部の枠の色を 1 回で変える。
                            // 枠ごとに Shift を掛けない: 枠ごとの統計で明るさを引き伸ばすと、グラデーションが途中で別の枠に
                            // 切り替わる所で明るさが跳ねてまだらになる
                            if (plain == null)
                            {
                                plain = CreateWorkTexture(current.width, current.height, "ClickRecolor_Plain", current, false);
                                plainSpare = CreateWorkTexture(current.width, current.height, "ClickRecolor_PlainSpare", current, false);
                                Graphics.Blit(current, plain);
                            }
                            Preset.PresetLabels.ApplyOffset(current, shiftParts[0].labels, shiftParts[0].islands, spare, job.edit.preset);
                            (current, spare) = (spare, current);
                            continue;
                        }
                        // 部分（種ごとに色を揃えるなら種ごと）を順に、その部分の統計で変換する。
                        // 後の部分は前の部分の結果の上に掛かるので、重なりは PrepareJob で先の部分にだけ残してある（SubtractEarlierParts）
                        foreach (var part in shiftParts)
                        {
                            var p = ParamsFor(job.edit, part.stats, tipMapOf);
                            if (job.edit.flattenBase)
                            {
                                p.bands = part.bands;
                                p.flattenStrength = job.edit.flattenStrength;
                            }
                            // IsActive 通過後なので Unity の == で十分（破棄済みの層はそこで弾いている）
                            if (job.decal != null)
                            {
                                // 画像を入れる: 色が決まっていれば先に画像（デカール層）だけを色変えし（不透明度は合成で掛けるので 1）、
                                // 元の上に合成する。選択範囲の色は変えない
                                Texture layer = job.decal;
                                if (job.edit.hasTarget)
                                {
                                    // 層はドラッグ中だけ作業 RT より小さい（DecalLayerCache.DragMaxSize）ので、大きさが変わったら作り直す
                                    if (decalScratch == null || decalScratch.width != job.decal.width || decalScratch.height != job.decal.height)
                                    {
                                        DestroyWorkTexture(decalScratch);
                                        decalScratch = CreateWorkTexture(job.decal.width, job.decal.height, "ClickRecolor_DecalShift");
                                    }
                                    var full = p;
                                    full.strength = 1f;
                                    full.strength2 = 1f;
                                    // Width/Height は書き込み先（decalScratch）の大きさ。層は正規化座標で引かず Src として読むので、層と decalScratch は同じ大きさであること
                                    // （マスク・位置マップは正規化座標で引くので大きさが違ってよい。合成（Composite）も層を正規化座標で引く）
                                    Shift(job.decal, part.mask, decalScratch, full, positionMap);
                                    layer = decalScratch;
                                }
                                Composite(current, layer, part.mask, spare, p, positionMap);
                                (current, spare) = (spare, current);
                                if (plain != null)
                                {
                                    Composite(plain, layer, part.mask, plainSpare, p, positionMap);
                                    (plain, plainSpare) = (plainSpare, plain);
                                }
                                continue;
                            }
                            if (plain != null)
                            {
                                Shift(plain, part.mask, spare, p, positionMap, current);
                                Shift(plain, part.mask, plainSpare, p, positionMap);
                                (plain, plainSpare) = (plainSpare, plain);
                            }
                            else Shift(current, part.mask, spare, p, positionMap);
                            (current, spare) = (spare, current);
                        }
                    }
                }
                // 遠目でちらつかないようにミップを作る（書き込みは mip 0 だけなので最後に 1 回）
                if (current.useMipMap) current.GenerateMips();
                succeeded = true;
                return current;
            }
            finally
            {
                DestroyWorkTexture(spare);
                DestroyWorkTexture(decalScratch);
                DestroyWorkTexture(plain);
                DestroyWorkTexture(plainSpare);
                if (!succeeded) DestroyWorkTexture(current);
            }
        }

        /// <summary>
        /// プリセットの部分 part の枠を地図から scratch（R8。地図と大きさが違えば作り直す。呼び出し側が MaskTextures.Destroy）へ取り出して返す。
        /// 枠の色の設定は MaskCache の部分に持たせず、地図だけを持たせる（色だけ変えたときに地図を作り直さないため）
        /// </summary>
        private static RenderTexture ExtractSlot(in EditJob.Part part, ref RenderTexture scratch)
        {
            var labels = part.labels;
            if (scratch == null || scratch.width != labels.width || scratch.height != labels.height)
            {
                MaskTextures.Destroy(scratch);
                scratch = MaskTextures.Create(labels.width, labels.height, "ClickRecolor_PresetSlot");
            }
            Preset.PresetLabels.Extract(labels, part.slot, scratch);
            return scratch;
        }

        /// <summary>Run が job を実際に掛けるか（false なら素通し。準備できた job でも、画像の層やお手本の写し方が無ければ掛からない）</summary>
        internal static bool IsActive(EditJob job)
        {
            if (job == null || job.edit == null || !job.edit.enabled) return false;
            // 重ね貼りの編集はテクスチャを変えない（範囲の色も変えない約束）。層が無いのは意図どおりなので警告もしない
            if (job.overlay) return false;
            // お手本に合わせる編集は、写し方（控えと対象の統計）が無ければ素通し（目標色の式に化けさせない）
            if (job.edit.matchEnabled && !job.edit.HasDecal && !job.match.HasValue) return false;
            // 層を持つか（参照で見る。破棄済みの層は Unity の == で null に見えるが、下の解放済みの判定へ回す）
            bool hasLayer = !ReferenceEquals(job.decal, null);
            if (!hasLayer && (job.edit.HasDecal || !job.edit.hasTarget))
            {
                // 画像入りの編集は色の設定が画像にだけ掛かる約束なので、層が作れないときに範囲の色を変えてしまわない（素通し）。
                // マスクだけ書き出し（AccumulateWeights）もここを通るので重みも 0 になる。黙って素通しにはしない
                if (job.edit.HasDecal && !s_warnedLostDecal)
                {
                    s_warnedLostDecal = true;
                    Debug.LogWarning("[Tocolo] 画像の層を作れなかった編集があります。その編集は反映されません（メッシュのRead/Writeが無効、GPUが使えない等）");
                }
                // 画像なしで色が未決定の編集は従来どおり素通し（画像入りなら色が未決定でも貼る）
                return false;
            }
            if (job.mask == null || !job.mask.IsCreated() || !ArePartMasksAlive(job)
                || (hasLayer && (job.decal == null || !job.decal.IsCreated())))
            {
                // キャッシュの消去（リロード・シーン切替）の後に古い EditJob を使った等。黙って素通しにはしない
                if (!s_warnedLostMask)
                {
                    s_warnedLostMask = true;
                    Debug.LogWarning("[Tocolo] 選択マスクが解放済みの編集があります。その編集は反映されません（PrepareJobからやり直してください）");
                }
                return false;
            }
            return true;
        }

        private static bool ArePartMasksAlive(EditJob job)
        {
            if (job.parts == null) return true;
            foreach (var part in job.parts)
            {
                if (!part.IsAlive) return false;
            }
            return true;
        }

        /// <summary>
        /// ColorShift.compute を 1 回走らせる: dst = src をマスクの内側だけ目標色へ寄せたもの。
        /// src と dst は別のテクスチャで、dst は enableRandomWrite の RT（CreateWorkTexture）であること。
        /// mask は src と別サイズでもよい（正規化座標で対応させる）。
        /// positionMap は位置マップ（PositionMap。これも別サイズでよい）。p.useGradient でも null ならグラデーションは掛けない
        /// </summary>
        /// <summary>baseTexture を渡すと、色は src から作って baseTexture の上へ重ねる（無ければ src の上）</summary>
        internal static void Shift(Texture src, Texture mask, RenderTexture dst, in ShiftParams p, Texture positionMap = null, Texture baseTexture = null)
        {
            var shader = Compute;
            if (shader == null || src == null || mask == null || dst == null) return;

            shader.SetTexture(s_kernelShift, SrcId, src);
            shader.SetTexture(s_kernelShift, BaseId, baseTexture != null ? baseTexture : src);
            shader.SetInt(UseBaseId, baseTexture != null ? 1 : 0);
            shader.SetTexture(s_kernelShift, MaskId, mask);
            shader.SetTexture(s_kernelShift, DstId, dst);
            shader.SetInt(WidthId, dst.width);
            shader.SetInt(HeightId, dst.height);
            shader.SetInt(MaskWidthId, mask.width);
            shader.SetInt(MaskHeightId, mask.height);

            shader.SetVector(TargetOklchId, p.targetOklch);
            shader.SetFloat(DarkEndRatioId, p.darkEndRatio);
            shader.SetFloat(GammaId, p.gamma);
            shader.SetFloat(FillId, p.fill);
            // 色 2 側はグラデーションのときだけ使うが、前の値が残らないよう常に入れる
            shader.SetFloat(Gamma2Id, p.gamma2);
            shader.SetFloat(LToTargetId, p.lToTarget);
            shader.SetFloat(ChromaToTargetId, p.chromaToTarget);
            shader.SetFloat(HueRetainId, p.hueRetain);
            shader.SetFloat(StrengthId, p.strength);
            shader.SetFloat(LP05Id, p.lP05);
            shader.SetFloat(LP95Id, p.lP95);
            shader.SetFloat(HDominantId, p.hDominant);
            shader.SetFloat(ShadingStretchId, p.shadingStretch);

            bool gradient = BindGradient(shader, s_kernelShift, p, positionMap);
            bool flatten = p.bands != null && p.bands.values != null && positionMap != null;
            shader.SetInt(FlattenBandsId, flatten ? BandStats.Count : 0);
            if (flatten)
            {
                shader.SetFloat(FlattenStrengthId, p.flattenStrength);
                shader.SetVector(FlattenAxisId, p.bands.axis);
                shader.SetFloat(FlattenMinId, p.bands.min);
                shader.SetFloat(FlattenMaxId, p.bands.max);
                shader.SetVectorArray(FlattenStatsId, p.bands.values);
            }
            shader.SetInt(GradientInsideOnlyId, gradient && p.gradientInsideOnly ? 1 : 0);
            shader.SetVector(TargetOklab2Id, p.targetOklab2);
            int midCount = p.midStops != null ? Mathf.Min(p.midStops.Length, s_midStops.Length) : 0;
            System.Array.Clear(s_midStops, 0, s_midStops.Length);
            if (midCount > 0) System.Array.Copy(p.midStops, s_midStops, midCount);
            shader.SetVectorArray(GradientMidStopsId, s_midStops);
            shader.SetInt(GradientMidStopCountId, midCount);
            shader.SetFloat(DarkEndRatio2Id, p.darkEndRatio2);
            shader.SetFloat(Strength2Id, p.strength2);

            shader.Dispatch(s_kernelShift, Groups(dst.width), Groups(dst.height), 1);
        }

        /// <summary>
        /// 「画像を入れる」の合成（CSComposite）: dst = src の上に layer（デカール層。ストレート α）を
        /// マスク × 層の α × 不透明度（p.strength。グラデーションなら位置で p.strength2 と補間）で乗せたもの。α は src のまま。
        /// src と dst は別のテクスチャで、dst は enableRandomWrite の RT。mask・layer・positionMap は src と別サイズでもよい（正規化座標で対応させる）
        /// </summary>
        internal static void Composite(Texture src, Texture layer, Texture mask, RenderTexture dst, in ShiftParams p, Texture positionMap = null)
        {
            var shader = Compute;
            if (shader == null || src == null || layer == null || mask == null || dst == null) return;

            shader.SetTexture(s_kernelComposite, SrcId, src);
            shader.SetTexture(s_kernelComposite, MaskId, mask);
            shader.SetTexture(s_kernelComposite, DstId, dst);
            shader.SetTexture(s_kernelComposite, LayerId, layer);
            shader.SetInt(WidthId, dst.width);
            shader.SetInt(HeightId, dst.height);
            shader.SetInt(MaskWidthId, mask.width);
            shader.SetInt(MaskHeightId, mask.height);
            shader.SetInt(LayerWidthId, layer.width);
            shader.SetInt(LayerHeightId, layer.height);
            shader.SetFloat(StrengthId, p.strength);
            shader.SetFloat(Strength2Id, p.strength2);

            BindGradient(shader, s_kernelComposite, p, positionMap);

            shader.Dispatch(s_kernelComposite, Groups(dst.width), Groups(dst.height), 1);
        }

        /// <summary>
        /// 重ね貼りの画像の不透明度（CSOverlayOpacity）: dst = (src.rgb, src.a × 不透明度)。不透明度は p.strength（グラデーションなら位置で p.strength2 と補間）。
        /// src と dst は別のテクスチャで、dst は enableRandomWrite の RT。positionMap は画像の空間に描いた位置（別サイズでもよい。正規化座標で引く）。
        /// p.useGradient でも positionMap が null ならグラデーションは掛けない（色 1 の不透明度）
        /// </summary>
        internal static void ApplyOverlayOpacity(RenderTexture src, RenderTexture dst, in ShiftParams p, Texture positionMap)
        {
            var shader = Compute;
            if (shader == null || src == null || dst == null) return;

            shader.SetTexture(s_kernelOverlayOpacity, SrcId, src);
            shader.SetTexture(s_kernelOverlayOpacity, DstId, dst);
            shader.SetInt(WidthId, dst.width);
            shader.SetInt(HeightId, dst.height);
            shader.SetFloat(StrengthId, p.strength);
            shader.SetFloat(Strength2Id, p.strength2);

            BindGradient(shader, s_kernelOverlayOpacity, p, positionMap);

            shader.Dispatch(s_kernelOverlayOpacity, Groups(dst.width), Groups(dst.height), 1);
        }

        /// <summary>
        /// お手本に合わせる（CSMatch）を 1 回走らせる: dst = src のマスクの内側をお手本の色味へ寄せたもの。
        /// src と dst は別のテクスチャで、dst は enableRandomWrite の RT。mask は src と別サイズでもよい（正規化座標で対応させる）
        /// </summary>
        /// <summary>baseTexture を渡すと、色は src から作って baseTexture の上へ重ねる（無ければ src の上）</summary>
        internal static void Match(Texture src, Texture mask, RenderTexture dst, in MatchParams p, Texture baseTexture = null)
        {
            var shader = Compute;
            if (shader == null || src == null || mask == null || dst == null) return;
            if (p.lCurve == null || p.targetBands == null || p.referenceBands == null) return;

            shader.SetTexture(s_kernelMatch, SrcId, src);
            shader.SetTexture(s_kernelMatch, BaseId, baseTexture != null ? baseTexture : src);
            shader.SetInt(UseBaseId, baseTexture != null ? 1 : 0);
            shader.SetTexture(s_kernelMatch, MaskId, mask);
            shader.SetTexture(s_kernelMatch, DstId, dst);
            shader.SetInt(WidthId, dst.width);
            shader.SetInt(HeightId, dst.height);
            shader.SetInt(MaskWidthId, mask.width);
            shader.SetInt(MaskHeightId, mask.height);
            shader.SetFloat(StrengthId, p.strength);
            shader.SetFloat(GammaId, p.gamma);
            shader.SetVectorArray(MatchLCurveId, p.lCurve);
            shader.SetVectorArray(MatchTargetBandsId, p.targetBands);
            shader.SetVectorArray(MatchRefBandsId, p.referenceBands);
            shader.SetFloat(MatchKId, p.k);
            shader.SetFloat(MatchLightnessId, p.lightnessShift);
            shader.SetFloat(MatchHueId, p.hueShift);
            shader.SetVector(MatchMoveId, new Vector4(p.from.x, p.from.y, p.to.x, p.to.y));
            shader.SetFloat(MatchShadowId, p.shadow);
            shader.SetFloat(MatchHighlightId, p.highlight);
            shader.SetFloat(MatchPivotId, p.pivot);
            shader.Dispatch(s_kernelMatch, Groups(dst.width), Groups(dst.height), 1);
        }

        private static int Groups(int size) => (size + ThreadGroupSize - 1) / ThreadGroupSize;

        /// <summary>
        /// kernel にグラデーションの値（位置マップ・毛先マップ・箱・毛先からの長さ）を束縛し、グラデーションを掛けるかを返す。
        /// 箱は positionMap、毛先からは p.tipMap が要り、無ければ掛けない（t = 0 ＝色 1）。
        /// 位置マップは「元のグラデーションを打ち消す」にも使うので、毛先からでもあれば束縛する。
        /// 使わないテクスチャにも何か束縛しておく（未設定のテクスチャがあると Dispatch がエラーになる）
        /// </summary>
        private static bool BindGradient(ComputeShader shader, int kernel, in ShiftParams p, Texture positionMap)
        {
            bool tips = p.gradientShape == GradientShape.Tips;
            bool gradient = p.useGradient && (tips ? p.tipMap != null : positionMap != null);
            var pos = positionMap != null ? positionMap : Texture2D.blackTexture;
            var tip = tips && p.tipMap != null ? p.tipMap : Texture2D.blackTexture;
            shader.SetTexture(kernel, PosMapId, pos);
            shader.SetInt(PosWidthId, pos.width);
            shader.SetInt(PosHeightId, pos.height);
            shader.SetTexture(kernel, TipMapId, tip);
            shader.SetInt(TipWidthId, tip.width);
            shader.SetInt(TipHeightId, tip.height);
            shader.SetInt(UseGradientId, gradient ? 1 : 0);
            shader.SetInt(GradientShapeId, tips ? 1 : 0);
            shader.SetFloat(TipLengthId, p.tipLength);
            shader.SetFloat(TipRatioId, p.tipRatio);
            shader.SetMatrix(WorldToBoxId, p.rootToBox);
            shader.SetVector(BoxSizeId, p.boxSize);
            return gradient;
        }

        /// <summary>
        /// マスクだけ書き出し用: jobs の各部分が実際に効く重み（マスク × 不透明度。グラデーションは位置で色 1・色 2 の不透明度を補間、
        /// 「箱の中だけ」の外は 0）を、accumulate（R8・enableRandomWrite。呼び出し側が 0 で用意）へ max で積む。
        /// positionMap は Run と同じ位置マップ（null ならグラデーションは t = 0 ＝色 1 の不透明度）。tipMapOf は毛先マップ（TipMapResolver。null なら毛先からのグラデーションは t = 0）。GPU が使えなければ false
        /// </summary>
        internal static bool AccumulateWeights(
            RenderTexture accumulate, IReadOnlyList<EditJob> jobs, Texture positionMap = null, System.Func<RecolorEdit, Texture> tipMapOf = null)
        {
            var shader = Compute;
            if (shader == null || accumulate == null || jobs == null) return false;
            RenderTexture slotScratch = null;
            try
            {
                foreach (var job in jobs)
                {
                    if (!IsActive(job)) continue;
                    foreach (var part in job.ShiftParts)
                    {
                        var edit = job.edit;
                        RenderTexture mask = part.mask;
                        if (!ReferenceEquals(part.labels, null))
                        {
                            edit = Preset.PresetCarriers.SlotEdit(job.edit, part.slot);
                            if (edit == null) continue;
                            mask = ExtractSlot(part, ref slotScratch);
                        }
                        if (mask == null) continue;
                        var p = ParamsFor(edit, part.stats, tipMapOf);
                        shader.SetTexture(s_kernelWeight, MaskId, mask);
                        shader.SetTexture(s_kernelWeight, WeightOutId, accumulate);
                        shader.SetInt(WidthId, accumulate.width);
                        shader.SetInt(HeightId, accumulate.height);
                        shader.SetInt(MaskWidthId, mask.width);
                        shader.SetInt(MaskHeightId, mask.height);
                        shader.SetFloat(StrengthId, p.strength);
                        shader.SetFloat(Strength2Id, p.strength2);
                        bool gradient = BindGradient(shader, s_kernelWeight, p, positionMap);
                        shader.SetInt(GradientInsideOnlyId, gradient && p.gradientInsideOnly ? 1 : 0);
                        // 画像入りなら画像の α も重みに掛ける（透明な所は効かない）。使わないときも Layer は何か束縛しておく
                        // IsActive 通過後なので Unity の == で十分
                        Texture layer = job.decal != null ? job.decal : Texture2D.whiteTexture;
                        shader.SetTexture(s_kernelWeight, LayerId, layer);
                        shader.SetInt(LayerWidthId, layer.width);
                        shader.SetInt(LayerHeightId, layer.height);
                        shader.SetInt(UseLayerId, job.decal != null ? 1 : 0);
                        shader.Dispatch(s_kernelWeight, Groups(accumulate.width), Groups(accumulate.height), 1);
                    }
                }
                return true;
            }
            finally
            {
                MaskTextures.Destroy(slotScratch);
            }
        }

        /// <summary>Run と同じ条件で位置マップを取る（グラデーション ON の編集が無ければ null）。PositionMap のキャッシュ所有なので解放しない</summary>
        internal static RenderTexture GetPositionMapIfNeeded(PipelineInput input, int width, int height)
        {
            if (input == null || input.root == null || input.renderers == null || !(HasGradient(input.jobs) || HasFlatten(input.jobs))) return null;
            return PositionMap.GetOrBuild(input.root, input.renderers, input.sourceAsset, width, height, FillIterations(input.jobs), input.triangleFilter);
        }

        // ── 作業 RT ──

        /// <summary>
        /// 元テクスチャを読み込み（PNG/JPG は直読み）、長辺 workingSize 以下（縦横比を保つ・元より大きくしない）の
        /// 線形の作業 RT へ写したものを返す。直読みできない形式（TGA/PSD 等）はインポート済みの資産を Blit で縮める。
        /// sRGB の資産は Blit のサンプリングで線形になる（作業 RT は Linear）。読めなければ null
        /// </summary>
        private static RenderTexture CreateSourceWorkTexture(Texture2D asset, int workingSize, bool useMipMap = false)
        {
            var handle = SourceTextureLoader.Acquire(asset, workingSize);
            try
            {
                if (handle == null || !handle.IsValid) return null;
                var texture = handle.Texture;
                ScaleToFit(texture.width, texture.height, workingSize, out int width, out int height);
                var rt = CreateWorkTexture(width, height, "ClickRecolor_Work", asset, useMipMap);
                // Blit は RenderTexture.active を切り替えたまま戻さないので元へ戻す
                var previous = RenderTexture.active;
                try
                {
                    Graphics.Blit(texture, rt);
                }
                catch
                {
                    DestroyWorkTexture(rt);
                    throw;
                }
                finally
                {
                    RenderTexture.active = previous;
                }
                return rt;
            }
            finally
            {
                handle?.Dispose();
            }
        }

        /// <summary>
        /// work（元テクスチャの作業 RT）に色調補正 adjust を焼き込んだ新しい作業 RT を返し、work は破棄する。adjust が null・work が null なら work をそのまま返す。
        /// 新しい RT のサンプラ設定は元テクスチャ samplerFrom から取る（CreateSourceWorkTexture と同じ）
        /// </summary>
        internal static RenderTexture ApplyLilColorAdjust(RenderTexture work, LilColorAdjust adjust, Texture2D samplerFrom, bool useMipMap)
        {
            if (work == null || adjust == null) return work;
            var shader = Compute;
            if (shader == null) return work;
            var dst = CreateWorkTexture(work.width, work.height, "ClickRecolor_Work", samplerFrom, useMipMap);
            try
            {
                shader.SetTexture(s_kernelLilColorAdjust, SrcId, work);
                shader.SetTexture(s_kernelLilColorAdjust, DstId, dst);
                shader.SetInt(WidthId, dst.width);
                shader.SetInt(HeightId, dst.height);
                shader.SetVector(AdjustHsvgId, adjust.hsvg);
                bool gradation = adjust.gradation != null && adjust.gradationStrength != 0f;
                // 使わないときもテクスチャは何か束縛する（未束縛の Texture2D は Dispatch で警告になる）
                shader.SetTexture(s_kernelLilColorAdjust, AdjustGradationId, gradation ? adjust.gradation : Texture2D.blackTexture);
                shader.SetFloat(AdjustGradationStrengthId, adjust.gradationStrength);
                shader.SetInt(UseAdjustGradationId, gradation ? 1 : 0);
                shader.SetTexture(s_kernelLilColorAdjust, AdjustMaskId, adjust.mask != null ? adjust.mask : Texture2D.whiteTexture);
                shader.SetInt(UseAdjustMaskId, adjust.mask != null ? 1 : 0);
                shader.Dispatch(s_kernelLilColorAdjust, Groups(dst.width), Groups(dst.height), 1);
            }
            catch
            {
                // work の持ち主はここ（呼び出し側は戻り値しか持たない）なので、失敗したときも破棄する
                DestroyWorkTexture(dst);
                DestroyWorkTexture(work);
                throw;
            }
            DestroyWorkTexture(work);
            return dst;
        }

        /// <summary>
        /// 土台 baseTexture を写した作業 RT。大きさ・サンプラ設定は元テクスチャの作業 RT（CreateSourceWorkTexture）と同じにする
        /// （選択マスク・位置マップは元テクスチャの作業サイズで作られ、結果も元テクスチャの代わりに束縛・圧縮されるため）。
        /// 土台が sRGB なら Blit のサンプリングで線形になる。読めなければ null
        /// </summary>
        private static RenderTexture CreateBaseWorkTexture(Texture baseTexture, Texture2D sourceAsset, int workingSize, bool useMipMap = false)
        {
            if (baseTexture == null || sourceAsset == null) return null;
            int width, height;
            // 元テクスチャの作業サイズは読み込み結果の大きさで決まる（インポート後サイズで頭打ち）。呼び出し側が同じ大きさで先に取っていればキャッシュに当たる
            using (var handle = SourceTextureLoader.Acquire(sourceAsset, workingSize))
            {
                if (handle == null || !handle.IsValid) return null;
                ScaleToFit(handle.Texture.width, handle.Texture.height, workingSize, out width, out height);
            }
            var rt = CreateWorkTexture(width, height, "ClickRecolor_Work", sourceAsset, useMipMap);
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(baseTexture, rt);
            }
            catch
            {
                DestroyWorkTexture(rt);
                throw;
            }
            finally
            {
                RenderTexture.active = previous;
            }
            return rt;
        }

        /// <summary>
        /// width×height を、縦横比を保って長辺が maxSize 以下になるよう縮めた大きさ（maxSize ≤ 0 か、既に収まっていればそのまま）。
        /// 丸め方は SourceTextureLoader の縮小と同じ
        /// </summary>
        internal static void ScaleToFit(int width, int height, int maxSize, out int scaledWidth, out int scaledHeight)
        {
            scaledWidth = width;
            scaledHeight = height;
            if (maxSize <= 0 || Mathf.Max(width, height) <= maxSize) return;
            float scale = (float)maxSize / Mathf.Max(width, height);
            scaledWidth = Mathf.Max(1, Mathf.RoundToInt(width * scale));
            scaledHeight = Mathf.Max(1, Mathf.RoundToInt(height * scale));
        }

        /// <summary>
        /// 作業 RT（ARGBHalf・Linear・enableRandomWrite）を作る。samplerFrom があればフィルタ・異方性・繰り返しの設定を写す
        /// （結果をマテリアルに束縛したときに元テクスチャと同じ見え方にする）。
        /// useMipMap なら mip 付きで作る（自動生成はしない。書き終えたら GenerateMips）。使い終わったら DestroyWorkTexture
        /// </summary>
        internal static RenderTexture CreateWorkTexture(
            int width, int height, string name, Texture samplerFrom = null, bool useMipMap = false)
        {
            var desc = new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGBHalf, 0)
            {
                sRGB = false,
                enableRandomWrite = true,
                useMipMap = useMipMap,
                autoGenerateMips = false,
                msaaSamples = 1,
            };
            var rt = new RenderTexture(desc)
            {
                name = name,
                hideFlags = HideFlags.HideAndDontSave,
                filterMode = samplerFrom != null ? samplerFrom.filterMode : FilterMode.Bilinear,
                wrapModeU = samplerFrom != null ? samplerFrom.wrapModeU : TextureWrapMode.Clamp,
                wrapModeV = samplerFrom != null ? samplerFrom.wrapModeV : TextureWrapMode.Clamp,
                anisoLevel = samplerFrom != null ? samplerFrom.anisoLevel : 1,
            };
            rt.Create();
            return rt;
        }

        /// <summary>
        /// source を縦横 divisor 分の 1 に縮めた新しい作業 RT（mip 付き・呼び出し側の所有。DestroyWorkTexture で破棄）。source は破棄しない。
        /// 「このパーツだけ」の画質: 色を変えるのは元の大きさで行い、結果だけ縮める（作業の大きさごと縮めると、はみ出し幅が元のテクスチャの上で広がって
        /// 隣の色まで選択に入り、明るさの統計＝見た目が変わる）
        /// </summary>
        internal static RenderTexture Downscale(RenderTexture source, int divisor, Texture samplerFrom)
        {
            if (source == null || divisor <= 1) return null;
            var dst = CreateWorkTexture(Mathf.Max(1, source.width / divisor), Mathf.Max(1, source.height / divisor), "ClickRecolor_Work", samplerFrom, useMipMap: true);
            BlitByHalves(source, dst);
            dst.GenerateMips();
            return dst;
        }

        /// <summary>
        /// source を dst の大きさにして写す。縮めるときは半分ずつ Blit する
        /// （Blit のバイリニアは 2×2 画素しか見ないので、一度に 1/4 以下へ縮めると間の画素を飛ばしてざらつく）
        /// </summary>
        internal static void BlitByHalves(Texture source, RenderTexture dst)
        {
            if (source == null || dst == null) return;
            var previous = RenderTexture.active;
            RenderTexture owned = null;
            try
            {
                Texture current = source;
                int width = source.width, height = source.height;
                while (width / 2 >= dst.width && height / 2 >= dst.height && (width / 2 > dst.width || height / 2 > dst.height))
                {
                    width /= 2;
                    height /= 2;
                    var half = RenderTexture.GetTemporary(new RenderTextureDescriptor(width, height, dst.format, 0)
                    {
                        sRGB = false, useMipMap = false, autoGenerateMips = false, msaaSamples = 1,
                    });
                    Graphics.Blit(current, half);
                    if (owned != null) RenderTexture.ReleaseTemporary(owned);
                    owned = half;
                    current = half;
                }
                Graphics.Blit(current, dst);
            }
            finally
            {
                if (owned != null) RenderTexture.ReleaseTemporary(owned);
                RenderTexture.active = previous;
            }
        }

        /// <summary>CreateWorkTexture・Run で得た RT を解放して破棄する（null は無視）</summary>
        internal static void DestroyWorkTexture(RenderTexture rt)
        {
            if (rt == null) return;
            if (RenderTexture.active == rt) RenderTexture.active = null;
            rt.Release();
            Object.DestroyImmediate(rt);
        }
    }
}
