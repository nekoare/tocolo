using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using nadena.dev.ndmf.preview;
using Nekoare.ClickRecolor.Editor.Decal;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.Picking;
using Nekoare.ClickRecolor.Editor.Pipeline;
using UnityEngine;
using GroupData = Nekoare.ClickRecolor.Editor.NDMF.RecolorPreview.GroupData;
using Object = UnityEngine.Object;

namespace Nekoare.ClickRecolor.Editor.NDMF
{
    /// <summary>
    /// 「画像を入れる」第 2 段（重ね貼り。設計 docs/plans/2026-10-04-tocolo-decal-overlay-design.md）の NDMF プレビュー。
    /// NDMF プレビューは Renderer を足せないので、プロキシのメッシュを「元の複製＋重ね貼りサブメッシュ（DecalOverlayMesh）」に差し替え、
    /// マテリアル配列の末尾に重ね貼りマテリアル（DecalOverlayMaterial。_MainTex = DecalImageBuilder の画像）を足す。
    /// RecolorPreview の後段に登録するので、マテリアルの複製元は色変え・ハイライト後のプロキシのマテリアルになる。
    /// Renderer ごとの組み立て（スロット・表示用メッシュ・画像・連鎖）は有料版のビルドと共用の DecalOverlayAssembler にあり、ここは観測とノードだけを持つ。
    /// 上流（RecolorPreview）が作り直されただけ（色スライダー等）なら Refresh で表示用メッシュと画像を引き継ぎ、マテリアルだけ作り直す
    /// （顔メッシュのブレンドシェイプ複製を毎回走らせないため）。Refresh の updatedAspects は上流が Create されるたびに Everything になるので使わず、
    /// プロキシのメッシュが元の sharedMesh のままか（上流が本当にメッシュを差し替えていないか）で引き継げるかを決める。
    /// 重ね貼りの編集の色・グラデーションだけ変わったとき（編集の「見た目」EditHash.Look）も Refresh で引き継ぎ、
    /// 画像の下地（DecalImageBase）から色の段だけ掛け直す。表示用メッシュ・選択マスクの読み戻し・投影は「形」（EditHash.Shape）が変わったときだけ作り直す
    /// （ユーザー要望 2026-10-06「画像を入れるの色変更・グラデーションが重い」）。
    ///
    /// 既知の制限:
    /// - 姿勢（ボーン・Transform）は観測しない。アニメーションでポーズを変えた後は、別の変更が起きるまで三角形の選び方・投影は古いまま
    ///   （表示用メッシュはバインドポーズに足しているので、スキニング・ブレンドシェイプでの追従はする）
    /// - 上流のフィルタがメッシュを差し替えている Renderer には貼らない（髪用の入口はキメラヘアマスターの後なので、その FakeShadow・メッシュ変形を
    ///   使っている髪にはプレビューで出ない。ビルドは髪ツールの後のメッシュに貼るので出る）。
    ///   ただし上流の RecolorPreview が「このパーツだけ」で分けたメッシュ（SplitMeshCache）は、元のメッシュに貼ってから同じ分け方を
    ///   表示用メッシュに掛ける（FollowSplit。ビルドの「重ね貼り→分割」と同じ順）
    /// - マテリアル数がサブメッシュ数より少ない（描かれないサブメッシュがある）Renderer には貼らない。
    ///   多い（余分なマテリアルで最後のサブメッシュを重ね描きする）Renderer は、表示用メッシュで最後のサブメッシュを複製して数を揃えてから貼る
    /// - 1 つの Renderer で対象テクスチャを使うスロットが複数あり Tiling/Offset が違うとき、画像の選択マスクは最初のスロットの Tiling/Offset で引く
    ///   （DecalOverlayMesh.Build はスロットを 1 つのサブメッシュにまとめるため）
    /// - 画像の箱のドラッグ中（BoxDragState.Decal.IsFor）は作り直さない: ドラッグを始めたときに 1 回だけ対象スロットの三角形を向きに関係なくすべて複製し、
    ///   以後は OnFrame で、今の箱で「表を向き、箱と交わる」三角形の並びと投影 UV（UV0）だけを書き換えて追従させる（ふだんと同じ判定なので回転しても見切れない。
    ///   実機 2026-10-04「追従性が悪すぎる」「回転で見切れる」）。そのため EditHash はドラッグ中の重ね貼りの編集では箱の値を畳まない（BoxDragState.DecalIsOverlay）。
    ///   ドラッグ中の近似: 画像は選択範囲で切らない画像全体（色変え・不透明度は掛ける。グラデーションは色 1 側）。離すと箱の値がハッシュに戻り、正確に作り直す。
    ///   元の UV0 が 2 成分でないメッシュでは書き換えず、離すまで始めた位置のまま
    ///   つかんだときは作り直さず、ふだんの段（箱の周りだけ複製）をそのまま使う。ドラッグ中にその範囲の外へ出たら、1 回だけ範囲で絞らずに作り直す
    ///   （BoxDragState.DecalNeedsFullCopy。重いメッシュでは出た瞬間に 1 回止まる）
    /// </summary>
    internal class DecalOverlayPreview : IRenderFilter
    {
        private const string LogPrefix = "[Tocolo]";

        private readonly RecolorScope _scope;

        public DecalOverlayPreview() : this(RecolorScope.Main)
        {
        }

        /// <summary>担当範囲（RecolorPreview と同じ分け方）。貼る Renderer だけ絞り、範囲の利用者は絞る前の全 Renderer にする</summary>
        public DecalOverlayPreview(RecolorScope scope)
        {
            _scope = scope;
        }

        public bool IsEnabled(ComputeContext context) => _scope == RecolorScope.Main || HairToolTargets.OrderSupported;

        /// <summary>警告を出し済みのキー。Instantiate・OnFrame のたびに同じ警告を並べない</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>();

        /// <summary>
        /// このフィルタが作った表示用メッシュ（重ね貼り追記版）→ 元メッシュ（InstanceID）。
        /// 他のフィルタが「自分のメッシュに書き戻す」ガードで参照できるようにする（CHM の FakeShadowPreview と同じ形）
        /// </summary>
        private static readonly Dictionary<int, int> s_appendedSources = new Dictionary<int, int>();

        /// <summary>current が source から作った重ね貼りの追記版か</summary>
        internal static bool IsOverlayAppendedVariant(Mesh current, Mesh source)
        {
            if (current == null || source == null) return false;
            return s_appendedSources.TryGetValue(current.GetInstanceID(), out var sourceId) && sourceId == source.GetInstanceID();
        }

        /// <summary>警告の記録を消す（RecolorPreview.ClearCaches から呼ぶ）</summary>
        internal static void ClearWarnings()
        {
            s_warned.Clear();
        }

        // ── グループ ──

