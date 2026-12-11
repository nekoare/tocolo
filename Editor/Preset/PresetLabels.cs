using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Colors;
using Nekoare.ClickRecolor.Editor.Masks;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Preset
{
    /// <summary>
    /// プリセットの編集の枠の地図（PresetLabel.compute の C# ラッパー）。地図は RGBA8 で、画素ごとに
    /// r = 枠1 / 255、g = 枠2 / 255、b = 枠1 の重み、a = 島の基準ともう一方の端を詰めた値（AnchorCode）/ 255。どの枠でもない側・基準なしは 255。
    /// 色は ApplyOffset で地図 1 枚から変え、範囲の表示・マスクの書き出しでは Extract で 1 枠ずつ重みを取り出す
    /// </summary>
    internal static class PresetLabels
    {
        /// <summary>UV のすき間へ枠を広げる幅（px）</summary>
        internal const int Padding = 8;

        /// <summary>どの枠でもない画素の番号</summary>
        internal const int NoSlot = 255;

        /// <summary>どの種でもない・島の基準が無い画素の番号</summary>
        internal const int NoSeed = 255;

        /// <summary>境目のぼかし幅（2 つの種の垂直二等分面からの位置。種どうしの距離を 1 とする）</summary>
        internal const float BlendWidth = 0.3f;

        /// <summary>島ごとに種を数える地図の長辺。全解像度で数えると、大きいテクスチャで読み戻しと CPU の走査が重くなる</summary>
        internal const int CountMapMaxSize = 512;

        private const int ThreadGroupSize = 16;

        // Unity は配列の大きさを最初に渡した長さで決めてしまうので、短く渡すと後から種を増やしても読まれない。常に宣言と同じ長さで渡す
        private const int SeedArrayLength = 16;

        private static ComputeShader s_shader;
        private static int s_kernelLabel;
        private static int s_kernelDilate;
        private static int s_kernelExtract;
        private static int s_kernelSeed;
        private static int s_kernelStamp;
        private static int s_kernelOffset;
        private static int s_kernelBridgeBlur;
        private static readonly Vector4[] s_seeds = new Vector4[SeedArrayLength];
        private static readonly Vector4[] s_links = new Vector4[SeedArrayLength];
        private static readonly Vector4[] s_slotMaps = new Vector4[RecolorPresetEdit.MaxSlots];
        private static readonly Vector4[] s_slotBiases = new Vector4[RecolorPresetEdit.MaxSlots];
        private static readonly Vector4[] s_islandAnchorMaps = new Vector4[RecolorPresetEdit.MaxIslandJoins];
        private static readonly Vector4[] s_islandAnchorBiases = new Vector4[RecolorPresetEdit.MaxIslandJoins];
        private static readonly Vector4[] s_islandEndMaps = new Vector4[RecolorPresetEdit.MaxIslandJoins];
        private static readonly Vector4[] s_islandEndBiases = new Vector4[RecolorPresetEdit.MaxIslandJoins];
        private static RenderTexture s_noAnchors;

        private static readonly int SrcId = Shader.PropertyToID("Src");
        private static readonly int RangeId = Shader.PropertyToID("Range");
        private static readonly int AnchorsId = Shader.PropertyToID("Anchors");
        private static readonly int CoverageId = Shader.PropertyToID("Coverage");
        private static readonly int LabelsInId = Shader.PropertyToID("LabelsIn");
        private static readonly int StampId = Shader.PropertyToID("Stamp");
        private static readonly int OutId = Shader.PropertyToID("Out");
        private static readonly int OutMaskId = Shader.PropertyToID("OutMask");
        private static readonly int WidthId = Shader.PropertyToID("Width");
        private static readonly int HeightId = Shader.PropertyToID("Height");
        private static readonly int SeedsId = Shader.PropertyToID("Seeds");
        private static readonly int SeedLinksId = Shader.PropertyToID("SeedLinks");
        private static readonly int SeedCountId = Shader.PropertyToID("SeedCount");
        private static readonly int LightnessWeightId = Shader.PropertyToID("LightnessWeight");
        private static readonly int ChromaWeightId = Shader.PropertyToID("ChromaWeight");
        private static readonly int MaxDistanceId = Shader.PropertyToID("MaxDistance");
        private static readonly int BlendWidthId = Shader.PropertyToID("BlendWidth");
        private static readonly int SlotId = Shader.PropertyToID("Slot");
        private static readonly int AnchorId = Shader.PropertyToID("Anchor");
        private static readonly int SlotMapsId = Shader.PropertyToID("SlotMaps");
        private static readonly int UseAnchorsId = Shader.PropertyToID("UseAnchors");
        private static readonly int SlotBiasesId = Shader.PropertyToID("SlotBiases");
        private static readonly int ReferenceLightnessId = Shader.PropertyToID("ReferenceLightness");
        private static readonly int ShadeSigmaId = Shader.PropertyToID("ShadeSigma");
        private static readonly int ShadeFloorId = Shader.PropertyToID("ShadeFloor");
        private static readonly int BridgeInId = Shader.PropertyToID("BridgeIn");
        private static readonly int BridgeLightnessId = Shader.PropertyToID("BridgeLightness");
        private static readonly int BlurStepId = Shader.PropertyToID("BlurStep");
        private static readonly int BlurRadiusId = Shader.PropertyToID("BlurRadius");
        private static readonly int BlurFromSrcId = Shader.PropertyToID("BlurFromSrc");
        private static readonly int StrengthId = Shader.PropertyToID("Strength");
        private static readonly int GammaId = Shader.PropertyToID("Gamma");
        private static readonly int ShadowDepthId = Shader.PropertyToID("ShadowDepth");
        private static readonly int SmudgeSuppressionId = Shader.PropertyToID("SmudgeSuppression");
        private static readonly int IslandsId = Shader.PropertyToID("Islands");
        private static readonly int UseIslandsId = Shader.PropertyToID("UseIslands");
        private static readonly int IslandAnchorMapsId = Shader.PropertyToID("IslandAnchorMaps");
        private static readonly int IslandAnchorBiasesId = Shader.PropertyToID("IslandAnchorBiases");
        private static readonly int IslandEndMapsId = Shader.PropertyToID("IslandEndMaps");
        private static readonly int IslandEndBiasesId = Shader.PropertyToID("IslandEndBiases");

        /// <summary>ぼかしの半径の下限（画素）。小さなテクスチャでも細かい明暗をならす</summary>
        internal const int MinBridgeBlurRadius = 2;

        private static ComputeShader Compute
        {
            get
            {
                if (s_shader == null)
                {
                    s_shader = ShaderAssets.Load(ShaderAssets.PresetLabelGuid);
                    if (s_shader != null)
                    {
                        s_kernelLabel = s_shader.FindKernel("CSPresetLabel");
                        s_kernelDilate = s_shader.FindKernel("CSPresetDilate");
                        s_kernelExtract = s_shader.FindKernel("CSPresetExtract");
                        s_kernelSeed = s_shader.FindKernel("CSPresetSeed");
                        s_kernelStamp = s_shader.FindKernel("CSPresetStampAnchor");
                        s_kernelOffset = s_shader.FindKernel("CSPresetOffset");
                        s_kernelBridgeBlur = s_shader.FindKernel("CSPresetBridgeBlur");
                    }
                }
                return s_shader;
            }
        }

        internal static bool IsAvailable =>
            SystemInfo.supportsComputeShaders
            && SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.R8)
            && SystemInfo.SupportsRandomWriteOnRenderTextureFormat(RenderTextureFormat.ARGB32)
            && Compute != null;

        /// <summary>
        /// 枠の地図（RGBA8・sourceLinear と同じ大きさ）。範囲の被覆 rangeCoverage の中の画素を、いちばん近い種の枠にし
        /// （PresetSplit.Nearest と同じ式）、2 番目に近い種の枠との境目をぼかす。anchors（島の基準の種の地図、BuildAnchors）があれば、
        /// 島の基準の明るさ違いの種を基準の枠へ寄せる。全体の被覆 fullCoverage の外（UV のすき間）へ Padding 画素まで広げる。
        /// 種は MaxSeeds 個まで使う。枠の番号が無い・0〜MaxSlots−1 の外の種に近い画素はどの枠にも入らない。
        /// 返した RT は呼び出し側の所有（MaskTextures.Destroy）。GPU が使えない・被覆の大きさが違えば null
        /// </summary>
        internal static RenderTexture Build(
            RenderTexture sourceLinear, RenderTexture rangeCoverage, RenderTexture fullCoverage, RenderTexture anchors, RecolorPresetEdit preset)
        {
            if (sourceLinear == null || rangeCoverage == null || fullCoverage == null || preset == null || !IsAvailable) return null;
            int width = sourceLinear.width, height = sourceLinear.height;
            if (!SameSize(rangeCoverage, width, height) || !SameSize(fullCoverage, width, height)) return null;
            if (anchors != null && !SameSize(anchors, width, height)) return null;

            var labels = CreateLabels(width, height);
            try
            {
                Label(sourceLinear, rangeCoverage, anchors, labels, preset);
                Dilate(labels, fullCoverage, Padding);
                return labels;
            }
            catch
            {
                MaskTextures.Destroy(labels);
                throw;
            }
        }

        /// <summary>
        /// 種の地図（R8・sourceLinear と同じ大きさ）。範囲の中の画素にいちばん近い種の番号 / 255、範囲の外・どの種からも遠い画素は NoSeed。
        /// 返した RT は呼び出し側の所有。GPU が使えなければ null
        /// </summary>
        internal static RenderTexture BuildSeedMap(RenderTexture sourceLinear, RenderTexture rangeCoverage, RecolorPresetEdit preset)
        {
            if (sourceLinear == null || rangeCoverage == null || preset == null || !IsAvailable) return null;
            if (!SameSize(rangeCoverage, sourceLinear.width, sourceLinear.height)) return null;
            var map = MaskTextures.Create(sourceLinear.width, sourceLinear.height, "ClickRecolor_PresetSeeds");
            try
            {
                var shader = Compute;
                SetSeeds(shader, preset);
                shader.SetTexture(s_kernelSeed, SrcId, sourceLinear);
                shader.SetTexture(s_kernelSeed, RangeId, rangeCoverage);
                shader.SetTexture(s_kernelSeed, OutMaskId, map);
                shader.SetInt(WidthId, map.width);
                shader.SetInt(HeightId, map.height);
                shader.Dispatch(s_kernelSeed, Groups(map.width), Groups(map.height), 1);
                return map;
            }
            catch
            {
                MaskTextures.Destroy(map);
                throw;
            }
        }

        /// <summary>
        /// 島の基準ともう一方の端を 1 つの 8 bit に詰めた値（上位 4 bit が基準、下位 4 bit が端、端が無ければ 15）。
        /// 地図を RGBA8 のまま 1 チャンネルで持つため。種は最大 12 個なので 4 bit に入る
        /// </summary>
        internal static int AnchorCode(int anchor, int farEnd) => anchor * 16 + (farEnd >= 0 ? farEnd : NoPackedSeed);

        private const int NoPackedSeed = 15;

        /// <summary>
        /// 島の基準の種の地図（R8、width×height）。rangeUsers の各サブメッシュの島（UvChartDetector）ごとに、
        /// 種の地図 seedMap を長辺 CountMapMaxSize へ縮めた物で種を数えて基準を決め（PresetIslands.ChooseAnchor）、
        /// 島のもう一方の端（PresetIslands.ChooseFarEnd）も選び、島の三角形を AnchorCode（基準 × 16 + 端）で塗る。どの島でもない画素は NoSeed。
        /// 左右で UV を重ねた島などで塗る所が重なったら、後に塗った島の基準になる。
        /// 返した RT は呼び出し側の所有。作れなければ null（そのときは島ごとの置き換えをせずに地図を作る）
        /// </summary>
        internal static RenderTexture BuildAnchors(
            RenderTexture seedMap,
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> rangeUsers,
            RecolorPresetEdit preset)
        {
            if (seedMap == null || rangeUsers == null || preset?.seeds == null || !IsAvailable || !UvRasterizer.IsAvailable || !Morphology.IsAvailable) return null;
            int seedCount = Mathf.Min(preset.seeds.Count, RecolorPresetEdit.MaxSeeds);
            if (seedCount == 0) return null;
            int width = seedMap.width, height = seedMap.height;

            ColorMaskBuilder.ScaleToFit(width, height, CountMapMaxSize, out int countWidth, out int countHeight);
            var counts = ReadPointSampled(seedMap, countWidth, countHeight);
            var seeds = preset.seeds.GetRange(0, seedCount);
            var links = PresetIslands.ShadeLinks(seeds, preset.referenceLightness);

            // 島の値（基準 × 16 + もう一方の端）ごとに、その値の島の三角形（テクセル座標）を集める
            var trianglesOfCode = new Dictionary<int, List<Vector2>>();
            var seedSlots = preset.seedSlots ?? new List<int>();
            foreach (var user in rangeUsers)
            {
                if (user.mesh == null) continue;
                var table = UvChartDetector.GetOrBuild(user.mesh, user.submesh);
                if (table == null) continue;
                var uv = user.mesh.uv;
                var triangles = user.mesh.GetTriangles(user.submesh);
                if (uv == null || uv.Length == 0) continue;
                var perChart = PresetIslands.CountSeedsPerChart(counts, countWidth, countHeight, uv, triangles, table.chartOfTriangle, table.chartCount,
                    user.uvScale, user.uvOffset, seedCount);
                var codeOfChart = new int[table.chartCount];
                for (int chart = 0; chart < table.chartCount; chart++)
                {
                    int anchor = PresetIslands.ChooseAnchor(perChart[chart], seeds, links, preset.referenceLightness);
                    int farEnd = PresetIslands.ChooseFarEnd(perChart[chart], seeds, links, anchor, seedSlots, preset.referenceLightness);
                    codeOfChart[chart] = anchor < 0 ? -1 : AnchorCode(anchor, farEnd);
                }
                for (int t = 0; t < table.chartOfTriangle.Length; t++)
                {
                    int code = codeOfChart[table.chartOfTriangle[t]];
                    if (code < 0) continue;
                    if (!trianglesOfCode.TryGetValue(code, out var list)) trianglesOfCode[code] = list = new List<Vector2>();
                    UvRasterizer.AppendTriangle(list, uv, triangles, t, width, height, user.uvScale, user.uvOffset);
                }
            }

            var anchors = MaskTextures.Create(width, height, "ClickRecolor_PresetAnchors");
            var stamp = MaskTextures.GetTemporary(width, height);
            try
            {
                Fill(anchors, NoSeed);
                var shader = Compute;
                foreach (var pair in trianglesOfCode)
                {
                    UvRasterizer.Clear(stamp);
                    UvRasterizer.Draw(stamp, pair.Value);
                    // 三角形の縁の塗り残し（画素中心の丸め）を埋める。残すと島の中に置き換えの掛からない点が並ぶ
                    Morphology.Close(stamp, 1);
                    shader.SetTexture(s_kernelStamp, StampId, stamp);
                    shader.SetTexture(s_kernelStamp, OutMaskId, anchors);
                    shader.SetInt(WidthId, width);
                    shader.SetInt(HeightId, height);
                    shader.SetInt(AnchorId, pair.Key);
                    shader.Dispatch(s_kernelStamp, Groups(width), Groups(height), 1);
                }
                return anchors;
            }
            catch
            {
                MaskTextures.Destroy(anchors);
                throw;
            }
            finally
            {
                RenderTexture.ReleaseTemporary(stamp);
            }
        }

        /// <summary>
        /// 「同じ色にする」の島の上書きの地図（R8・width×height）。islandJoins の k 番目の 1 つ目の島に k / 255、ほかは NoSeed。
        /// 1 つ目の Renderer が範囲に無い・このテクスチャを使わない・三角形が外の上書きは塗らない。1 つも塗らなければ null。
        /// 色は描くたびに ApplyOffset で決めるので、地図は島の場所だけで決まる
        /// </summary>
        internal static RenderTexture BuildIslands(int width, int height, IReadOnlyCollection<Renderer> rangeRenderers,
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> rangeUsers, RecolorPresetEdit preset)
        {
            if (preset?.islandJoins == null || preset.islandJoins.Count == 0 || rangeRenderers == null || rangeUsers == null) return null;
            if (!IsAvailable || !UvRasterizer.IsAvailable || !Morphology.IsAvailable) return null;
            var trianglesOfJoin = new Dictionary<int, List<Vector2>>();
            int count = Mathf.Min(preset.islandJoins.Count, RecolorPresetEdit.MaxIslandJoins);
            for (int k = 0; k < count; k++)
            {
                var join = preset.islandJoins[k];
                if (join.renderer == null || !Contains(rangeRenderers, join.renderer)) continue;
                var mesh = RendererMeshAccess.GetSharedMesh(join.renderer);
                int chart = PresetJoins.ChartOf(mesh, join.submesh, join.triangle);
                if (chart < 0 || mesh.uv == null || mesh.uv.Length == 0) continue;
                var table = UvChartDetector.GetOrBuild(mesh, join.submesh);
                var uv = mesh.uv;
                var triangles = mesh.GetTriangles(join.submesh);
                foreach (var user in rangeUsers)
                {
                    if (user.mesh != mesh || user.submesh != join.submesh) continue;
                    if (!trianglesOfJoin.TryGetValue(k, out var list)) trianglesOfJoin[k] = list = new List<Vector2>();
                    for (int t = 0; t < table.chartOfTriangle.Length; t++)
                    {
                        if (table.chartOfTriangle[t] == chart) UvRasterizer.AppendTriangle(list, uv, triangles, t, width, height, user.uvScale, user.uvOffset);
                    }
                }
            }
            if (trianglesOfJoin.Count == 0) return null;

            var islands = MaskTextures.Create(width, height, "ClickRecolor_PresetIslands");
            var stamp = MaskTextures.GetTemporary(width, height);
            try
            {
                Fill(islands, NoSeed);
                var shader = Compute;
                foreach (var pair in trianglesOfJoin)
                {
                    UvRasterizer.Clear(stamp);
                    UvRasterizer.Draw(stamp, pair.Value);
                    // BuildAnchors と同じく、三角形の縁の塗り残しを埋める（島の中に上書きの掛からない点が並ばないように）
                    Morphology.Close(stamp, 1);
                    shader.SetTexture(s_kernelStamp, StampId, stamp);
                    shader.SetTexture(s_kernelStamp, OutMaskId, islands);
                    shader.SetInt(WidthId, width);
                    shader.SetInt(HeightId, height);
                    shader.SetInt(AnchorId, pair.Key);
                    shader.Dispatch(s_kernelStamp, Groups(width), Groups(height), 1);
                }
                return islands;
            }
            catch
            {
                MaskTextures.Destroy(islands);
                throw;
            }
            finally
            {
                RenderTexture.ReleaseTemporary(stamp);
            }
        }

        private static bool Contains(IReadOnlyCollection<Renderer> renderers, Renderer renderer)
        {
            foreach (var r in renderers) if (r == renderer) return true;
            return false;
        }

        /// <summary>labels の枠 slot の重み（0〜1）を dst（R8・enableRandomWrite・labels と同じ大きさ）へ書く。slot が負ならどれかの枠に入っている重み</summary>
        internal static void Extract(RenderTexture labels, int slot, RenderTexture dst)
        {
            var shader = Compute;
            if (shader == null || labels == null || dst == null) return;
            shader.SetTexture(s_kernelExtract, LabelsInId, labels);
            shader.SetTexture(s_kernelExtract, OutMaskId, dst);
            shader.SetInt(WidthId, dst.width);
            shader.SetInt(HeightId, dst.height);
            shader.SetInt(SlotId, slot);
            shader.Dispatch(s_kernelExtract, Groups(dst.width), Groups(dst.height), 1);
        }

        /// <summary>
        /// src（線形の作業 RT・labels と同じ大きさ）の、地図 labels のどれかの枠に入る画素を枠の色へずらして dst（enableRandomWrite・同じ大きさ）へ書く。
        /// 枠ごとの変え方は、陰影の座標（PresetSplit.Embed）で、その枠のいちばん前の種の色を枠の色へ移すもの（PresetSplit.SlotMap）。
        /// 同じ枠の種どうしは同じ変え方なので、枠の中の陰影やグラデーションはそのまま残る。どの枠にも入らない画素は src のまま
        /// </summary>
        internal static void ApplyOffset(Texture src, RenderTexture labels, RenderTexture islands, RenderTexture dst, RecolorPresetEdit preset)
        {
            var shader = Compute;
            if (shader == null || src == null || labels == null || dst == null || preset == null) return;
            SetSeeds(shader, preset);
            SetLinks(shader, preset, true);
            SetSlotMaps(preset);
            shader.SetVectorArray(SlotMapsId, s_slotMaps);
            shader.SetVectorArray(SlotBiasesId, s_slotBiases);
            SetIslandOverrides(shader, preset);
            shader.SetTexture(s_kernelOffset, IslandsId, islands != null ? islands : NoAnchors);
            shader.SetInt(UseIslandsId, islands != null ? 1 : 0);
            shader.SetFloat(ReferenceLightnessId, preset.referenceLightness);
            shader.SetFloat(ShadeSigmaId, PresetSplit.ShadeSigma);
            shader.SetFloat(ShadeFloorId, PresetSplit.ShadeFloor);
            shader.SetFloat(StrengthId, Mathf.Clamp01(preset.strength));
            shader.SetFloat(GammaId, Mathf.Clamp(preset.gamma, 0.1f, 2f));
            shader.SetFloat(ShadowDepthId, Mathf.Clamp(preset.shadowDepth, 0f, 2f));
            shader.SetFloat(SmudgeSuppressionId, Mathf.Clamp01(preset.smudgeSuppression));
            shader.SetInt(WidthId, dst.width);
            shader.SetInt(HeightId, dst.height);
            var bridge = MaskTextures.GetTemporary(dst.width, dst.height, RenderTextureFormat.RHalf);
            var across = MaskTextures.GetTemporary(dst.width, dst.height, RenderTextureFormat.RHalf);
            try
            {
                BlurBridgeLightness(shader, src, labels, bridge, across, preset.boundaryBlur);
                shader.SetTexture(s_kernelOffset, SrcId, src);
                shader.SetTexture(s_kernelOffset, LabelsInId, labels);
                shader.SetTexture(s_kernelOffset, BridgeLightnessId, bridge);
                shader.SetTexture(s_kernelOffset, OutId, dst);
                shader.Dispatch(s_kernelOffset, Groups(dst.width), Groups(dst.height), 1);
            }
            finally
            {
                RenderTexture.ReleaseTemporary(across);
                RenderTexture.ReleaseTemporary(bridge);
            }
        }

        /// <summary>
        /// 島の 2 色をつなぐ t に使う明るさを、同じ島の画素だけで横・縦にぼかして bridge に書く（across は途中の一時 RT）。
        /// 先に明るさだけを bridge へ書き出し、横で across へ、縦で bridge へ戻す
        /// </summary>
        private static void BlurBridgeLightness(ComputeShader shader, Texture src, RenderTexture labels, RenderTexture bridge, RenderTexture across,
            float boundaryBlur)
        {
            shader.SetTexture(s_kernelBridgeBlur, SrcId, src);
            shader.SetTexture(s_kernelBridgeBlur, LabelsInId, labels);

            shader.SetInt(BlurRadiusId, 0);
            shader.SetInts(BlurStepId, 1, 0);
            shader.SetInt(BlurFromSrcId, 1);
            // この回は BridgeIn を読まないが、書き先と同じ RT を読む側にも付けると D3D11 では片方が外されるので、別の RT を付けておく
            shader.SetTexture(s_kernelBridgeBlur, BridgeInId, across);
            shader.SetTexture(s_kernelBridgeBlur, OutMaskId, bridge);
            shader.Dispatch(s_kernelBridgeBlur, Groups(bridge.width), Groups(bridge.height), 1);

            float fraction = PresetApply.ClampBoundaryBlur(boundaryBlur);
            if (fraction <= 0f) return;
            int radius = Mathf.Max(MinBridgeBlurRadius, Mathf.RoundToInt(bridge.width * fraction));
            shader.SetInt(BlurRadiusId, radius);
            shader.SetInt(BlurFromSrcId, 0);
            BlurOnce(shader, bridge, across, 1, 0);
            BlurOnce(shader, across, bridge, 0, 1);
        }

        private static void BlurOnce(ComputeShader shader, RenderTexture from, RenderTexture to, int stepX, int stepY)
        {
            shader.SetInts(BlurStepId, stepX, stepY);
            shader.SetTexture(s_kernelBridgeBlur, BridgeInId, from);
            shader.SetTexture(s_kernelBridgeBlur, OutMaskId, to);
            shader.Dispatch(s_kernelBridgeBlur, Groups(to.width), Groups(to.height), 1);
        }

        private static void SetSlotMaps(RecolorPresetEdit preset)
        {
            System.Array.Clear(s_slotMaps, 0, s_slotMaps.Length);
            System.Array.Clear(s_slotBiases, 0, s_slotBiases.Length);
            if (preset.seeds == null || preset.seedSlots == null || preset.slotColors == null) return;
            int count = Mathf.Min(preset.seeds.Count, preset.seedSlots.Count, RecolorPresetEdit.MaxSeeds, SeedArrayLength);
            var done = new bool[s_slotMaps.Length];
            for (int i = 0; i < count; i++)
            {
                int slot = preset.seedSlots[i];
                if (slot < 0 || slot >= s_slotMaps.Length || slot >= preset.slotColors.Count || done[slot]) continue;
                done[slot] = true;
                var target = preset.slotColors[slot].linear;
                var targetLab = Adjusted(OklabConverter.LinearRGBToOklab(new Vector3(target.r, target.g, target.b)), preset);
                float chromaFloor = PresetSplit.SlotChromaFloor(preset.seeds, preset.seedSlots, slot, preset.referenceLightness);
                (s_slotMaps[slot], s_slotBiases[slot]) = PresetSplit.SlotMap(preset.seeds[i], targetLab, preset.referenceLightness, chromaFloor);
                // z に目標の明るさを入れる（島の 2 色をつなぐ幅を、目標の明るさの差に合わせて広げるため）
                s_slotBiases[slot].z = targetLab.x;
            }
        }

        /// <summary>島の上書きの変え方をシェーダーへ渡す（SetSlotMaps のあとに呼ぶ。2 つ目の島の今の色は枠の変え方で決まるため）。効かない上書きは w = 0</summary>
        private static void SetIslandOverrides(ComputeShader shader, RecolorPresetEdit preset)
        {
            System.Array.Clear(s_islandAnchorMaps, 0, s_islandAnchorMaps.Length);
            System.Array.Clear(s_islandAnchorBiases, 0, s_islandAnchorBiases.Length);
            System.Array.Clear(s_islandEndMaps, 0, s_islandEndMaps.Length);
            System.Array.Clear(s_islandEndBiases, 0, s_islandEndBiases.Length);
            int count = preset.islandJoins == null ? 0 : Mathf.Min(preset.islandJoins.Count, RecolorPresetEdit.MaxIslandJoins);
            int seedCount = preset.seeds == null ? 0 : Mathf.Min(preset.seeds.Count, RecolorPresetEdit.MaxSeeds);
            var seeds = seedCount > 0 ? preset.seeds.GetRange(0, seedCount) : new List<Vector3>();
            for (int k = 0; k < count; k++)
            {
                var resolved = PresetIslandJoins.Resolve(preset.islandJoins[k], seeds, preset.seedSlots, s_slotMaps, s_slotBiases,
                    preset.lightnessWeight, preset.chromaWeight, preset.referenceLightness,
                    Mathf.Clamp(preset.shadowDepth, 0f, 2f), Mathf.Clamp01(preset.smudgeSuppression));
                if (!resolved.HasValue) continue;
                var o = resolved.Value;
                s_islandAnchorMaps[k] = new Vector4(o.anchorMap.x, o.anchorMap.y, o.anchorMap.z, 1f);
                s_islandAnchorBiases[k] = o.anchorBias;
                s_islandEndMaps[k] = new Vector4(o.endMap.x, o.endMap.y, o.endMap.z, o.hasEnd ? 1f : 0f);
                s_islandEndBiases[k] = o.endBias;
            }
            shader.SetVectorArray(IslandAnchorMapsId, s_islandAnchorMaps);
            shader.SetVectorArray(IslandAnchorBiasesId, s_islandAnchorBiases);
            shader.SetVectorArray(IslandEndMapsId, s_islandEndMaps);
            shader.SetVectorArray(IslandEndBiasesId, s_islandEndBiases);
        }

        /// <summary>
        /// 当てたあとの「明るさ」「彩度」を枠の目標の色に掛ける（Oklab で、明るさは足し、色味は倍）。
        /// 変えたあとの画素に掛けないのは、目標の色から陰影の座標での変え方を作り直せば、陰影の付き方がそのまま新しい色に乗るため
        /// </summary>
        private static Vector3 Adjusted(Vector3 targetLab, RecolorPresetEdit preset)
        {
            float lightness = Mathf.Clamp01(targetLab.x + Mathf.Clamp(preset.brightness, -0.5f, 0.5f));
            float saturation = Mathf.Clamp(preset.saturation, 0f, 2f);
            return new Vector3(lightness, targetLab.y * saturation, targetLab.z * saturation);
        }

        internal static RenderTexture CreateLabels(int width, int height)
            => MaskTextures.Create(width, height, "ClickRecolor_PresetLabels", RenderTextureFormat.ARGB32);

        private static bool SameSize(RenderTexture rt, int width, int height) => rt.width == width && rt.height == height;

        private static void Label(RenderTexture source, RenderTexture range, RenderTexture anchors, RenderTexture dst, RecolorPresetEdit preset)
        {
            var shader = Compute;
            SetSeeds(shader, preset);
            SetLinks(shader, preset, anchors != null);
            shader.SetTexture(s_kernelLabel, SrcId, source);
            shader.SetTexture(s_kernelLabel, RangeId, range);
            shader.SetTexture(s_kernelLabel, AnchorsId, anchors != null ? anchors : NoAnchors);
            shader.SetInt(UseAnchorsId, anchors != null ? 1 : 0);
            shader.SetTexture(s_kernelLabel, OutId, dst);
            shader.SetInt(WidthId, dst.width);
            shader.SetInt(HeightId, dst.height);
            shader.SetFloat(BlendWidthId, BlendWidth);
            shader.Dispatch(s_kernelLabel, Groups(dst.width), Groups(dst.height), 1);
        }

        /// <summary>明るさ違いの関係（種ごとのビット列）をシェーダーへ渡す。use が false なら関係なし（島の基準で置き換えない）</summary>
        private static void SetLinks(ComputeShader shader, RecolorPresetEdit preset, bool use)
        {
            int count = preset.seeds != null ? Mathf.Min(preset.seeds.Count, RecolorPresetEdit.MaxSeeds, SeedArrayLength) : 0;
            System.Array.Clear(s_links, 0, s_links.Length);
            if (use && count > 0)
            {
                var links = PresetIslands.ShadeLinks(preset.seeds.GetRange(0, count), preset.referenceLightness);
                for (int i = 0; i < count; i++)
                {
                    int bits = 0;
                    for (int j = 0; j < count; j++) if (links[i, j]) bits |= 1 << j;
                    s_links[i] = new Vector4(bits, 0f, 0f, 0f);
                }
            }
            shader.SetVectorArray(SeedLinksId, s_links);
        }

        /// <summary>種（xyz = Oklab、w = 枠の番号）と測り方をシェーダーへ渡す</summary>
        private static void SetSeeds(ComputeShader shader, RecolorPresetEdit preset)
        {
            System.Array.Clear(s_seeds, 0, s_seeds.Length);
            int count = preset.seeds != null ? Mathf.Min(preset.seeds.Count, RecolorPresetEdit.MaxSeeds, SeedArrayLength) : 0;
            for (int i = 0; i < count; i++)
            {
                // 枠の無い種も残す（外すと、その種に近い画素が別の種の枠へ流れ込む）
                int slot = preset.seedSlots != null && i < preset.seedSlots.Count ? preset.seedSlots[i] : -1;
                if (slot < 0 || slot >= RecolorPresetEdit.MaxSlots) slot = NoSlot;
                var seed = preset.seeds[i];
                s_seeds[i] = new Vector4(seed.x, seed.y, seed.z, slot);
            }
            shader.SetVectorArray(SeedsId, s_seeds);
            shader.SetInt(SeedCountId, count);
            shader.SetFloat(LightnessWeightId, preset.lightnessWeight);
            shader.SetFloat(ChromaWeightId, preset.chromaWeight);
            shader.SetFloat(MaxDistanceId, preset.maxDistance);
        }

        // 島の基準の地図が無いときに渡す 1×1 の「基準なし」。Texture を渡さないとカーネルが動かないので、置き換えなしの値を渡す
        private static RenderTexture NoAnchors
        {
            get
            {
                if (s_noAnchors == null || !s_noAnchors.IsCreated())
                {
                    s_noAnchors = MaskTextures.Create(1, 1, "ClickRecolor_PresetNoAnchors");
                    Fill(s_noAnchors, NoSeed);
                }
                return s_noAnchors;
            }
        }

        private static void Fill(RenderTexture rt, int value)
        {
            var bytes = new byte[rt.width * rt.height];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)value;
            FloodFill.WriteR8(bytes, rt);
        }

        /// <summary>
        /// 番号の地図 map を width×height へ最近傍で縮めて読み戻す。番号は混ぜると別の番号になるので、
        /// 双線形で縮めない（隣の種の番号の中間が、関係の無い種の番号になる）
        /// </summary>
        private static byte[] ReadPointSampled(RenderTexture map, int width, int height)
        {
            if (map.width == width && map.height == height) return FloodFill.ReadR8(map);
            var small = MaskTextures.GetTemporary(width, height);
            var previousFilter = map.filterMode;
            var previousActive = RenderTexture.active;
            try
            {
                map.filterMode = FilterMode.Point;
                Graphics.Blit(map, small);
                return FloodFill.ReadR8(small);
            }
            finally
            {
                map.filterMode = previousFilter;
                RenderTexture.active = previousActive;
                RenderTexture.ReleaseTemporary(small);
            }
        }

        /// <summary>labels を全体の被覆 coverage の外へ r 画素広げる（1 画素ずつ r 回）</summary>
        private static void Dilate(RenderTexture labels, RenderTexture coverage, int r)
        {
            if (r <= 0) return;
            var shader = Compute;
            var tmp = CreateLabels(labels.width, labels.height);
            try
            {
                shader.SetTexture(s_kernelDilate, CoverageId, coverage);
                shader.SetInt(WidthId, labels.width);
                shader.SetInt(HeightId, labels.height);
                RenderTexture src = labels;
                RenderTexture dst = tmp;
                for (int i = 0; i < r; i++)
                {
                    shader.SetTexture(s_kernelDilate, LabelsInId, src);
                    shader.SetTexture(s_kernelDilate, OutId, dst);
                    shader.Dispatch(s_kernelDilate, Groups(labels.width), Groups(labels.height), 1);
                    (src, dst) = (dst, src);
                }
                if (src != labels) Graphics.CopyTexture(src, labels);
            }
            finally
            {
                MaskTextures.Destroy(tmp);
            }
        }

        private static int Groups(int size) => (size + ThreadGroupSize - 1) / ThreadGroupSize;
    }
}