        /// <summary>範囲の利用者（被覆・位置マップ）にする Renderer: 担当範囲で絞る前の全 Renderer（RecolorPreview と同じ）</summary>
        private static List<Renderer> UserRenderers(GroupData data)
        {
            var result = new List<Renderer>();
            if (data?.users == null) return result;
            foreach (var renderer in data.users)
            {
                if (renderer != null) result.Add(renderer);
            }
            return result;
        }

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            foreach (var avatar in context.GetAvatarRoots())
            {
                try
                {
                    var components = context.GetComponentsInChildren<ClickRecolor>(avatar, true);
                    bool anyCandidate = false;
                    foreach (var component in components)
                    {
                        if (component == null) continue;
                        // 重ね貼りに関わる編集の「形」だけのハッシュ（色の設定ではグループは変わらない。他の編集の色スライダーでも変わらない）
                        context.Observe(component, ComputeOverlayShapeHash);
                        if (HasOverlayCandidate(component)) anyCandidate = true;
                    }
                    // 「なめらかに貼る」の画像入り編集が無ければ、マテリアルを変えても重ね貼りにはならない
                    if (!anyCandidate) continue;

                    // UseOverlay はマテリアルのシェーダー（lilToon か）で変わるので、判定の前に全 Renderer のマテリアルを観測する。
                    // 判定（CanOverlay）は非アクティブの Renderer も見るので、非アクティブも観測する（貼る候補はアクティブだけ）
                    var candidates = new List<Renderer>();
                    foreach (var renderer in context.GetComponentsInChildren<Renderer>(avatar, true))
                    {
                        if (!(renderer is SkinnedMeshRenderer || renderer is MeshRenderer)) continue;
                        bool active = context.ActiveInHierarchy(renderer.gameObject);
                        var materials = context.Observe(renderer, r => r.sharedMaterials, RecolorPreview.SameMaterialArray);
                        if (materials == null) continue;
                        foreach (var material in materials)
                        {
                            if (material != null) context.Observe(material, RecolorPreview.ShaderAndMainTexture);
                        }
                        if (active) candidates.Add(renderer);
                    }

                    var textures = new HashSet<Texture2D>();
                    foreach (var component in components)
                    {
                        if (component == null) continue;
                        foreach (var edit in CollectOverlayEdits(component)) textures.Add(edit.sourceTexture);
                    }
                    if (textures.Count == 0) continue;

                    // 除外リストの Renderer もグループに入れる（Instantiate で貼らない）。選択マスクの利用者・文脈を RecolorPreview と揃え、
                    // MaskCache の鍵を共有させるため（除外は貼る対象の判定だけに使う）
                    var users = RecolorPreview.CollectRenderers(candidates, textures);
                    var roles = HairToolTargets.ObserveRoles(context, avatar);
                    var renderers = HairToolTargets.FilterScope(users, roles, _scope);
                    if (renderers.Count == 0) continue;

                    var data = new GroupData { avatar = avatar, components = components, users = users.ToArray(), roles = roles };
                    groups.Add(RenderGroup.For(renderers).WithData(data, GroupData.Same));
                }
                catch (Exception ex)
                {
                    Debug.LogError($"{LogPrefix}重ね貼りプレビューの対象収集に失敗しました（{(avatar != null ? avatar.name : "?")}）: {ex}");
                }
            }
            return groups.ToImmutable();
        }

        /// <summary>重ね貼りになりうる編集（プレビュー対象・画像入り・なめらかに貼る ON）か。シェーダーの判定はしない</summary>
        private static bool IsOverlayCandidate(RecolorEdit edit) =>
            RecolorPreview.IsPreviewTarget(edit) && edit.HasDecal && edit.decalSmooth;

        private static bool HasOverlayCandidate(ClickRecolor component)
        {
            if (!component.previewEnabled || component.edits == null) return false;
            foreach (var edit in component.edits)
            {
                if (IsOverlayCandidate(edit)) return true;
            }
            return false;
        }

        /// <summary>component の、重ね貼りで表示する編集（適用順）</summary>
        private static List<RecolorEdit> CollectOverlayEdits(ClickRecolor component)
        {
            var result = new List<RecolorEdit>();
            if (component == null || !component.previewEnabled || component.edits == null) return result;
            foreach (var edit in component.edits)
            {
                if (!IsOverlayCandidate(edit)) continue;
                if (!DecalOverlayMaterial.UseOverlay(component, edit)) continue;
                result.Add(edit);
            }
            return result;
        }

        /// <summary>
        /// 重ね貼りの表示用メッシュと画像の下地を決めるコンポーネントの状態のハッシュ（「形」）。RecolorPreview.ComputeEditsHash を丸ごと観測すると、
        /// 他の編集の色スライダーでも作り直しになるので、重ね貼りになりうる編集のテクスチャと形（EditHash.Shape。画像の箱・ドラッグ状態を含む）・
        /// 解像度・除外リストだけを畳む。ほかの編集（足した・色を初めて決めた等）では変わらない（クリックのたびに重ね貼りを作り直していた。
        /// 2026-10-06 計測で 100〜150ms）。重ね貼りのテクスチャの解像度・基準をどのコンポーネントが決めるかは FoldOverlayPlans。
        /// 色の設定は ComputeOverlayLookHash
        /// </summary>
        internal static int ComputeOverlayShapeHash(ClickRecolor component)
        {
            if (component == null) return 0;
            unchecked
            {
                int h = 17;
                h = h * 31 + (int)component.previewResolution;
                h = h * 31 + (component.previewEnabled ? 1 : 0);
                if (component.excludedRenderers != null)
                {
                    h = h * 31 + component.excludedRenderers.Count;
                    foreach (var renderer in component.excludedRenderers) h = h * 31 + (renderer != null ? renderer.GetInstanceID() : 0);
                }
                if (component.edits == null) return h;
                foreach (var edit in component.edits)
                {
                    if (!IsOverlayCandidate(edit)) continue;
                    h = h * 31 + edit.sourceTexture.GetInstanceID();
                    h = EditHash.Shape(h, edit);
                }
                return h;
            }
        }

        /// <summary>
        /// component がプレビューの対象にしているテクスチャの集合のハッシュ（順序・重複によらない）。
        /// FoldOverlayPlans の決め方（最初に対象にするコンポーネント）が変わったことに気づくために観測する
        /// </summary>
        internal static int ComputeTargetTexturesHash(ClickRecolor component)
        {
            if (component == null || !component.previewEnabled || component.edits == null) return 0;
            var ids = new List<int>();
            foreach (var edit in component.edits)
            {
                if (!RecolorPreview.IsPreviewTarget(edit)) continue;
                int id = edit.sourceTexture.GetInstanceID();
                if (!ids.Contains(id)) ids.Add(id);
            }
            ids.Sort();
            unchecked
            {
                int h = 17;
                foreach (int id in ids) h = h * 31 + id;
                return h;
            }
        }

        /// <summary>
        /// 重ね貼りになりうる編集のテクスチャごとに、解像度・基準を決めるコンポーネント（TextureOwners.FirstEffective。
        /// Instantiate と同じ決め方）の番号を h に畳む。解像度は ComputeOverlayShapeHash に入っている
        /// </summary>
        internal static int FoldOverlayPlans(int h, IReadOnlyList<ClickRecolor> components)
        {
            if (components == null) return h;
            var overlayTextures = new HashSet<Texture2D>();
            foreach (var component in components)
            {
                if (component == null || !component.previewEnabled || component.edits == null) continue;
                foreach (var edit in component.edits)
                {
                    if (IsOverlayCandidate(edit)) overlayTextures.Add(edit.sourceTexture);
                }
            }
            if (overlayTextures.Count == 0) return h;
            var owners = TextureOwners.FirstEffective(components, c => c.previewEnabled);
            unchecked
            {
                foreach (var texture in owners.Textures)
                {
                    if (!overlayTextures.Contains(texture)) continue;
                    h = h * 31 + texture.GetInstanceID();
                    h = h * 31 + owners.IndexOf(texture);
                }
            }
            return h;
        }

        /// <summary>
        /// 重ね貼りになりうる編集の画像の「置き方」（箱の位置・比率・ドラッグ状態。EditHash.Placement）のハッシュ。
        /// 変わったら表示用メッシュは作り直さず、描く三角形・投影 UV・画像だけ置き直す（Node.ReapplyPlacements）
        /// </summary>
        internal static int ComputeOverlayPlacementHash(ClickRecolor component)
        {
            if (component == null || component.edits == null) return 0;
            unchecked
            {
                int h = 17;
                foreach (var edit in component.edits)
                {
                    if (IsOverlayCandidate(edit)) h = EditHash.Placement(h, edit);
                }
                return h;
            }
        }

        /// <summary>重ね貼りになりうる編集の「見た目」（色・グラデーション等。EditHash.Look）のハッシュ。変わったら画像の色の段だけ掛け直す</summary>
        internal static int ComputeOverlayLookHash(ClickRecolor component)
        {
            if (component == null || component.edits == null) return 0;
            unchecked
            {
                int h = 17;
                foreach (var edit in component.edits)
                {
                    if (IsOverlayCandidate(edit)) h = EditHash.Look(h, edit);
                }
                return h;
            }
        }

        // ── ノードの生成 ──

        public Task<IRenderFilterNode> Instantiate(
            RenderGroup group,
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context)
        {
            DecalOverlayAssembler assembler = null;
            try
            {
                var data = group.GetData<GroupData>();
                if (data?.components == null) return Task.FromResult<IRenderFilterNode>(new EmptyNode());

                var proxyOf = new Dictionary<Renderer, Renderer>();
                var originals = new List<Renderer>();
                foreach (var (original, proxy) in proxyPairs)
                {
                    if (original == null || proxy == null) continue;
                    proxyOf[original] = proxy;
                    originals.Add(original);
                }
                // 選択マスクの利用者・文脈は担当範囲で絞る前の全 Renderer（貼るのは originals だけ）
                var users = UserRenderers(data);
                // Refresh で同じ観測を新しい context に張り直して比べるので、観測は 1 か所（ObserveInputs）にまとめる
                int signature = ObserveInputs(context, data, users, out int lookSignature, out int placementSignature);

                // テクスチャごとの解像度と基準（TextureOwners.FirstEffective。ビルドの ProBuild も同じ）
                var owners = TextureOwners.FirstEffective(data.components, c => c.previewEnabled);
                var edits = new List<RecolorEdit>();
                foreach (var component in data.components) edits.AddRange(CollectOverlayEdits(component));
                if (edits.Count == 0) return Task.FromResult<IRenderFilterNode>(new EmptyNode());

                // 上流（RecolorPreview）が差し替えた後のマテリアルを複製元にする（色変え・ハイライトを引き継ぐ）
                assembler = new DecalOverlayAssembler(
                    originals,
                    (renderer, source) => proxyOf.TryGetValue(renderer, out var proxy) ? CreateOverlayMaterial(proxy, source) : null,
                    WarnAssembler)
                {
                    // 色・グラデーションだけ変わったら色の段だけ掛け直し、箱の位置・ドラッグ状態だけ変わったら表示用メッシュを作り直さずに置き直せるようにする
                    ForPreview = true,
                };
                foreach (var edit in edits)
                {
                    // ドラッグ中なのは掴んでいる箱の編集（と連結）だけ。他の画像の編集はふだんどおり作る
                    bool dragging = BoxDragState.Decal.IsFor(edit);
                    int maxSize = dragging ? DecalLayerCache.DragMaxSize : DecalImageBuilder.MaxSize;
                    var texture = edit.sourceTexture;
                    var owner = owners.Of(texture);
                    BuildEdit(assembler, edit, texture, (int)owner.previewResolution, owner.transform, users, maxSize, dragging);
                }

                var nodeOverlays = new Dictionary<Renderer, NodeOverlay>();
                var meshes = new List<(Mesh display, Mesh source)>();
                foreach (var pair in assembler.Overlays)
                {
                    var o = pair.Value;
                    if (o.materials.Count == 0 || o.displayMesh == o.sourceMesh) continue;
                    var sources = o.sources.ToArray();
                    var upstream = FollowSplit(proxyOf[pair.Key], o.sourceMesh, o.displayMesh, o.baseSlotCount, out int tailCount);
                    nodeOverlays.Add(pair.Key, new NodeOverlay(o.sourceMesh, upstream, tailCount, o.displayMesh, o.baseSlotCount, sources,
                        o.materials.ToArray(), SourceMaterialsOf(proxyOf[pair.Key], sources), new DragUvs(o.displayMesh, o.segments)));
                    meshes.Add((o.displayMesh, o.sourceMesh));
                }
                if (nodeOverlays.Count == 0) return Task.FromResult<IRenderFilterNode>(new EmptyNode());

                // 画像を作らなかった（今の箱にかかる三角形が無い等）重ね貼りの編集の置き方。それが変わったら出てくるかもしれないので作り直す
                var unrecorded = new Dictionary<string, int>();
                var recordedIds = new HashSet<string>();
                foreach (var placement in assembler.Placements) recordedIds.Add(placement.editId);
                foreach (var edit in edits)
                {
                    if (!recordedIds.Contains(edit.id)) unrecorded[edit.id] = EditHash.Placement(17, edit);
                }
                var shared = new SharedResources(meshes, new List<RenderTexture>(assembler.Images),
                    new List<DecalOverlayAssembler.EditPlacement>(assembler.Placements), unrecorded);
                var node = new Node(data, signature, lookSignature, placementSignature, nodeOverlays, shared, RenderAspects.Mesh | RenderAspects.Material);
                assembler.Detach();
                return Task.FromResult<IRenderFilterNode>(node);
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LogPrefix}重ね貼りプレビューの生成に失敗しました: {ex}");
                return Task.FromResult<IRenderFilterNode>(new EmptyNode());
            }
            finally
            {
                // ノードへ渡していなければ（Detach していなければ）作ったメッシュ・マテリアル・画像も破棄される。判定用のメッシュは常に破棄
                assembler?.Dispose();
                // 全編集の画像を作り終えたので、マスクの参照をここで 1 回だけ減らす（既存の流儀）
                MaskCache.Trim();
            }
        }

        /// <summary>
        /// このフィルタの結果を決める入力を context で観測し、その値を畳んだ署名を返す（Instantiate と Refresh で同じ観測を張るため 1 か所にまとめる）:
        /// 返り値は「形」の署名（各コンポーネントの ComputeOverlayShapeHash、重ね貼りになりうる編集の元テクスチャと画像の中身、
        /// 元 Renderer のマテリアル配列と各マテリアルの中身）、lookSignature は「見た目」の署名（ComputeOverlayLookHash）、
        /// placementSignature は画像の「置き方」の署名（ComputeOverlayPlacementHash）。
        /// Refresh は自分の観測が無効になっても、この 2 つを比べて作り直すか・色の段だけ掛け直すかを決めるので、観測するものは必ず値を署名に畳む
        /// </summary>
        private static int ObserveInputs(ComputeContext context, GroupData data, List<Renderer> originals, out int lookSignature,
            out int placementSignature)
        {
            unchecked
            {
                int h = 17;
                int look = 17;
                int placement = 17;
                if (data?.components != null)
                {
                    foreach (var component in data.components)
                    {
                        if (component == null) continue;
                        h = h * 31 + context.Observe(component, ComputeOverlayShapeHash);
                        // 対象のテクスチャが増減したら、解像度・基準を決めるコンポーネントを確かめ直す（署名には FoldOverlayPlans だけ入れる）
                        context.Observe(component, ComputeTargetTexturesHash);
                        look = look * 31 + context.Observe(component, ComputeOverlayLookHash);
                        placement = placement * 31 + context.Observe(component, ComputeOverlayPlacementHash);
                        if (!component.previewEnabled || component.edits == null) continue;
                        foreach (var edit in component.edits)
                        {
                            if (!IsOverlayCandidate(edit)) continue;
                            // 元テクスチャを再インポートしたら選択マスクを作り直す
                            h = h * 31 + context.Observe(edit.sourceTexture, t => t.imageContentsHash).GetHashCode();
                            // 画像を描き直して再インポートしたら作り直す（EditHash に畳むだけではコンポーネントの変更時にしか観測されない）
                            h = h * 31 + context.Observe(edit.decalTexture, t => t.imageContentsHash).GetHashCode();
                        }
                    }
                }
                h = FoldOverlayPlans(h, data?.components);
                foreach (var original in originals)
                {
                    var materials = context.Observe(original, r => r.sharedMaterials, RecolorPreview.SameMaterialArray);
                    if (materials == null) continue;
                    foreach (var material in materials)
                    {
                        // 元マテリアルの編集（シェーダー・Tiling/Offset・lilToon の設定）で作り直す（中身の CRC を署名に畳む）
                        h = h * 31 + (material != null ? material.GetInstanceID() : 0);
                        if (material != null) h = h * 31 + context.Observe(material, m => m.ComputeCRC());
                    }
                }
                lookSignature = look;
                placementSignature = placement;
                return h;
            }
        }

        /// <summary>
        /// 1 編集ぶん: 選択マスクを取り、組み立て（DecalOverlayAssembler.AddEdit）に渡す。
        /// 表示用メッシュ・画像・マテリアルの確定は組み立て側（マテリアルが作れた Renderer だけ確定する）
        /// </summary>
        private static void BuildEdit(
            DecalOverlayAssembler assembler, RecolorEdit edit, Texture2D texture, int size, Transform root,
            List<Renderer> originals, int maxSize, bool dragging)
        {
            if (edit.seedRenderer == null && RecolorPipeline.NeedsSeedRenderer(edit))
            {
                WarnOnce($"{edit.id}:seed",
                    $"編集「{edit.name}」でクリックしたRendererが見つかりません（削除された可能性があります）。この編集の画像はプレビューに反映されません");
                return;
            }
            var users = RecolorPreview.CollectUsers(originals, texture);
            var job = RecolorPipeline.PrepareJob(edit, texture, size, users, context: MaskContext.For(root, originals));
            if (job?.mask == null)
            {
                WarnOnce($"{edit.id}:mask",
                    $"編集「{edit.name}」の選択範囲を作れませんでした（メッシュのRead/Writeが無効、GPUが使えない等）。この編集の画像はプレビューに反映されません");
                return;
            }
            assembler.AddEdit(edit, texture, root, job.mask, maxSize, dragging, maskSize: size);
        }

        /// <summary>組み立ての警告をプレビューの文言で 1 回だけ出す（鍵と文言は組み立てを分ける前と同じ）</summary>
        private static void WarnAssembler(OverlayWarning kind, RecolorEdit edit, Object target)
        {
            switch (kind)
            {
                case OverlayWarning.UnreadableMesh:
                    WarnOnce($"unreadable:{(target != null ? target.GetInstanceID() : 0)}",
                        $"メッシュ「{(target != null ? target.name : "?")}」はRead/Writeが無効なため、画像のなめらかな貼り付けをプレビューに出せません。メッシュのインポート設定でRead/Writeを有効にしてください");
                    break;
                case OverlayWarning.FewerMaterials:
                    WarnOnce($"slots:{(target != null ? target.GetInstanceID() : 0)}",
                        $"「{(target != null ? target.name : "?")}」はマテリアルの数がサブメッシュの数より少ないため、画像のなめらかな貼り付けをプレビューに出せません");
                    break;
                case OverlayWarning.ImageFailed:
                    WarnOnce($"{edit.id}:image",
                        $"編集「{edit.name}」の画像を作れませんでした（GPUが使えない等）。この編集の画像はプレビューに反映されません");
                    break;
                case OverlayWarning.MaterialFailed:
                    WarnOnce($"{edit.id}:material:{(target != null ? target.GetInstanceID() : 0)}",
                        $"「{(target != null ? target.name : "?")}」の重ね貼り用マテリアルを作れませんでした。編集「{edit.name}」の画像はこのRendererに出ません");
                    break;
            }
        }

        /// <summary>プロキシのマテリアル配列の source.firstSlot 番から重ね貼りマテリアルを作る（範囲外・失敗なら null）</summary>
        private static Material CreateOverlayMaterial(Renderer proxy, DecalOverlayAssembler.OverlaySource source)
        {
            var proxyMaterials = proxy.sharedMaterials;
            if (source.firstSlot < 0 || source.firstSlot >= proxyMaterials.Length) return null;
            return DecalOverlayMaterial.Create(proxyMaterials[source.firstSlot], source.image, source.normal, source.applyNormal, source.bump2ndMask);
        }

        /// <summary>重ね貼りマテリアルの複製元（プロキシのマテリアル配列の各 source.firstSlot 番。範囲外は null）</summary>
        private static Material[] SourceMaterialsOf(Renderer proxy, DecalOverlayAssembler.OverlaySource[] sources)
        {
            var proxyMaterials = proxy.sharedMaterials;
            var result = new Material[sources.Length];
            for (int i = 0; i < sources.Length; i++)
            {
                int slot = sources[i].firstSlot;
                result[i] = slot >= 0 && slot < proxyMaterials.Length ? proxyMaterials[slot] : null;
            }
            return result;
        }

        /// <summary>
        /// プロキシのマテリアル配列 current の末尾に overlays を足した配列。OnFrame で毎フレーム呼ばれるので冪等にする:
        /// すでに足してある（長さが baseCount + overlays の数で末尾が一致）なら null（何もしない）。
        /// current の長さが baseCount でない（上流が配列を変えた）ときも、重ね貼りサブメッシュと対応が崩れるので null
        /// </summary>
        internal static Material[] AppendOverlayMaterials(IReadOnlyList<Material> current, int baseCount, Material[] overlays, int tailCount = 0)
        {
            if (current == null || overlays == null || overlays.Length == 0) return null;
            if (current.Count == baseCount + overlays.Length + tailCount)
            {
                bool applied = true;
                for (int i = 0; i < overlays.Length; i++)
                {
                    if (current[baseCount + i] != overlays[i]) { applied = false; break; }
                }
                if (applied) return null;
            }
            if (current.Count != baseCount + tailCount) return null;
            var result = new Material[baseCount + overlays.Length + tailCount];
            for (int i = 0; i < baseCount; i++) result[i] = current[i];
            Array.Copy(overlays, 0, result, baseCount, overlays.Length);
            for (int i = 0; i < tailCount; i++) result[baseCount + overlays.Length + i] = current[baseCount + i];
            return result;
        }

        /// <summary>
        /// 上流の RecolorPreview が「このパーツだけ」でプロキシのメッシュを分けていたら、同じ三角形を表示用メッシュ display でも末尾のサブメッシュへ移す
        /// （ビルドと同じく「重ね貼り→分割」の順・並びにする。分けたメッシュに直接貼ると、分けたパーツはマテリアルのテクスチャが元と違うので画像が載らない）。
        /// プロキシに届くメッシュ（引き継ぎの判定に使う。分けていなければ source）を返し、tailCount に足したサブメッシュの数を返す
        /// </summary>
        private static Mesh FollowSplit(Renderer proxy, Mesh source, Mesh display, int baseSlotCount, out int tailCount)
        {
            tailCount = 0;
            var upstream = RendererMeshAccess.GetSharedMesh(proxy);
            if (upstream == source || !Split.SplitMeshCache.TryFind(upstream, out var entry)) return source;
            // 表示用メッシュは元のスロット数（baseSlotCount）まで揃えてから重ね貼りを足しているので、分けたときと同じ数でなければ番号が合わない
            if (entry.source != source || entry.materialCount != baseSlotCount) return source;
            if (!Split.MeshSplitter.SplitInPlace(display, display.subMeshCount, entry.moves, out _)) return source;
            tailCount = entry.moves.Count;
            return upstream;
        }

        private static void WarnOnce(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            Debug.LogWarning($"{LogPrefix} {message}");
        }

        // ── ノード ──


        /// <summary>
        /// 表示用メッシュとデカール画像とその下地・置き方の記録（参照カウント付き）。Refresh で作った新ノードと旧ノードが共有し、両方が破棄されたときに解放する
        /// （NDMF の Refresh の約束: 共有した資源は新旧どちらのノードも破棄されるまで解放しない。旧ノードは新しいパイプラインが揃うまで描かれ続ける）。
        /// 色の段の掛け直し（ReapplyLooks）は画像をその場で書き換えるので、旧ノードの表示も同時に新しい色になる。
        /// 置き直し（Node.ReapplyPlacements）は画像を差し替えて古い画像を捨てるので、このノードだけが持っているとき（IsExclusive）に限る
        /// </summary>
        private sealed class SharedResources
        {
            private readonly List<(Mesh display, Mesh source)> _meshes;
            private readonly List<RenderTexture> _images;
            private readonly List<DecalOverlayAssembler.EditPlacement> _placements;
            private int _refCount = 1;

            public SharedResources(List<(Mesh display, Mesh source)> meshes, List<RenderTexture> images,
                List<DecalOverlayAssembler.EditPlacement> placements, Dictionary<string, int> unrecordedPlacements)
            {
                _meshes = meshes;
                _images = images;
                _placements = placements;
                UnrecordedPlacements = unrecordedPlacements;
                foreach (var (display, source) in meshes) s_appendedSources[display.GetInstanceID()] = source.GetInstanceID();
            }

            public IReadOnlyList<DecalOverlayAssembler.EditPlacement> Placements => _placements;

            /// <summary>画像を作らなかった重ね貼りの編集の id → 作ったときの置き方（EditHash.Placement）</summary>
            public IReadOnlyDictionary<string, int> UnrecordedPlacements { get; }

            /// <summary>このノードだけが持っている（Refresh で共有した旧ノードが残っていない）</summary>
            public bool IsExclusive => _refCount == 1;

            /// <summary>
            /// 各画像に今の見た目（色・グラデーション等）を掛け直す（見た目が変わった編集だけ）。changed は 1 枚でも掛け直したか。
            /// ドラッグ中に作った（下地が無い）・編集が見つからない・掛けられないときは false（作り直させる）
            /// </summary>
            public bool ReapplyLooks(GroupData data, out bool changed)
            {
                changed = false;
                foreach (var placement in _placements)
                {
                    var edit = FindEdit(data, placement.editId);
                    if (edit == null) return false;
                    int hash = EditHash.Look(17, edit);
                    if (hash == placement.lookHash) continue;
                    if (placement.imageBase == null || !DecalImageBuilder.ApplyLook(placement.imageBase, edit, placement.image)) return false;
                    placement.lookHash = hash;
                    changed = true;
                }
                return true;
            }

            /// <summary>
            /// 置き直した画像に差し替える（古い画像・下地は捨てる）。normal・bump2ndMask は null なら前のものを使い続ける
            /// （ドラッグ中は写し直さない。休止中の法線マップが画像と一緒に投影 UV で動く）
            /// </summary>
            public void ReplaceImages(DecalOverlayAssembler.EditPlacement placement, RenderTexture image, DecalImageBase imageBase,
                RenderTexture normal, RenderTexture bump2ndMask)
            {
                placement.image = Swap(placement.image, image);
                placement.imageBase?.Dispose();
                placement.imageBase = imageBase;
                if (normal != null) placement.normal = Swap(placement.normal, normal);
                if (bump2ndMask != null) placement.bump2ndMask = Swap(placement.bump2ndMask, bump2ndMask);
            }

            private RenderTexture Swap(RenderTexture current, RenderTexture next)
            {
                if (current != null && current != next)
                {
                    _images.Remove(current);
                    RecolorPipeline.DestroyWorkTexture(current);
                }
                if (next != null && !_images.Contains(next)) _images.Add(next);
                return next;
            }

            public void Acquire() => _refCount++;

            public void Release()
            {
                if (--_refCount > 0) return;
                foreach (var (display, _) in _meshes)
                {
                    if (display == null) continue;
                    s_appendedSources.Remove(display.GetInstanceID());
                    Object.DestroyImmediate(display);
                }
                _meshes.Clear();
                foreach (var image in _images) RecolorPipeline.DestroyWorkTexture(image);
                _images.Clear();
                foreach (var placement in _placements) placement.imageBase?.Dispose();
                _placements.Clear();
            }
        }

        /// <summary>id の編集（data のコンポーネントのどれかが持つ）。Undo で編集の中身が入れ替わるので、参照を持ち越さず毎回引く</summary>
        private static RecolorEdit FindEdit(GroupData data, string id)
        {
            if (data?.components == null || id == null) return null;
            foreach (var component in data.components)
            {
                var edit = component != null ? component.FindEdit(id) : null;
                if (edit != null) return edit;
            }
            return null;
        }

        /// <summary>ノードが持つ 1 Renderer ぶんの重ね貼り</summary>
        private sealed class NodeOverlay
        {
            public readonly Mesh sourceMesh;
            /// <summary>上流から届くプロキシのメッシュ（sourceMesh か、「このパーツだけ」で分けたもの）。これ以外が届いたら作り直す</summary>
            public readonly Mesh upstreamMesh;
            /// <summary>上流が分けて足したサブメッシュの数（マテリアル配列の末尾。重ね貼りのマテリアルはその手前に入れる）</summary>
            public readonly int tailCount;
            public readonly Mesh displayMesh;
            public readonly int baseSlotCount;
            public readonly DecalOverlayAssembler.OverlaySource[] sources;
            /// <summary>このノードが所有する重ね貼りマテリアル（sources と同じ並び）</summary>
            public readonly Material[] materials;
            /// <summary>
            /// materials の複製元にした、上流のプロキシのマテリアル（sources と同じ並び）。Refresh で上流が同じマテリアルのままなら、
            /// 重ね貼りマテリアルを作り直さずにこのノードを使い続ける
            /// </summary>
            public readonly Material[] sourceMaterials;
            /// <summary>
            /// 作ったときの sourceMaterials のメインテクスチャ。上流の色変えのプレビューは複製を使い回して結果 RT だけ差し替えるので、
            /// マテリアルが同じでもメインが変わっていれば作り直す（重ね貼りマテリアルは上流の複製を写して作るので、メイン以外で同じ画像を指す
            /// プロパティ〔影の色のテクスチャ等〕が古い結果 RT を指したまま残る）
            /// </summary>
            private readonly Texture[] _sourceMainTextures;
            /// <summary>前フレームの入力（プロキシのマテリアル）と結果。同じ入力なら配列を作り直さない</summary>
            public Material[] lastInput;
            public Material[] lastResult;
            /// <summary>ドラッグ中の投影 UV の書き換え（表示用メッシュと同じく Refresh の新旧ノードで共有する）</summary>
            public readonly DragUvs dragUvs;

            public NodeOverlay(Mesh sourceMesh, Mesh upstreamMesh, int tailCount, Mesh displayMesh, int baseSlotCount,
                DecalOverlayAssembler.OverlaySource[] sources, Material[] materials, Material[] sourceMaterials, DragUvs dragUvs)
            {
                this.sourceMesh = sourceMesh;
                this.upstreamMesh = upstreamMesh;
                this.tailCount = tailCount;
                this.displayMesh = displayMesh;
                this.baseSlotCount = baseSlotCount;
                this.sources = sources;
                this.materials = materials;
                this.sourceMaterials = sourceMaterials;
                this.dragUvs = dragUvs;
                _sourceMainTextures = new Texture[sourceMaterials != null ? sourceMaterials.Length : 0];
                for (int i = 0; i < _sourceMainTextures.Length; i++) _sourceMainTextures[i] = MainTextureOf(sourceMaterials[i]);
            }

            private static Texture MainTextureOf(Material material) =>
                material != null && material.HasProperty("_MainTex") ? material.GetTexture("_MainTex") : null;

            /// <summary>proxy の複製元のスロットが、materials を作ったときと同じマテリアルか（上流が作り直されていないか）</summary>
            public bool HasSameSources(Renderer proxy)
            {
                var proxyMaterials = proxy.sharedMaterials;
                for (int i = 0; i < sources.Length; i++)
                {
                    int slot = sources[i].firstSlot;
                    var current = slot >= 0 && slot < proxyMaterials.Length ? proxyMaterials[slot] : null;
                    if (current == null || current != sourceMaterials[i]) return false;
                    if (i < _sourceMainTextures.Length && MainTextureOf(current) != _sourceMainTextures[i]) return false;
                }
                return true;
            }
        }

        /// <summary>
        /// ドラッグ中に作った表示用メッシュの投影 UV と描く三角形を、編集の箱が変わったフレームだけ書き換える（メッシュは作り直さない。
        /// DecalOverlayAssembler.UpdateSegment）。箱の値（位置・回転・大きさ・比率・画像）を段ごとに覚えておき、変わった段だけ計算する。
        /// 段が複製した範囲の外へ出たら作り直しを頼む（BoxDragState.RequestDecalFullCopy。ドラッグ中はハッシュに箱の値が無く、頼まないと離すまで見切れる）
        /// </summary>
        private sealed class DragUvs
        {
            private readonly Mesh _mesh;
            private readonly DecalOverlayAssembler.OverlaySegment[] _segments;
            private readonly int[] _lastState;
            private readonly List<int> _triangles = new List<int>();
            private List<Vector2> _uvs;
            private bool _unsupported;

            public DragUvs(Mesh mesh, IReadOnlyList<DecalOverlayAssembler.OverlaySegment> segments)
            {
                _mesh = mesh;
                _segments = segments != null ? new List<DecalOverlayAssembler.OverlaySegment>(segments).ToArray() : Array.Empty<DecalOverlayAssembler.OverlaySegment>();
                _lastState = new int[_segments.Length];
                // 作った直後はその時の箱で計算済み
                for (int i = 0; i < _segments.Length; i++) _lastState[i] = StateOf(_segments[i].edit);
            }

            public void Update()
            {
                if (_segments.Length == 0 || _unsupported || _mesh == null) return;
                bool uvChanged = false;
                for (int i = 0; i < _segments.Length; i++)
                {
                    int state = StateOf(_segments[i].edit);
                    if (state == _lastState[i]) continue;
                    // 複製した範囲の外へ出たら、外の三角形は描けないので作り直しを頼む（このフレームは範囲の中だけ描く）
                    if (!DecalOverlayAssembler.CoversBox(_segments[i], _segments[i].edit)) BoxDragState.RequestDecalFullCopy();
                    if (_uvs == null)
                    {
                        // UV0 が 2 成分のメッシュだけ書き換える（成分数が違うと SetUVs で頂点の形式ごと変わってしまう）
                        if (_mesh.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord0) != 2)
                        {
                            _unsupported = true;
                            return;
                        }
                        _uvs = new List<Vector2>(_mesh.vertexCount);
                        _mesh.GetUVs(0, _uvs);
                    }
                    if (DecalOverlayAssembler.UpdateSegment(_segments[i], _uvs, _triangles))
                    {
                        _mesh.SetTriangles(_triangles, _segments[i].submesh, false);
                        uvChanged = true;
                    }
                    _lastState[i] = state;
                }
                if (uvChanged) _mesh.SetUVs(0, _uvs);
            }

            /// <summary>今の箱で書き換え済みとして覚え直す（置き直しで段を書き換えた後。同じ箱で書き換え直さない）</summary>
            public void Sync()
            {
                for (int i = 0; i < _segments.Length; i++) _lastState[i] = StateOf(_segments[i].edit);
            }

            private static int StateOf(RecolorEdit edit)
            {
                if (edit == null) return 0;
                unchecked
                {
                    int h = edit.decalBoxPosition.GetHashCode();
                    h = h * 31 + edit.decalBoxRotation.GetHashCode();
                    h = h * 31 + edit.decalBoxSize.GetHashCode();
                    h = h * 31 + (edit.decalKeepAspect ? 1 : 0);
                    h = h * 31 + (edit.decalSticker ? 1 : 0);
                    h = h * 31 + (edit.decalTexture != null ? edit.decalTexture.GetInstanceID() : 0);
                    return h;
                }
            }
        }

        private sealed class Node : IRenderFilterNode, IDisposable
        {
            private readonly GroupData _data;
            /// <summary>このノードを作ったときの「形」と「見た目」の署名（ObserveInputs）。Refresh で観測し直した値と比べる</summary>
            private readonly int _signature;
            private int _lookSignature;
            private int _placementSignature;
            private readonly Dictionary<Renderer, NodeOverlay> _overlays;
            private readonly SharedResources _shared;
            private readonly List<Material> _buffer = new List<Material>();
            private bool _disposed;

            public RenderAspects WhatChanged { get; private set; }

            public Node(GroupData data, int signature, int lookSignature, int placementSignature, Dictionary<Renderer, NodeOverlay> overlays,
                SharedResources shared, RenderAspects whatChanged)
            {
                _data = data;
                _signature = signature;
                _lookSignature = lookSignature;
                _placementSignature = placementSignature;
                _overlays = overlays;
                _shared = shared;
                WhatChanged = whatChanged;
            }

            /// <summary>
            /// 上流がマテリアルだけ変えた（RecolorPreview の作り直し等）なら、表示用メッシュと画像を引き継ぎ、重ね貼りマテリアルだけ
            /// 新しいプロキシのマテリアルから作り直した新ノードを返す。自分の観測が無効になっても（色・グラデーションの変更など）すぐには作り直さず、
            /// 観測し直した「形」の署名が同じなら引き継ぎ、「見た目」の署名が違えば画像の色の段だけ掛け直す（SharedResources.ReapplyLooks）。
            /// 上流のマテリアルが作ったときと同じ（上流が作り直されていない）なら、マテリアルも作り直さずこのノード自身を返す。
            /// 上流がメッシュを変えた・形の署名が違う・色の段を掛け直せない・マテリアルが作れないときは null（NDMF が Instantiate からやり直す）。
            /// 新しい context には Instantiate と同じ観測（ObserveInputs）を張り直す（NDMF は新ノードの無効化をこの context で見る）。
            /// 旧ノードは新しいパイプラインに切り替わるまで描かれるので、旧マテリアルはここでは壊さず旧ノードの Dispose で破棄する
            /// </summary>
            public Task<IRenderFilterNode> Refresh(
                IEnumerable<(Renderer, Renderer)> proxyPairs, ComputeContext context, RenderAspects updatedAspects)
            {
                // updatedAspects のビットでは判断しない: 上流の RecolorPreview は Refresh を持たず毎回作り直されるので、
                // NDMF は Everything（Mesh を含む）を立てる。上流が本当にメッシュを差し替えたかは下のループでプロキシのメッシュを見て判断する
                if (_disposed) return Task.FromResult<IRenderFilterNode>(null);
                var created = new List<Material>();
                try
                {
                    var pairs = new List<(Renderer original, Renderer proxy)>();
                    var originals = new List<Renderer>();
                    foreach (var (original, proxy) in proxyPairs)
                    {
                        if (original == null || proxy == null) continue;
                        pairs.Add((original, proxy));
                        originals.Add(original);
                    }
                    var users = UserRenderers(_data);
                    if (ObserveInputs(context, _data, users, out int lookSignature, out int placementSignature) != _signature)
                    {
                        return Task.FromResult<IRenderFilterNode>(null);
                    }
                    // 段（OverlaySegment）が見る編集を今のものに付け直す（Undo で編集の中身が入れ替わると、古い編集の箱を見続けるため）
                    RebindSegments();

                    // 上流の OnFrame は反映済み。メッシュが元のままでなければ表示用メッシュの前提が崩れているので作り直させる
                    int matched = 0;
                    bool sameUpstream = true;
                    foreach (var (original, proxy) in pairs)
                    {
                        if (!_overlays.TryGetValue(original, out var o)) continue;
                        if (RendererMeshAccess.GetSharedMesh(proxy) != o.upstreamMesh) return Task.FromResult<IRenderFilterNode>(null);
                        if (!o.HasSameSources(proxy)) sameUpstream = false;
                        matched++;
                    }
                    if (matched != _overlays.Count) return Task.FromResult<IRenderFilterNode>(null);

                    // 箱の位置・ドラッグ状態だけ変わった: 表示用メッシュは作り直さず、描く三角形・投影 UV・画像を置き直す（つかむ・離すたびに
                    // ブレンドシェイプごと作り直すと約 1 秒止まっていた。2026-10-06 計測）。画像を差し替えて古い画像を捨てるので、
                    // 上流もそのまま（このノードのマテリアルをその場で書き換えられる）・資源をこのノードだけが持っているときに限る
                    bool placed = false;
                    if (placementSignature != _placementSignature)
                    {
                        if (!sameUpstream || !_shared.IsExclusive || !ReapplyPlacements(users)) return Task.FromResult<IRenderFilterNode>(null);
                        placed = true;
                    }

                    // 色・グラデーションだけ変わった: 画像の色の段だけ掛け直す（画像はその場で書き換わるので、旧ノードも新ノードも同じ画像を使う）
                    bool lookChanged = false;
                    if (lookSignature != _lookSignature && !_shared.ReapplyLooks(_data, out lookChanged))
                    {
                        return Task.FromResult<IRenderFilterNode>(null);
                    }

                    // 上流が作り直されていない（重ね貼りの編集の色だけ変えた等。RecolorPreview.ComputeEditsHash はその見た目を畳まない）:
                    // マテリアル（lilToon の透過設定を含む）も作り直さず、このノードを使い続ける（NDMF は同じノードを返すと参照を足して使い回す）
                    if (sameUpstream)
                    {
                        _lookSignature = lookSignature;
                        _placementSignature = placementSignature;
                        WhatChanged = (placed ? RenderAspects.Mesh | RenderAspects.Material : 0) | (placed || lookChanged ? RenderAspects.Texture : 0);
                        return Task.FromResult<IRenderFilterNode>(this);
                    }

                    var overlays = new Dictionary<Renderer, NodeOverlay>();
                    foreach (var (original, proxy) in pairs)
                    {
                        if (!_overlays.TryGetValue(original, out var o)) continue;
                        var materials = new Material[o.sources.Length];
                        for (int i = 0; i < materials.Length; i++)
                        {
                            var material = CreateOverlayMaterial(proxy, o.sources[i]);
                            if (material == null) return Task.FromResult<IRenderFilterNode>(null);
                            created.Add(material);
                            materials[i] = material;
                        }
                        overlays.Add(original, new NodeOverlay(o.sourceMesh, o.upstreamMesh, o.tailCount, o.displayMesh, o.baseSlotCount,
                            o.sources, materials, SourceMaterialsOf(proxy, o.sources), o.dragUvs));
                    }
                    if (overlays.Count != _overlays.Count) return Task.FromResult<IRenderFilterNode>(null);

                    var aspects = lookChanged ? RenderAspects.Material | RenderAspects.Texture : RenderAspects.Material;
                    var node = new Node(_data, _signature, lookSignature, placementSignature, overlays, _shared, aspects);
                    _shared.Acquire();
                    created.Clear(); // 所有権を新ノードへ渡した
                    return Task.FromResult<IRenderFilterNode>(node);
                }
                catch (Exception ex)
                {
                    Debug.LogError($"{LogPrefix}重ね貼りプレビューの更新に失敗しました: {ex}");
                    return Task.FromResult<IRenderFilterNode>(null);
                }
                finally
                {
                    foreach (var material in created)
                    {
                        if (material != null) Object.DestroyImmediate(material);
                    }
                }
            }

            /// <summary>置き方の記録の段が見る編集を、今の編集（id で引き直す）に付け直す</summary>
            private void RebindSegments()
            {
                foreach (var placement in _shared.Placements)
                {
                    var edit = FindEdit(_data, placement.editId);
                    if (edit == null) continue;
                    foreach (var step in placement.steps)
                    {
                        if (step.segment != null) step.segment.edit = edit;
                    }
                }
            }

            /// <summary>
            /// 置き方（箱の位置・比率・ドラッグ状態）が変わった編集を置き直す: 段を今の箱で選び直し、画像を作り直して（ドラッグ中は画像全体、
            /// 離したら選択範囲で切った画像と法線マップ）、このノードの重ね貼りマテリアルの画像を差し替える（マテリアルは作り直さない）。
            /// 置き直せない（記録が無い重ね貼りの編集がある・段が無い・ドラッグ中に作ったマテリアルに法線を入れる必要がある・画像を作れない）なら false
            /// </summary>
            private bool ReapplyPlacements(List<Renderer> originals)
            {
                var recorded = new HashSet<string>();
                foreach (var placement in _shared.Placements) recorded.Add(placement.editId);
                // 記録の無い重ね貼りの編集（今の箱にかかる三角形が無くて画像を作らなかった等）は、その置き方が変わったら出てくるかもしれないので作り直す
                foreach (var component in _data.components)
                {
                    foreach (var edit in CollectOverlayEdits(component))
                    {
                        if (recorded.Contains(edit.id)) continue;
                        if (_shared.UnrecordedPlacements.TryGetValue(edit.id, out int before) && before == EditHash.Placement(17, edit)) continue;
                        return false;
                    }
                }

                bool trim = false;
                try
                {
                    foreach (var placement in _shared.Placements)
                    {
                        var edit = FindEdit(_data, placement.editId);
                        if (edit == null) return false;
                        int hash = EditHash.Placement(17, edit);
                        if (hash == placement.placementHash) continue;
                        bool dragging = BoxDragState.Decal.IsFor(edit);
                        // ドラッグ中に作ったマテリアルには写し直した法線マップを入れていない
                        if (!dragging && edit.decalNormal && !placement.applyNormal) return false;

                        RenderTexture mask = null;
                        if (!dragging)
                        {
                            var users = RecolorPreview.CollectUsers(originals, placement.texture);
                            var job = RecolorPipeline.PrepareJob(edit, placement.texture, placement.maskSize, users,
                                context: MaskContext.For(placement.root, originals));
                            trim = true;
                            mask = job?.mask;
                            if (mask == null) return false;
                        }
                        if (!DecalOverlayAssembler.RebuildPlacement(placement, edit, DisplayMeshOf, mask, dragging, DecalLayerCache.DragMaxSize,
                                out var image, out var imageBase, out var normal, out var bump2ndMask))
                        {
                            return false;
                        }

                        foreach (var step in placement.steps)
                        {
                            if (!_overlays.TryGetValue(step.renderer, out var o) || step.materialIndex >= o.materials.Length) continue;
                            DecalOverlayMaterial.SetImages(o.materials[step.materialIndex], image, normal, bump2ndMask);
                            var source = o.sources[step.materialIndex];
                            o.sources[step.materialIndex] = new DecalOverlayAssembler.OverlaySource(source.firstSlot, image,
                                normal != null && source.normal != null ? normal : source.normal, source.applyNormal,
                                bump2ndMask != null && source.bump2ndMask != null ? bump2ndMask : source.bump2ndMask);
                            o.dragUvs?.Sync();
                        }
                        _shared.ReplaceImages(placement, image, imageBase, normal, bump2ndMask);
                        placement.dragging = dragging;
                        placement.placementHash = hash;
                        placement.lookHash = EditHash.Look(17, edit);
                    }
                    return true;
                }
                finally
                {
                    if (trim) MaskCache.Trim();
                }
            }

            private Mesh DisplayMeshOf(Renderer renderer) => _overlays.TryGetValue(renderer, out var o) ? o.displayMesh : null;

            public void OnFrame(Renderer original, Renderer proxy)
            {
                if (_disposed || original == null || proxy == null) return;
                if (!_overlays.TryGetValue(original, out var o)) return;
                try
                {
                    // プロキシは毎フレーム元の状態に戻されるので、毎フレーム差し替える
                    var current = RendererMeshAccess.GetSharedMesh(proxy);
                    if (current != o.displayMesh)
                    {
                        if (current != o.upstreamMesh)
                        {
                            // 上流のフィルタがメッシュを変えている。足したマテリアルが別のサブメッシュを描かないよう、マテリアルも足さない。
                            // 「このパーツだけ」の分け方が変わった直後（作り直しが届く前）は他のツールの差し替えではないので警告しない
                            if (!Split.SplitMeshCache.TryFind(current, out _))
                            {
                                WarnOnce($"upstream-mesh:{original.GetInstanceID()}",
                                    $"「{original.name}」のメッシュを他のツールのプレビューが差し替えているため、画像のなめらかな貼り付けをプレビューに出せません");
                            }
                            return;
                        }
                        RendererMeshAccess.SetSharedMesh(proxy, o.displayMesh);
                    }
                    // ドラッグ中に作った表示用メッシュなら、箱が動いたフレームだけ投影 UV を書き換える
                    o.dragUvs?.Update();

                    proxy.GetSharedMaterials(_buffer);
                    if (o.lastInput != null && o.lastResult != null && SameMaterials(_buffer, o.lastInput))
                    {
                        proxy.sharedMaterials = o.lastResult;
                        return;
                    }
                    var result = AppendOverlayMaterials(_buffer, o.baseSlotCount, o.materials, o.tailCount);
                    if (result == null) return;
                    o.lastInput = _buffer.ToArray();
                    o.lastResult = result;
                    proxy.sharedMaterials = result;
                }
                catch (Exception ex)
                {
                    Debug.LogError($"{LogPrefix}重ね貼りプレビューの反映に失敗しました: {ex}");
                }
            }

            private static bool SameMaterials(List<Material> a, Material[] b)
            {
                if (a.Count != b.Length) return false;
                for (int i = 0; i < b.Length; i++)
                {
                    if (a[i] != b[i]) return false;
                }
                return true;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                foreach (var o in _overlays.Values)
                {
                    foreach (var material in o.materials)
                    {
                        if (material != null) Object.DestroyImmediate(material);
                    }
                }
                _overlays.Clear();
                _shared.Release();
            }
        }

        private sealed class EmptyNode : IRenderFilterNode
        {
            public RenderAspects WhatChanged => 0;

            public void OnFrame(Renderer original, Renderer proxy)
            {
            }
        }
    }
}
