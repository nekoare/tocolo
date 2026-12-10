// 流用元: dev.nekoare.tex-col-adjuster/Editor/NDMF/TexColorAdjusterPreview.cs（観測・マテリアル差し替えノード）
//         dev.nekoare.uv-side-splitter/Editor/NDMF/UvSideSplitPreview.cs（グループのデータ比較・設定ハッシュ）
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using nadena.dev.ndmf.preview;
using Nekoare.ClickRecolor.Editor.Masks;
using Nekoare.ClickRecolor.Editor.Picking;
using Nekoare.ClickRecolor.Editor.Pipeline;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using Nekoare.ClickRecolor.Editor.Preset;

namespace Nekoare.ClickRecolor.Editor.NDMF
{
    /// <summary>
    /// 選択範囲のハイライトの状態（設計 §8.3）。ツール（ToolSession）が RecolorPreview.Highlight に publish し、
    /// プレビューが観測する。値で比べる（同じ値の publish ではノードを作り直さない）。
    /// ハイライトする編集は id の集合（連結なら全メンバー。テクスチャごとに 1 つずつ効く）
    /// </summary>
    internal readonly struct HighlightState : IEquatable<HighlightState>
    {
        /// <summary>ハイライトする編集の id（連結なら全メンバー・edits の並び順）。無ければ null</summary>
        public readonly string[] editIds;
        /// <summary>ハイライトを出すか（ツール有効・小窓「表示切替」の［選択範囲］ON・編集あり）</summary>
        public readonly bool enabled;

        /// <summary>編集 1 件だけをハイライトする状態（editId が null なら編集なし）</summary>
        public HighlightState(string editId, bool enabled)
            : this(editId != null ? new[] { editId } : null, enabled)
        {
        }

        public HighlightState(string[] editIds, bool enabled)
        {
            this.editIds = editIds != null && editIds.Length > 0 ? editIds : null;
            this.enabled = enabled;
        }

        /// <summary>
        /// edit とその連結の全メンバー（Scene ツールの EditGroups.Members）の id でハイライトする状態。edit が null なら編集なし
        /// </summary>
        public static HighlightState For(ClickRecolor component, RecolorEdit edit, bool enabled = true)
        {
            if (edit == null) return new HighlightState((string[])null, enabled);
            var members = SceneTool.EditGroups.Members(component, edit);
            var ids = new List<string>(members.Count);
            foreach (var m in members)
            {
                if (m != null && m.id != null && !ids.Contains(m.id)) ids.Add(m.id);
            }
            return new HighlightState(ids.ToArray(), enabled);
        }

        /// <summary>id がハイライトする編集に入っているか（enabled は見ない）</summary>
        public bool Contains(string id)
        {
            if (id == null || editIds == null) return false;
            foreach (var e in editIds)
            {
                if (e == id) return true;
            }
            return false;
        }

        /// <summary>順序込みで比べる（同じ連結でも並びが変わったら別の値）</summary>
        public bool Equals(HighlightState other)
        {
            if (enabled != other.enabled) return false;
            if (ReferenceEquals(editIds, other.editIds)) return true;
            if (editIds == null || other.editIds == null || editIds.Length != other.editIds.Length) return false;
            for (int i = 0; i < editIds.Length; i++)
            {
                if (editIds[i] != other.editIds[i]) return false;
            }
            return true;
        }

        public override bool Equals(object obj) => obj is HighlightState other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = enabled ? 1 : 0;
                if (editIds != null)
                {
                    foreach (var id in editIds) h = h * 397 ^ (id != null ? id.GetHashCode() : 0);
                }
                return h;
            }
        }

        public override string ToString() =>
            $"HighlightState([{(editIds != null ? string.Join(",", editIds) : "")}], {enabled})";
    }

    /// <summary>
    /// 色変えの結果をシーンに即時反映する NDMF プレビュー（設計 §8）。
    /// アバターごとに 1 グループ。テクスチャごとに RecolorPipeline で結果 RT を作り、
    /// そのテクスチャをメインに持つマテリアルの複製に束縛して差し替える。元マテリアル・元テクスチャには書かない。
    /// 担当範囲（RecolorScope）ごとに 1 つずつ置く: 本体は髪ツールより前で今までどおり参照の一致で差し替え、
    /// 髪用は髪ツールの後で、元の Renderer のスロット番号から髪ツールが入れたマテリアルを見つけ、そのメイン（髪ツールの出力）を土台にする
    /// </summary>
    internal class RecolorPreview : IRenderFilter
    {
        private const string LogPrefix = "[Tocolo]";

        private readonly RecolorScope _scope;

        public RecolorPreview() : this(RecolorScope.Main)
        {
        }

        public RecolorPreview(RecolorScope scope)
        {
            _scope = scope;
        }

        /// <summary>髪用は、髪ツールが髪用の入口より前に並ぶと宣言しているときだけ動く（宣言が無ければ本体が髪も今までどおり担当する）</summary>
        public bool IsEnabled(ComputeContext context) => _scope == RecolorScope.Main || HairToolTargets.OrderSupported;

        /// <summary>警告を出し済みの「編集 id + 種類」。同じ警告を Instantiate のたびに並べない</summary>
        private static readonly HashSet<string> s_warned = new HashSet<string>();

        /// <summary>
        /// 選択範囲のハイライトの状態（ToolSession が書く）。変わると Instantiate がやり直され、
        /// 結果 RT とマスクはキャッシュから取り直してハイライトの合成だけやり直す
        /// </summary>
        internal static readonly PublishedValue<HighlightState> Highlight =
            new PublishedValue<HighlightState>(default, "ClickRecolor/Highlight");

        /// <summary>
        /// お手本の測り直しの合図。ドラッグ中に後回しにした測り直しを、離したときにやらせる（MatchReference が値を進める）
        /// </summary>
        internal static readonly PublishedValue<int> MatchRemeasure = new PublishedValue<int>(0, "ClickRecolor/MatchRemeasure");

        // ── グループ ──

        /// <summary>GetTargetGroups から Instantiate へ渡すデータ。比較は参照（要素ごと）で行う</summary>
        internal sealed class GroupData
        {
            public GameObject avatar;
            public ClickRecolor[] components;
            /// <summary>
            /// 範囲の利用者（被覆・位置マップ・種の Tiling/Offset）にする Renderer: 対象テクスチャを使う全 Renderer（担当範囲で絞る前）。
            /// 本体と髪用で同じ一覧にして、同じ編集の範囲マスクを一致させる（MaskCache も共有される）
            /// </summary>
            public Renderer[] users;
            /// <summary>髪ツールから見た役割（対象でない Renderer は入らない）</summary>
            public Dictionary<Renderer, HairToolRole> roles;

            public static bool Same(GroupData a, GroupData b)
            {
                if (ReferenceEquals(a, b)) return true;
                if (a == null || b == null || a.avatar != b.avatar) return false;
                return SameArray(a.components, b.components) && SameArray(a.users, b.users) && SameRoles(a.roles, b.roles);
            }

            private static bool SameArray<T>(T[] a, T[] b) where T : Object
            {
                if (a == null || b == null) return a == b;
                if (a.Length != b.Length) return false;
                for (int i = 0; i < a.Length; i++)
                {
                    if (a[i] != b[i]) return false;
                }
                return true;
            }

            private static bool SameRoles(Dictionary<Renderer, HairToolRole> a, Dictionary<Renderer, HairToolRole> b)
            {
                if (a == null || b == null) return a == b;
                if (a.Count != b.Count) return false;
                foreach (var pair in a)
                {
                    if (!b.TryGetValue(pair.Key, out var role) || role != pair.Value) return false;
                }
                return true;
            }
        }

        public ImmutableList<RenderGroup> GetTargetGroups(ComputeContext context)
        {
            var groups = ImmutableList.CreateBuilder<RenderGroup>();
            // ハイライト中の色未設定の編集も対象にするので、ハイライトの切り替えで対象の Renderer が変わる
            var highlight = context.Observe(Highlight);
            foreach (var avatar in context.GetAvatarRoots())
            {
                try
                {
                    var components = context.GetComponentsInChildren<ClickRecolor>(avatar, true);
                    var textures = new HashSet<Texture2D>();
                    foreach (var component in components)
                    {
                        if (component == null) continue;
                        // List は参照比較なので、編集の中身のハッシュで変化を拾う
                        context.Observe(component, ComputeEditsHash);
                        CollectTargetTextures(component, textures, highlight);
                    }
                    if (textures.Count == 0) continue;
                    // 髪ツールの対象・統合の切り替えで、本体と髪用の担当が入れ替わる
                    var roles = HairToolTargets.ObserveRoles(context, avatar);

                    var candidates = new List<Renderer>();
                    foreach (var renderer in context.GetComponentsInChildren<Renderer>(avatar, true))
                    {
                        if (!(renderer is SkinnedMeshRenderer || renderer is MeshRenderer)) continue;
                        if (!context.ActiveInHierarchy(renderer.gameObject)) continue;
                        // マテリアル差し替え・メインテクスチャの差し替え・シェーダーの変更でグループを作り直す。
                        // シェーダーは重ね貼りにするか（DecalOverlayMaterial.UseOverlay）を変え、重ね貼りだけのテクスチャは対象に入らないので、
                        // 見ていないと焼き込みに切り替わっても作り直されない
                        var materials = context.Observe(renderer, r => r.sharedMaterials, SameMaterialArray);
                        if (materials == null) continue;
                        foreach (var material in materials)
                        {
                            if (material != null) context.Observe(material, ShaderAndMainTexture);
                        }
                        candidates.Add(renderer);
                    }

                    var users = CollectRenderers(candidates, textures);
                    var renderers = HairToolTargets.FilterScope(users, roles, _scope);
                    if (renderers.Count == 0) continue;

                    var data = new GroupData { avatar = avatar, components = components, users = users.ToArray(), roles = roles };
                    groups.Add(RenderGroup.For(renderers).WithData(data, GroupData.Same));
                }
                catch (Exception ex)
                {
                    Debug.LogError($"{LogPrefix}プレビューの対象収集に失敗しました（{(avatar != null ? avatar.name : "?")}）: {ex}");
                }
            }
            return groups.ToImmutable();
        }

        public Task<IRenderFilterNode> Instantiate(
            RenderGroup group,
            IEnumerable<(Renderer, Renderer)> proxyPairs,
            ComputeContext context)
        {
            var entries = new List<PreviewTextureCache.Entry>();
            // 結果 RT を描き直す単位（元テクスチャのハンドルは Entry へ渡すまでここが持つ）
            var pendings = new List<PendingTexture>();
            var leases = new List<PreviewMaterialCache.Lease>();
            // ハイライトを掛けた RT（ノード所有。キャッシュしない）
            var owned = new List<RenderTexture>();
            // 「このパーツだけ」で分けたメッシュ（SplitMeshCache。新旧のノードで共有する）
            var meshes = new Dictionary<Renderer, Split.SplitMeshCache.Entry>();
            // 束縛した RT（ハイライト付きを含む）→ 縞の無い結果 RT と元テクスチャ。スポイトが見えている色を読むのに使う
            var plainOf = new Dictionary<RenderTexture, (RenderTexture plain, Texture2D source)>();
            bool handedOver = false;
            try
            {
                var data = group.GetData<GroupData>();
                // ハイライトの状態の変化（編集の切り替え・小窓「表示切替」の［選択範囲］・ツールの終了）でもやり直す。
                // 色未設定の編集もハイライト中はプレビューの対象にするので、計画を作る前に取る
                var highlight = context.Observe(Highlight);
                var plans = BuildPlans(data, context, highlight, out var order);
                if (plans.Count == 0) return Task.FromResult<IRenderFilterNode>(new EmptyNode());
                // お手本に合わせる編集の控えを、結果のキャッシュ鍵（ComputeTextureHash）を作る前に測り直しておく
                if (_scope == RecolorScope.Main)
                {
                    context.Observe(MatchRemeasure);
                    RefreshMatchReferences(data, plans, context);
                }
                // 髪用の入口（髪ツールの出力の上）にはお手本に合わせる編集を掛けない（Run が土台の上では捨てる）ので、統計を取る前に外す
                // 「このパーツだけ」の編集も掛けない（キメラヘアマスターが差し替えた髪のメッシュ・マテリアルの上では分けない）
                else foreach (var plan in plans.Values) plan.edits.RemoveAll(e => (e.matchEnabled && !e.HasDecal) || Split.SplitSelection.IsSeparating(e));

                var pairs = new List<(Renderer original, Renderer proxy)>();
                foreach (var (original, proxy) in proxyPairs)
                {
                    if (original == null || proxy == null) continue;
                    pairs.Add((original, proxy));
                }
                var originals = new List<Renderer>();
                if (data?.users != null)
                {
                    foreach (var renderer in data.users)
                    {
                        if (renderer != null) originals.Add(renderer);
                    }
                }
                foreach (var renderer in originals)
                {
                    var materials = context.Observe(renderer, r => r.sharedMaterials, SameMaterialArray);
                    if (materials == null) continue;
                    // 元マテリアルの編集（色・Tiling/Offset 等）に追従させる（複製を作り直す）
                    foreach (var material in materials)
                    {
                        if (material != null) context.Observe(material);
                    }
                }

                // 髪用: 元の Renderer のスロット番号から、髪ツールが入れたマテリアルと土台を決める
                var hairSlots = _scope == RecolorScope.ChmHair ? PlanHairSlots(pairs, plans) : null;
                var units = hairSlots != null ? UnitsOf(hairSlots, order) : UnitsOf(order, pairs);
                // このパーツだけ（本体だけ）: 分けるグループの単位を足し、単位ごとに掛ける編集を決める
                var split = _scope == RecolorScope.Main ? PlanSplit(plans, order, pairs, originals) : null;
                var planOf = PlansOfUnits(units, plans, split);
                // 色調補正を焼き込むテクスチャ（本体だけ。髪用の入口は髪ツールの出力を土台にするので焼かない）
                var adjustOf = _scope == RecolorScope.Main ? ResolveColorAdjusts(plans, originals) : null;

                // 連結の統計を共有する編集（全テクスチャぶん）。結果 RT の鍵に、同じ連結の他のメンバーの中身も入れる
                var groupMembers = CollectGroupStatsMembers(plans, order);

                // 1 段目: 単位ごとに結果 RT のキャッシュを引き、無いものは PrepareJob まで済ませる
                // （連結の統計は全単位の Job がそろってから共有する）
                var usersOf = new Dictionary<Texture2D, List<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)>>();
                var entryOf = new Dictionary<TextureUnit, PreviewTextureCache.Entry>();
                foreach (var unit in units)
                {
                    var texture = unit.source;
                    var plan = planOf[unit];
                    if (!usersOf.TryGetValue(texture, out var users))
                    {
                        // 再インポート（画素の変更）でも作り直す
                        context.Observe(texture, t => t.imageContentsHash);
                        // 「画像を入れる」の画像も、描き直して再インポートしたら作り直す
                        // （EditHash に畳むだけでは、コンポーネントが変わったときにしか観測されない）。
                        // 単位ごとの計画ではなくテクスチャの計画を見る（分けた編集は元の単位の計画に入らない）
                        foreach (var edit in plans[texture].edits)
                        {
                            if (edit != null && edit.HasDecal) context.Observe(edit.decalTexture, t => t.imageContentsHash);
                        }
                        users = CollectUsers(originals, texture);
                        usersOf[texture] = users;
                        WarnUnreadableUsers(texture, users);
                    }

                    var adjust = AdjustFor(adjustOf, unit);
                    var filter = FilterFor(split, plans, unit);
                    var hash = TextureUnit.FoldSplit(
                        TextureUnit.FoldBase(ComputeTextureHash(plan.edits, users, groupMembers, plan.overlay), unit.baseTexture), unit.splitKey);
                    if (adjust != null) unchecked { hash = hash * 31 + adjust.Hash(); }
                    if (plan.divisor > 1) unchecked { hash = hash * 31 + plan.divisor; }
                    if (filter != null) unchecked { hash = hash * 31 + filter.Hash; }
                    var key = new PreviewTextureCache.Key(texture, hash, plan.size);
                    var entry = PreviewTextureCache.TryAcquire(key);
                    if (entry != null)
                    {
                        entries.Add(entry);
                        entryOf[unit] = entry;
                        continue;
                    }

                    // 元テクスチャのデコード結果を Entry に持たせる。PrepareJob / Run の中の読み込み（同じ大きさ）が
                    // このハンドルのキャッシュに当たる。スライダー操作でノードを作り直すときは、新ノードの Instantiate の間
                    // 旧ノードの Entry がまだハンドルを持っているので参照が途切れず、PNG を再デコードしない
                    // （旧ノードは新ノードができた後に破棄される）
                    var pending = new PendingTexture { unit = unit, plan = plan, key = key, colorAdjust = adjust, triangleFilter = filter };
                    pendings.Add(pending);
                    pending.source = SourceTextureLoader.Acquire(texture, plan.size);
                    pending.jobs = RecolorPipeline.RebaseStats(
                        PrepareJobs(texture, plan, users, originals), unit.baseTexture, texture, plan.size,
                        MaskContext.For(plan.root, originals), adjust);
                }

                // 描き直す単位の連結の統計を共有する。キャッシュに当たった単位のメンバーも、統計を取るためだけに PrepareJob する
                // （その単位は Run しない。マスクは MaskCache に当たることが多い）
                var allJobs = new List<EditJob>();
                var sharedGroups = new HashSet<string>();
                foreach (var pending in pendings)
                {
                    foreach (var job in pending.jobs)
                    {
                        allJobs.Add(job);
                        if (RecolorPipeline.SharesGroupStats(job.edit)) sharedGroups.Add(job.edit.groupId);
                    }
                }
                if (sharedGroups.Count > 0)
                {
                    foreach (var unit in units)
                    {
                        if (!entryOf.ContainsKey(unit)) continue;
                        var texture = unit.source;
                        var plan = planOf[unit];
                        var maskContext = MaskContext.For(plan.root, originals);
                        foreach (var edit in plan.edits)
                        {
                            if (!RecolorPipeline.SharesGroupStats(edit) || !sharedGroups.Contains(edit.groupId)) continue;
                            if (edit.seedRenderer == null && RecolorPipeline.NeedsSeedRenderer(edit)) continue;
                            var job = RecolorPipeline.PrepareJob(edit, texture, plan.size, usersOf[texture], context: maskContext);
                            if (job == null) continue;
                            allJobs.AddRange(RecolorPipeline.RebaseStats(
                                new[] { job }, unit.baseTexture, texture, plan.size, maskContext, AdjustFor(adjustOf, unit)));
                        }
                    }
                }
                RecolorPipeline.ShareGroupStats(allJobs);

                // 2 段目: 描き直す単位ごとに Run
                foreach (var pending in pendings)
                {
                    var rt = Render(pending.unit, pending.plan, pending.jobs, originals, pending.colorAdjust, pending.triangleFilter);
                    if (rt == null) continue;
                    var entry = PreviewTextureCache.Add(pending.key, rt, pending.source);
                    pending.source = null; // 所有権を Entry へ渡した（Entry の破棄で Dispose）
                    entries.Add(entry);
                    entryOf[pending.unit] = entry;
                }

                // 単位ごとの結果 RT
                var results = new Dictionary<TextureUnit, RenderTexture>();
                foreach (var unit in units)
                {
                    if (!entryOf.TryGetValue(unit, out var entry)) continue;
                    results[unit] = entry.texture;
                    plainOf[entry.texture] = (entry.texture, unit.source);

                    // 現在の編集がこのテクスチャに効いていれば、結果 RT にハイライトを掛けた別の RT を束縛する
                    var highlighted = CreateHighlighted(
                        highlight, unit.source, planOf[unit], usersOf[unit.source], entry.texture, originals, FilterFor(split, plans, unit));
                    if (highlighted != null)
                    {
                        owned.Add(highlighted);
                        results[unit] = highlighted;
                        plainOf[highlighted] = (entry.texture, unit.source);
                    }
                }

                // マテリアルの差し替え配列（Renderer ごと。OnFrame でアロケーションしないよう先に作る）
                int owner = PreviewMaterialCache.OwnerOf(data?.avatar, (int)_scope);
                var overrides = hairSlots != null
                    ? ReplaceHairSlots(owner, pairs, hairSlots, results, leases)
                    : ReplaceMainSlots(owner, pairs, results, leases, adjustOf);
                if (split != null && !split.IsEmpty) ApplySplit(owner, pairs, split, results, leases, overrides, meshes, adjustOf);
                if (overrides.Count == 0) return Task.FromResult<IRenderFilterNode>(new EmptyNode());

                handedOver = true;
                return Task.FromResult<IRenderFilterNode>(new Node(overrides, leases, entries, owned, meshes, plainOf));
            }
            catch (Exception ex)
            {
                Debug.LogError($"{LogPrefix}プレビューの生成に失敗しました: {ex}");
                return Task.FromResult<IRenderFilterNode>(new EmptyNode());
            }
            finally
            {
                if (!handedOver)
                {
                    // 作りかけのノードを捨てる（表示中の旧ノードと共有している複製は、旧ノードの結果 RT に戻る）
                    foreach (var lease in leases) PreviewMaterialCache.Release(lease);
                    foreach (var entry in entries) PreviewTextureCache.Release(entry);
                    foreach (var rt in owned) RecolorPipeline.DestroyWorkTexture(rt);
                    foreach (var mesh in meshes.Values) Split.SplitMeshCache.Release(mesh);
                }
                // Entry へ渡せなかった（Run できなかった・例外）元テクスチャのハンドルを手放す
                foreach (var pending in pendings) pending.source?.Dispose();
                // 全単位の Run とハイライトでマスクを使い終えたので、ここで 1 回だけ減らす
                // （Run の途中で減らすと、連結の統計のために先に準備した他のテクスチャのマスクを捨ててしまう）。
                // あふれて捨てた編集のマスクは、次にその編集を描くときに PrepareJob が作り直す
                MaskCache.Trim();
            }
        }

        // ── 差し替え ──

        /// <summary>
        /// 本体: 計画のテクスチャのうち、担当する Renderer（pairs）がメインに使っているものごとに 1 単位（土台なし）。
        /// 髪用の入口だけが使うテクスチャの結果は作らない（範囲の利用者には入るので計画には残る）
        /// </summary>
        private static List<TextureUnit> UnitsOf(List<Texture2D> order, List<(Renderer original, Renderer proxy)> pairs)
        {
            var used = new HashSet<Texture2D>();
            foreach (var (_, proxy) in pairs)
            {
                foreach (var material in proxy.sharedMaterials)
                {
                    if (MaterialTextureResolver.TryGetMainTexture(material, out var info)) used.Add(info.texture);
                }
            }
            var units = new List<TextureUnit>(order.Count);
            foreach (var texture in order)
            {
                if (used.Contains(texture)) units.Add(new TextureUnit(texture, null));
            }
            return units;
        }

        /// <summary>髪用: 差し替えるスロットに現れる (元テクスチャ, 土台) の組（計画のテクスチャ順）</summary>
        private static List<TextureUnit> UnitsOf(Dictionary<Renderer, List<HairSlot>> hairSlots, List<Texture2D> order)
        {
            var units = new List<TextureUnit>();
            var seen = new HashSet<TextureUnit>();
            foreach (var texture in order)
            {
                foreach (var slots in hairSlots.Values)
                {
                    foreach (var slot in slots)
                    {
                        if (slot.source != texture) continue;
                        var unit = new TextureUnit(slot.source, slot.baseTexture);
                        if (seen.Add(unit)) units.Add(unit);
                    }
                }
            }
            return units;
        }

        /// <summary>髪用: 元の Renderer のマテリアルと、上流（髪ツール）が差し替えた後の proxy のマテリアルを番号で対応させる</summary>
        private static Dictionary<Renderer, List<HairSlot>> PlanHairSlots(
            List<(Renderer original, Renderer proxy)> pairs, Dictionary<Texture2D, TexturePlan> plans)
        {
            var result = new Dictionary<Renderer, List<HairSlot>>();
            var sources = new HashSet<Texture2D>(plans.Keys);
            foreach (var (original, proxy) in pairs)
            {
                var slots = ChmHairSlots.Plan(original.sharedMaterials, proxy.sharedMaterials, sources, out bool mismatch);
                if (mismatch)
                {
                    WarnOnceByKey($"hair-slots:{original.GetInstanceID()}",
                        $"「{original.name}」のマテリアルの数が他のツールのプレビューで変わったため、色変えをプレビューに出せません");
                }
                if (slots.Count > 0) result[original] = slots;
            }
            return result;
        }

        /// <summary>本体: proxy のメインが計画のテクスチャ（参照の一致）のスロットを、結果 RT を束縛した複製に差し替える</summary>
        private static Dictionary<Renderer, Material[]> ReplaceMainSlots(
            int owner, List<(Renderer original, Renderer proxy)> pairs, Dictionary<TextureUnit, RenderTexture> results, List<PreviewMaterialCache.Lease> leases,
            Dictionary<Texture2D, LilColorAdjust> adjustOf)
        {
            var cloneOf = new Dictionary<Material, Material>();
            var overrides = new Dictionary<Renderer, Material[]>();
            foreach (var (original, proxy) in pairs)
            {
                // 上流のフィルタが差し替えた結果を入力にする
                var materials = proxy.sharedMaterials;
                Material[] replaced = null;
                for (int i = 0; i < materials.Length; i++)
                {
                    var material = materials[i];
                    if (!MaterialTextureResolver.TryGetMainTexture(material, out var info)) continue;
                    if (!results.TryGetValue(new TextureUnit(info.texture, null), out var rt) || rt == null) continue;

                    if (!cloneOf.TryGetValue(material, out var clone))
                    {
                        var lease = PreviewMaterialCache.Acquire(owner, material, info.propertyName, info.texture, rt, CloneSuffix,
                            adjustOf != null && adjustOf.ContainsKey(info.texture));
                        leases.Add(lease);
                        clone = lease.Material;
                        cloneOf.Add(material, clone);
                    }
                    replaced ??= (Material[])materials.Clone();
                    replaced[i] = clone;
                }
                if (replaced != null) overrides[original] = replaced;
            }
            return overrides;
        }

        /// <summary>髪用: 計画したスロットを、今のマテリアル（髪ツールの複製）に結果 RT を束縛した複製に差し替える</summary>
        private static Dictionary<Renderer, Material[]> ReplaceHairSlots(
            int owner,
            List<(Renderer original, Renderer proxy)> pairs,
            Dictionary<Renderer, List<HairSlot>> hairSlots,
            Dictionary<TextureUnit, RenderTexture> results,
            List<PreviewMaterialCache.Lease> leases)
        {
            var cloneOf = new Dictionary<(Material, TextureUnit), Material>();
            var overrides = new Dictionary<Renderer, Material[]>();
            foreach (var (original, proxy) in pairs)
            {
                if (!hairSlots.TryGetValue(original, out var slots)) continue;
                var materials = proxy.sharedMaterials;
                Material[] replaced = null;
                foreach (var slot in slots)
                {
                    if (slot.slot >= materials.Length || materials[slot.slot] != slot.current) continue;
                    var unit = new TextureUnit(slot.source, slot.baseTexture);
                    if (!results.TryGetValue(unit, out var rt) || rt == null) continue;

                    if (!cloneOf.TryGetValue((slot.current, unit), out var clone))
                    {
                        var replacedTexture = slot.baseTexture != null ? slot.baseTexture : slot.source;
                        var lease = PreviewMaterialCache.Acquire(owner, slot.current, slot.propertyName, replacedTexture, rt, CloneSuffix);
                        leases.Add(lease);
                        clone = lease.Material;
                        cloneOf.Add((slot.current, unit), clone);
                    }
                    replaced ??= (Material[])materials.Clone();
                    replaced[slot.slot] = clone;
                }
                if (replaced != null) overrides[original] = replaced;
            }
            return overrides;
        }

        // ── このパーツだけ ──

        /// <summary>
        /// 計画の「このパーツだけ」の編集（重ね貼りの編集を除く）で移す三角形を、担当する Renderer（pairs）の分だけ集めてグループに分ける。
        /// 分ける編集が無ければ null
        /// </summary>
        private static Split.SplitPlan PlanSplit(
            Dictionary<Texture2D, TexturePlan> plans, List<Texture2D> order,
            List<(Renderer original, Renderer proxy)> pairs, List<Renderer> originals)
        {
            HashSet<Renderer> targets = null;
            var separated = new List<(RecolorEdit, Dictionary<(Renderer renderer, int submesh), HashSet<int>>)>();
            foreach (var texture in order)
            {
                var plan = plans[texture];
                IReadOnlyList<Renderer> boxRenderers = null;
                foreach (var edit in plan.edits)
                {
                    if (!Split.SplitSelection.IsSeparating(edit) || plan.overlay.Contains(edit)) continue;
                    if (targets == null)
                    {
                        targets = new HashSet<Renderer>();
                        foreach (var (original, _) in pairs) targets.Add(original);
                    }
                    // 箱の中は「箱の中」のマスクと同じく、除外リストの Renderer を外して調べる
                    boxRenderers ??= MaskContext.For(plan.root, originals)?.RenderersWithoutExcluded() ?? originals;
                    var sets = Split.SplitSelection.Collect(edit, plan.root, boxRenderers);
                    var outside = new List<(Renderer, int)>();
                    foreach (var key in sets.Keys)
                    {
                        if (!targets.Contains(key.renderer)) outside.Add(key);
                    }
                    foreach (var key in outside) sets.Remove(key);
                    // ほかと重なっていなければ分けない（分けない編集として元のテクスチャに掛ける）。比べる相手は元のテクスチャを掛ける全 Renderer
                    if (!Split.SplitNeed.IsNeeded(edit, sets, originals)) continue;
                    separated.Add((edit, sets));
                }
            }
            return separated.Count > 0 ? Split.SplitPlan.Build(separated) : null;
        }

        /// <summary>
        /// 単位ごとに掛ける編集の計画。分ける編集が無いテクスチャは今までどおりテクスチャの計画そのもの。
        /// 分ける編集があるテクスチャは、元の単位に分けない編集だけを掛け、split のグループごとの単位（units に足す）に分けない編集＋組の編集を掛ける
        /// </summary>
        private static Dictionary<TextureUnit, TexturePlan> PlansOfUnits(
            List<TextureUnit> units, Dictionary<Texture2D, TexturePlan> plans, Split.SplitPlan split)
        {
            var planOf = new Dictionary<TextureUnit, TexturePlan>();
            foreach (var unit in units)
            {
                var plan = plans[unit.source];
                planOf[unit] = split != null && HasSeparating(plan, split) ? plan.With(split.EditsForOriginal(plan.edits)) : plan;
            }
            if (split == null) return planOf;
            foreach (var group in split.groups)
            {
                if (group.texture == null || !plans.TryGetValue(group.texture, out var plan)) continue;
                var unit = new TextureUnit(group.texture, null, group.key);
                if (planOf.ContainsKey(unit)) continue;
                units.Add(unit);
                var groupPlan = plan.With(split.EditsForGroup(plan.edits, group));
                // 色は元の大きさで変え、結果だけ縮める（ビルド・書き出しと同じ。RecolorPipeline.Downscale）
                groupPlan.divisor = System.Math.Max(1, plan.size / group.ScaledSize(plan.size));
                planOf[unit] = groupPlan;
            }
            return planOf;
        }

        private static bool HasSeparating(TexturePlan plan, Split.SplitPlan split)
        {
            foreach (var edit in plan.edits)
            {
                if (split.Separates(edit)) return true;
            }
            return false;
        }

        /// <summary>
        /// 分けるグループのある Renderer のメッシュを分けたものにし、マテリアル配列の末尾にグループの結果 RT を束縛した複製を足す（overrides を書き換える）。
        /// 複製は元の単位の複製と別物にするため、借りる側の識別にグループの鍵を混ぜる（PreviewMaterialCache は同じ鍵の複製に 1 つの RT しか差せない）。
        /// 上流がメッシュを差し替えている・マテリアルがサブメッシュより少ない Renderer は分けない（三角形の番号が元のメッシュのもののため）
        /// </summary>
        private static void ApplySplit(
            int owner,
            List<(Renderer original, Renderer proxy)> pairs,
            Split.SplitPlan split,
            Dictionary<TextureUnit, RenderTexture> results,
            List<PreviewMaterialCache.Lease> leases,
            Dictionary<Renderer, Material[]> overrides,
            Dictionary<Renderer, Split.SplitMeshCache.Entry> meshes,
            Dictionary<Texture2D, LilColorAdjust> adjustOf)
        {
            var groupIndex = new Dictionary<Split.SplitPlan.Group, int>();
            for (int i = 0; i < split.groups.Count; i++) groupIndex[split.groups[i]] = i;

            foreach (var (original, proxy) in pairs)
            {
                // この Renderer で移す (サブメッシュ, グループ, 三角形)。サブメッシュ・グループの順に並べて、同じ選び方なら同じメッシュの鍵にする
                var parts = new List<(int submesh, Split.SplitPlan.Group group, List<int> triangles)>();
                foreach (var pair in split.triangles)
                {
                    if (pair.Key.renderer != original) continue;
                    foreach (var byGroup in pair.Value) parts.Add((pair.Key.submesh, byGroup.Key, byGroup.Value));
                }
                if (parts.Count == 0) continue;
                parts.Sort((a, b) => a.submesh != b.submesh ? a.submesh.CompareTo(b.submesh) : groupIndex[a.group].CompareTo(groupIndex[b.group]));

                var source = RendererMeshAccess.GetSharedMesh(proxy);
                if (source == null || source != RendererMeshAccess.GetSharedMesh(original))
                {
                    WarnOnceByKey($"split-mesh:{original.GetInstanceID()}",
                        $"「{original.name}」のメッシュが他のツールのプレビューで変わっているため、「このパーツだけ」をプレビューに出せません");
                    continue;
                }
                var upstream = proxy.sharedMaterials;
                if (!Split.MeshSplitter.CanSplit(source, upstream.Length))
                {
                    WarnOnceByKey($"split-slots:{original.GetInstanceID()}",
                        $"「{original.name}」はマテリアルの数がサブメッシュの数より少ないか、メッシュのRead/Writeが無効なため、「このパーツだけ」で分けられません");
                    continue;
                }

                var moves = new List<Split.MeshSplitter.Move>();
                var clones = new List<Material>();
                foreach (var (submesh, group, triangles) in parts)
                {
                    // マテリアルの番号とサブメッシュの番号はそろっている（CanSplit）。分ける前のマテリアルを複製元にする
                    var material = upstream[submesh];
                    if (!MaterialTextureResolver.TryGetMainTexture(material, out var info) || info.texture != group.texture) continue;
                    if (!results.TryGetValue(new TextureUnit(group.texture, null, group.key), out var rt) || rt == null) continue;
                    int groupOwner;
                    unchecked { groupOwner = owner * 31 + group.key.GetHashCode(); }
                    var lease = PreviewMaterialCache.Acquire(groupOwner, material, info.propertyName, info.texture, rt, CloneSuffix,
                        adjustOf != null && adjustOf.ContainsKey(info.texture));
                    leases.Add(lease);
                    moves.Add(new Split.MeshSplitter.Move(submesh, triangles));
                    clones.Add(lease.Material);
                }
                if (moves.Count == 0) continue;

                var entry = Split.SplitMeshCache.Acquire(source, upstream.Length, moves);
                if (entry == null) continue;
                meshes[original] = entry;

                var current = overrides.TryGetValue(original, out var replaced) ? replaced : upstream;
                var materials = new Material[entry.firstAppended + clones.Count];
                for (int i = 0; i < current.Length && i < entry.firstAppended; i++) materials[i] = current[i];
                for (int i = 0; i < clones.Count; i++) materials[entry.firstAppended + i] = clones[i];
                overrides[original] = materials;
            }
        }

        /// <summary>プレビューの複製の名前に付ける印</summary>
        private const string CloneSuffix = " (ClickRecolor)";

        // ── テクスチャごとの計画 ──

        private sealed class TexturePlan
        {
            public int size;
            /// <summary>グラデーションの位置の基準（そのテクスチャに最初に効くコンポーネントの Transform）</summary>
            public Transform root;
            public readonly List<RecolorEdit> edits = new List<RecolorEdit>();
            /// <summary>edits のうち重ね貼りで貼る編集（ハイライト中だけ入る。結果 RT を変えないのでハッシュに入れない）</summary>
            public readonly HashSet<RecolorEdit> overlay = new HashSet<RecolorEdit>();

            /// <summary>結果を縦横何分の 1 に縮めて束縛するか（「このパーツだけ」のグループの画質。ふつうは 1）</summary>
            public int divisor = 1;

            /// <summary>解像度・基準はそのままで、編集を edits（この計画の編集から選んだもの）に絞った計画</summary>
            public TexturePlan With(List<RecolorEdit> edits)
            {
                var plan = new TexturePlan { size = size, root = root };
                plan.edits.AddRange(edits);
                foreach (var edit in edits)
                {
                    if (overlay.Contains(edit)) plan.overlay.Add(edit);
                }
                return plan;
            }
        }

        /// <summary>
        /// プレビューに効く編集をテクスチャごとに適用順でまとめる。解像度と位置の基準はビルドと同じく、そのテクスチャを焼く編集を
        /// 最初に持つコンポーネント（TextureOwners.FirstBaking）のもの。
        /// ハイライト中の色未設定の編集も入れる（色は変わらず、ハイライトだけ乗る）。
        /// ついでに各コンポーネントの編集ハッシュを観測する
        /// </summary>
        private static Dictionary<Texture2D, TexturePlan> BuildPlans(
            GroupData data, ComputeContext context, in HighlightState highlight, out List<Texture2D> order)
        {
            var plans = new Dictionary<Texture2D, TexturePlan>();
            order = new List<Texture2D>();
            if (data?.components == null) return plans;
            var owners = TextureOwners.FirstBaking(data.components, c => c.previewEnabled);

            foreach (var component in data.components)
            {
                if (component == null) continue;
                context.Observe(component, ComputeEditsHash);
                if (!component.previewEnabled) continue;

                foreach (var edit in PresetCarriers.EditsOf(component))
                {
                    if (!IsTexturePreviewTarget(component, edit, highlight, out bool overlay)) continue;
                    if (!plans.TryGetValue(edit.sourceTexture, out var plan))
                    {
                        // ハイライト中だけ扱う編集しか無いテクスチャは、その編集のコンポーネントを基準にする
                        var owner = owners.Of(edit.sourceTexture);
                        if (owner == null) owner = component;
                        plan = new TexturePlan { size = (int)owner.previewResolution, root = owner.transform };
                        plans.Add(edit.sourceTexture, plan);
                        order.Add(edit.sourceTexture);
                    }
                    plan.edits.Add(edit);
                    if (overlay) plan.overlay.Add(edit);
                }
            }
            return plans;
        }

        /// <summary>
        /// 計画に入っているお手本に合わせる編集のお手本を測り直し、控えを書き換える（MatchReference.Refresh）。
        /// お手本の Renderer のマテリアル・メインテクスチャ・テクスチャの中身を観測する（アバターの外の物でも変われば作り直す）。
        /// お手本の色を変える編集は同じアバターのコンポーネントにあり、その変化はコンポーネントの観測で拾える
        /// </summary>
        private static void RefreshMatchReferences(GroupData data, Dictionary<Texture2D, TexturePlan> plans, ComputeContext context)
        {
            if (data?.components == null) return;
            foreach (var component in data.components)
            {
                if (component == null || component.edits == null) continue;
                foreach (var edit in component.edits)
                {
                    if (edit == null || !edit.enabled || !edit.matchEnabled || edit.sourceTexture == null) continue;
                    var renderer = edit.matchRenderer;
                    // 計画に入っていない（控えが無く色未設定の）編集も、お手本があれば測り直す（指定したときに測れなかった編集が、後で直れば効くように）
                    if (renderer == null) continue;
                    int size = plans.TryGetValue(edit.sourceTexture, out var plan) ? plan.size : (int)component.previewResolution;
                    var materials = context.Observe(renderer, r => r.sharedMaterials, SameMaterialArray);
                    if (materials != null && edit.matchSlot >= 0 && edit.matchSlot < materials.Length && materials[edit.matchSlot] != null)
                    {
                        context.Observe(materials[edit.matchSlot], ShaderAndMainTexture);
                    }
                    var texture = MatchReference.ReferenceTexture(renderer, edit.matchSlot);
                    if (texture != null) context.Observe(texture, t => t.imageContentsHash);
                    try
                    {
                        MatchReference.Refresh(component, edit, size, deferWhileDragging: true);
                    }
                    catch (Exception ex)
                    {
                        // お手本を測れなくても他の編集のプレビューは止めない（この編集は前の控えのまま）
                        WarnOnce(edit, "match", $"編集「{edit.name}」のお手本の色を測れませんでした: {ex.Message}");
                    }
                }
            }
        }

        /// <summary>全テクスチャの計画のうち、連結の統計を共有する編集（RecolorPipeline.SharesGroupStats。適用順）</summary>
        private static List<RecolorEdit> CollectGroupStatsMembers(Dictionary<Texture2D, TexturePlan> plans, List<Texture2D> order)
        {
            var result = new List<RecolorEdit>();
            foreach (var texture in order)
            {
                foreach (var edit in plans[texture].edits)
                {
                    if (RecolorPipeline.SharesGroupStats(edit)) result.Add(edit);
                }
            }
            return result;
        }

        /// <summary>
        /// プレビューに効く編集か: 有効・対象テクスチャあり・目標色あり（または画像入り）。
        /// 目標色が未設定の編集は見た目を変えないので、そのテクスチャは差し替えない（縮小した作業解像度の画像に置き換えない）。
        /// 画像入り（HasDecal）の編集は画像を貼るだけで見た目が変わるので、目標色が未設定でも対象にする。
        /// ビルド（RecolorPass）も同じ条件を使う（プレビューとビルドで効く編集を揃える）
        /// </summary>
        internal static bool IsPreviewTarget(RecolorEdit edit) =>
            edit != null && edit.enabled && (edit.hasTarget || edit.HasDecal) && edit.sourceTexture != null && !edit.HasMissingDecal;

        /// <summary>
        /// プレビューで扱う編集か: IsPreviewTarget に加えて、ハイライト中の編集なら目標色が未設定でも対象にする
        /// （クリック直後から選択範囲を見せる。パイプラインは目標色が未設定の編集を素通しするので、色は変わらずハイライトだけ乗る）。
        /// ビルドはハイライトを見ないので IsPreviewTarget(edit) のまま
        /// </summary>
        internal static bool IsPreviewTarget(RecolorEdit edit, in HighlightState highlight)
        {
            if (IsPreviewTarget(edit)) return true;
            return edit != null && edit.enabled && edit.sourceTexture != null
                && highlight.enabled && highlight.Contains(edit.id);
        }

        /// <summary>
        /// その編集の対象テクスチャを作業解像度の結果 RT に差し替えるか: IsPreviewTarget(edit, highlight) のうち、
        /// 重ね貼りで貼る編集（DecalOverlayMaterial.UseOverlay）はハイライト中だけ（範囲のハイライトは元テクスチャに出す）。
        /// 重ね貼りはテクスチャに何もしないので、ハイライト中でなければテクスチャを差し替えない（縮小した複製に置き換えない）。
        /// overlay はその編集が重ね貼りか
        /// </summary>
        private static bool IsTexturePreviewTarget(ClickRecolor component, RecolorEdit edit, in HighlightState highlight, out bool overlay)
        {
            overlay = false;
            if (!IsPreviewTarget(edit, highlight)) return false;
            overlay = Decal.DecalOverlayMaterial.UseOverlay(component, edit);
            return !overlay || (highlight.enabled && highlight.Contains(edit.id));
        }

        /// <summary>プレビューで扱う編集（ハイライト中の色未設定の編集を含む。重ね貼りの編集はハイライト中だけ）の対象テクスチャを textures に足す</summary>
        internal static void CollectTargetTextures(ClickRecolor component, HashSet<Texture2D> textures, in HighlightState highlight)
        {
            if (!component.previewEnabled) return;
            foreach (var edit in PresetCarriers.EditsOf(component))
            {
                if (!IsTexturePreviewTarget(component, edit, highlight, out _)) continue;
                textures.Add(edit.sourceTexture);
            }
        }

        /// <summary>結果 RT を描き直す単位 1 つぶん（Instantiate の 1 段目で作り、2 段目で Run する）</summary>
        private sealed class PendingTexture
        {
            public TextureUnit unit;
            public TexturePlan plan;
            public PreviewTextureCache.Key key;
            /// <summary>元テクスチャのハンドル（Entry へ渡したら null）</summary>
            public SourceTexture source;
            public List<EditJob> jobs;
            /// <summary>焼き込む色調補正（null なら焼かない）</summary>
            public LilColorAdjust colorAdjust;
            /// <summary>位置マップ・毛先マップに描く三角形の絞り込み（null なら全部描く）</summary>
            public TriangleFilter triangleFilter;
        }

        /// <summary>
        /// 単位の位置マップ・毛先マップに描く三角形の絞り込み: 分けたパーツの単位はその三角形だけ、分ける編集があるテクスチャの元の単位は分けた三角形を除く。
        /// どちらでもなければ null（全部描く）
        /// </summary>
        private static TriangleFilter FilterFor(Split.SplitPlan split, Dictionary<Texture2D, TexturePlan> plans, TextureUnit unit)
        {
            if (split == null || unit.baseTexture != null) return null;
            if (unit.splitKey != null)
            {
                var group = split.groups.Find(g => g.key == unit.splitKey);
                return group != null ? split.FilterFor(group) : null;
            }
            return plans.TryGetValue(unit.source, out var plan) && HasSeparating(plan, split) ? split.FilterExcludingGroupsOf(unit.source) : null;
        }

        /// <summary>計画のテクスチャのうち、色調補正を焼き込むもの（基準のコンポーネントが焼き込む設定で、使うマテリアルの値がそろっている）</summary>
        private static Dictionary<Texture2D, LilColorAdjust> ResolveColorAdjusts(Dictionary<Texture2D, TexturePlan> plans, List<Renderer> renderers)
        {
            Dictionary<Texture2D, LilColorAdjust> result = null;
            foreach (var pair in plans)
            {
                var component = pair.Value.root != null ? pair.Value.root.GetComponent<ClickRecolor>() : null;
                var adjust = LilColorAdjust.Resolve(component, pair.Key, renderers, out _);
                if (adjust == null) continue;
                result ??= new Dictionary<Texture2D, LilColorAdjust>();
                result[pair.Key] = adjust;
            }
            return result;
        }

        /// <summary>単位に焼き込む色調補正。土台のある単位（髪用）には焼かない</summary>
        private static LilColorAdjust AdjustFor(Dictionary<Texture2D, LilColorAdjust> adjustOf, TextureUnit unit) =>
            unit.baseTexture == null && adjustOf != null && adjustOf.TryGetValue(unit.source, out var adjust) ? adjust : null;

        /// <summary>
        /// 1 テクスチャぶんの編集を PrepareJob する（適用順）。種の Renderer が無い・マスクが作れない編集は警告して飛ばす
        /// </summary>
        private static List<EditJob> PrepareJobs(
            Texture2D texture,
            TexturePlan plan,
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users,
            IReadOnlyList<Renderer> renderers)
        {
            var jobs = new List<EditJob>();
            var context = MaskContext.For(plan.root, renderers);
            foreach (var edit in plan.edits)
            {
                if (edit.seedRenderer == null && RecolorPipeline.NeedsSeedRenderer(edit))
                {
                    WarnOnce(edit, "seed",
                        $"編集「{edit.name}」でクリックしたRendererが見つかりません（削除された可能性があります）。この編集はプレビューに反映されません");
                    continue;
                }
                var job = RecolorPipeline.PrepareJob(edit, texture, plan.size, users, context: context);
                if (job == null)
                {
                    WarnOnce(edit, "mask",
                        $"編集「{edit.name}」の選択範囲を作れませんでした（メッシュのRead/Writeが無効、GPUが使えない等）。この編集はプレビューに反映されません");
                    continue;
                }
                jobs.Add(job);
            }
            return jobs;
        }

        /// <summary>
        /// 1 単位ぶんの結果 RT（ミップ付き・ARGBHalf・Linear）を準備済みの jobs から作る（土台があれば土台から始める）。反映できる編集が 1 つも無ければ null
        /// </summary>
        /// <remarks>
        /// 元テクスチャの読み込みは呼び出し側（Instantiate）が同じ大きさで先に取り、結果の Entry に持たせている
        /// </remarks>
        private static RenderTexture Render(
            TextureUnit unit,
            TexturePlan plan,
            List<EditJob> jobs,
            IReadOnlyList<Renderer> renderers,
            LilColorAdjust colorAdjust,
            TriangleFilter triangleFilter)
        {
            if (jobs == null || jobs.Count == 0) return null;

            // Run の結果は最初からミップ付き（遠目でちらつかない）なので、そのまま束縛する
            var result = RecolorPipeline.Run(new PipelineInput
            {
                sourceAsset = unit.source,
                baseTexture = unit.baseTexture,
                workingSize = plan.size,
                jobs = jobs,
                // グラデーションの位置の基準はそのテクスチャに最初に効くコンポーネントの GameObject（対象ルート）
                root = plan.root,
                renderers = renderers,
                colorAdjust = colorAdjust,
                triangleFilter = triangleFilter,
            });
            if (result != null && plan.divisor > 1)
            {
                var small = RecolorPipeline.Downscale(result, plan.divisor, unit.source);
                RecolorPipeline.DestroyWorkTexture(result);
                result = small;
            }
            return result;
        }

        /// <summary>
        /// ハイライトが有効で、その編集（連結ならどれかのメンバー）が texture に効く（plan に入っている）なら、result にハイライトを掛けた新しい RT を返す（呼び出し側の所有）。
        /// マスクは PrepareJob で取る（結果 RT を描いたときに準備済みならキャッシュに当たる。結果 RT がキャッシュに当たって
        /// マスクが追い出されていた場合はここで作り直す）。対象外・マスクが作れない・GPU が使えなければ null
        /// </summary>
        private static RenderTexture CreateHighlighted(
            HighlightState highlight,
            Texture2D texture,
            TexturePlan plan,
            IReadOnlyList<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users,
            RenderTexture result,
            IReadOnlyList<Renderer> renderers,
            TriangleFilter triangleFilter)
        {
            if (!highlight.enabled || highlight.editIds == null || result == null) return null;

            // ハイライトする編集（連結ならメンバー）のうち、このテクスチャに効く最初のもの
            RecolorEdit edit = null;
            foreach (var candidate in plan.edits)
            {
                if (!highlight.Contains(candidate.id)) continue;
                edit = candidate;
                break;
            }
            if (edit == null || (edit.seedRenderer == null && RecolorPipeline.NeedsSeedRenderer(edit))) return null;

            var job = RecolorPipeline.PrepareJob(edit, texture, plan.size, users, context: MaskContext.For(plan.root, renderers));
            if (job?.mask == null) return null;

            // グラデーションの「箱の中だけ」が ON なら、箱の外は色が変わらないので縞も箱の中だけにする（ユーザー要望 2026-10-03）。
            // 判定は縞を描くシェーダーの中で、色変えと同じ式で行う
            SelectionHighlight.BoxClip? clip = null;
            // 毛先からのグラデーションは箱で切らないので、縞は選択範囲全体に出す（毛先からの範囲で切る縞は作っていない）
            if (edit.gradientEnabled && edit.gradientInsideOnly && edit.gradientShape == GradientShape.Box && plan.root != null && renderers != null)
            {
                var positions = PositionMap.GetOrBuild(
                    plan.root, renderers, texture, result.width, result.height, RecolorPipeline.FillIterations(new[] { job }), triangleFilter);
                if (positions != null)
                {
                    clip = new SelectionHighlight.BoxClip
                    {
                        positionMap = positions,
                        rootToBox = Matrix4x4.TRS(edit.gradientBoxPosition, Quaternion.Normalize(edit.gradientBoxRotation), Vector3.one).inverse,
                        boxHeight = edit.gradientBoxSize.y,
                    };
                }
            }
            return SelectionHighlight.CreateHighlighted(result, job.mask, clip);
        }

        // ── 抽出（テスト用に ComputeContext を使わない静的関数に分けてある）──

        /// <summary>candidates のうち、メインテクスチャが textures のどれかであるスロットを持つ Renderer（順序は保つ）</summary>
        internal static List<Renderer> CollectRenderers(IEnumerable<Renderer> candidates, HashSet<Texture2D> textures)
        {
            var result = new List<Renderer>();
            if (candidates == null || textures == null || textures.Count == 0) return result;
            foreach (var renderer in candidates)
            {
                if (renderer == null) continue;
                var materials = renderer.sharedMaterials;
                if (materials == null) continue;
                foreach (var material in materials)
                {
                    if (!MaterialTextureResolver.TryGetMainTexture(material, out var info)) continue;
                    if (!textures.Contains(info.texture)) continue;
                    result.Add(renderer);
                    break;
                }
            }
            return result;
        }

        /// <summary>
        /// texture をメインに持つ全スロットの (メッシュ, サブメッシュ, Tiling, Offset)。重複は 1 つにまとめる。
        /// Tiling が (0,0) のときは (1,1) として扱う（MaterialTextureResolver.ToTextureCoord と同じ）。
        /// メッシュの無い Renderer・メッシュのサブメッシュ数を超えるスロットは含めない
        /// </summary>
        internal static List<(Mesh, int, Vector2, Vector2)> CollectUsers(IEnumerable<Renderer> renderers, Texture2D texture)
        {
            var result = new List<(Mesh, int, Vector2, Vector2)>();
            if (renderers == null || texture == null) return result;
            var seen = new HashSet<(Mesh, int, Vector2, Vector2)>();
            foreach (var renderer in renderers)
            {
                if (renderer == null) continue;
                var mesh = RendererMeshAccess.GetSharedMesh(renderer);
                if (mesh == null) continue;
                var materials = renderer.sharedMaterials;
                if (materials == null) continue;

                // 余った枠（最後のサブメッシュの重ね描き）も見る。[_FakeShadow, 髪] の順だと髪は余った枠にある
                for (int i = 0; i < materials.Length; i++)
                {
                    int submesh = MaterialTextureResolver.SubmeshOfSlot(i, mesh.subMeshCount);
                    if (submesh < 0) break;
                    if (!MaterialTextureResolver.TryGetMainTexture(materials[i], out var info)) continue;
                    if (info.texture != texture) continue;
                    var scale = info.scale == Vector2.zero ? Vector2.one : info.scale;
                    var user = (mesh, submesh, scale, info.offset);
                    if (seen.Add(user)) result.Add(user);
                }
            }
            return result;
        }

        // ── ハッシュ ──

        /// <summary>
        /// プレビューに影響するコンポーネントの状態のハッシュ（順序依存）。編集の出力に関わる全フィールドと
        /// previewResolution・previewEnabled を含む（表示専用の name・seedColor は含めない）。
        /// 重ね貼りで表示する編集（DecalOverlayMaterial.UseOverlay）は「形」だけ畳む: パイプラインが素通しし、ハイライトも範囲だけなので、
        /// 色の設定はこのフィルタの結果を変えない。畳むと色のスライダー 1 目盛りごとにこのフィルタと下流の重ね貼りのマテリアルが作り直される
        /// （ユーザー要望 2026-10-06。重ね貼りの色の変更は DecalOverlayPreview が画像の色だけ掛け直す）
        /// </summary>
        internal static int ComputeEditsHash(ClickRecolor component)
        {
            if (component == null) return 0;
            unchecked
            {
                int h = 17;
                h = h * 31 + (int)component.previewResolution;
                h = h * 31 + (component.previewEnabled ? 1 : 0);
                // 除外リストは「箱の中」のマスク（位置を描く Renderer）を変えるので含める（ユーザー要望 2026-09-29）
                if (component.excludedRenderers != null)
                {
                    h = h * 31 + component.excludedRenderers.Count;
                    foreach (var renderer in component.excludedRenderers) h = h * 31 + (renderer != null ? renderer.GetInstanceID() : 0);
                }
                // 色調補正を焼き込むテクスチャ（切り替えたら作り直す）
                if (component.bakeColorAdjustTextures != null)
                {
                    h = h * 31 + component.bakeColorAdjustTextures.Count;
                    foreach (var texture in component.bakeColorAdjustTextures) h = h * 31 + (texture != null ? texture.GetInstanceID() : 0);
                }
                // プリセットの編集の見た目（枠の色・有効）は運び役に写るので、運び役の分もここで畳む。
                // 運び役は呼ぶたびに値を付け直す物なので、オブジェクトの同一性には頼らず数・テクスチャ・EditHash.All で畳む
                h = h * 31 + (component.presetEdits != null ? component.presetEdits.Count : 0);
                foreach (var carrier in PresetCarriers.CarriersOf(component))
                {
                    h = EditHash.All(h, carrier);
                    h = h * 31 + carrier.sourceTexture.GetInstanceID();
                }
                var edits = component.edits;
                if (edits == null) return h;
                h = h * 31 + edits.Count;
                foreach (var edit in edits)
                {
                    // 重ね貼りの画像の置き方（箱の位置・ドラッグ状態）もこのフィルタの結果を変えない（つかむ・離すたびに作り直さない。2026-10-06 計測）
                    h = Decal.DecalOverlayMaterial.UseOverlay(component, edit) ? EditHash.Shape(h, edit) : EditHash.All(h, edit);
                }
                return h;
            }
        }

        /// <summary>
        /// 1 テクスチャの結果を決めるもののハッシュ: そのテクスチャに効く編集（適用順）と利用者の組
        /// （メッシュ・サブメッシュ・Tiling/Offset。はみ出し防止の被覆と種の Tiling/Offset が変わるため）。
        /// 編集は目標色を決めた（hasTarget）もの、または画像入り（HasDecal）のものだけ含める。色未設定で画像も無い編集はパイプラインが素通しするので結果 RT を変えない
        /// （ハイライト中の色未設定の編集のしきい値をドラッグしても結果 RT を作り直さない。ハイライトのマスクは MaskCache が別の鍵で持つ）。
        /// groupMembers（全テクスチャの、連結の統計を共有する編集。CollectGroupStatsMembers）を渡すと、
        /// 統計を共有する編集ごとに、同じ連結の他のメンバーの中身と対象テクスチャの中身も含める
        /// （連結の統計は他のメンバーの選択範囲にも依存するため）。
        /// overlayEdits（重ね貼りで貼る編集）は含めない: パイプラインが素通しして結果 RT を変えない（ハイライト中に画像の箱を動かしても作り直さない）
        /// </summary>
        internal static int ComputeTextureHash(
            List<RecolorEdit> edits, List<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users,
            IReadOnlyList<RecolorEdit> groupMembers = null, ICollection<RecolorEdit> overlayEdits = null)
        {
            unchecked
            {
                int h = 17;
                foreach (var edit in edits)
                {
                    if (edit == null || (!edit.hasTarget && !edit.HasDecal)) continue;
                    if (overlayEdits != null && overlayEdits.Contains(edit)) continue;
                    h = EditHash.All(h, edit);
                    // お手本の控えは EditHash に入れていない（プレビューが書き換えるため）ので、結果を決めるものとしてここで畳む
                    if (edit.matchEnabled) h = h * 31 + (edit.matchProfileData != null ? edit.matchProfileData.GetHashCode() : 0);
                    if (groupMembers == null || !RecolorPipeline.SharesGroupStats(edit)) continue;
                    foreach (var member in groupMembers)
                    {
                        if (member == null || member == edit || member.groupId != edit.groupId) continue;
                        h = EditHash.All(h, member);
                        h = h * 31 + (member.sourceTexture != null ? member.sourceTexture.imageContentsHash.GetHashCode() : 0);
                    }
                }
                foreach (var (mesh, submesh, uvScale, uvOffset) in users)
                {
                    h = h * 31 + (mesh != null ? mesh.GetInstanceID() : 0);
                    h = h * 31 + UvChartDetector.Fingerprint(mesh);
                    h = h * 31 + submesh;
                    h = h * 31 + uvScale.GetHashCode();
                    h = h * 31 + uvOffset.GetHashCode();
                }
                return h;
            }
        }

        /// <summary>マテリアルの Observe 用: 重ね貼りにするか（シェーダー）と対象テクスチャ（メイン）を決める値</summary>
        internal static (Shader, Texture2D) ShaderAndMainTexture(Material material) =>
            (material.shader, MaterialTextureResolver.TryGetMainTexture(material, out var info) ? info.texture : null);

        /// <summary>sharedMaterials の Observe 用比較（配列は毎回新規インスタンスが返るので要素で比べる）</summary>
        internal static bool SameMaterialArray(Material[] a, Material[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        // ── 警告 ──

        /// <summary>
        /// 読み取り不可（Read/Write 無効）のメッシュは全チャート被覆に塗れない（CoverageMask の skippedUnreadable と同じ数え方）。
        /// その分だけはみ出し防止が効かなくなるので、テクスチャごとに 1 回だけ知らせる（同じテクスチャの編集の数だけ並べない）
        /// </summary>
        private static void WarnUnreadableUsers(
            Texture2D texture, List<(Mesh mesh, int submesh, Vector2 uvScale, Vector2 uvOffset)> users)
        {
            if (texture == null) return;
            int unreadable = 0;
            foreach (var user in users)
            {
                if (user.mesh != null && !user.mesh.isReadable) unreadable++;
            }
            if (unreadable == 0) return;
            WarnOnceByKey($"texture:{texture.GetInstanceID()}:unreadable",
                $"テクスチャ「{texture.name}」を使うメッシュのうち{unreadable}個はRead/Writeが無効なため、" +
                "はみ出し防止の計算に入っていません（隣のパーツに色がはみ出すことがあります）。メッシュのインポート設定でRead/Writeを有効にしてください");
        }

        private static void WarnOnce(RecolorEdit edit, string kind, string message) =>
            WarnOnceByKey($"{edit.id}:{kind}", message);

        private static void WarnOnceByKey(string key, string message)
        {
            if (!s_warned.Add(key)) return;
            Debug.LogWarning($"{LogPrefix} {message}");
        }

        // ── キャッシュの消去 ──

        [InitializeOnLoadMethod]
        private static void RegisterCacheClear()
        {
            AssemblyReloadEvents.beforeAssemblyReload += () => ClearCaches(destroyInUse: true);
            EditorSceneManager.sceneClosing += (scene, removingScene) => ClearCaches(destroyInUse: false);
            EditorSceneManager.sceneOpened += (scene, mode) => ClearCaches(destroyInUse: false);
        }

        /// <summary>
        /// プレビュー・マスク・画像の層・島マスク・被覆・位置マップ・チャート表のキャッシュを全部消す。
        /// destroyInUse = false のとき、表示中のノードが使っている結果 RT はキャッシュから外すだけにして、ノードの破棄で解放する
        /// （他のシーンのアバターのプレビューが消えないように）
        /// </summary>
        internal static void ClearCaches(bool destroyInUse)
        {
            PreviewTextureCache.Clear(destroyInUse);
            MaskCache.ClearCache();
            DecalLayerCache.ClearCache();
            IslandMaskCache.ClearCache();
            CoverageMask.ClearCache();
            PositionMap.ClearCache();
            TipMap.ClearCache();
            UvChartDetector.ClearCache();
            UvTwinDetector.ClearCache();
            Split.SplitNeed.ClearCache();
            Split.SplitSelection.ClearPartTables();
            SceneTool.SharedPartHint.Clear();
            Split.SplitMeshCache.Clear(destroyInUse);
            s_warned.Clear();
            DecalOverlayPreview.ClearWarnings();
        }

        // ── ノード ──

        /// <summary>
        /// 元の Renderer → いま差し替えを出しているノード。作り直しでは新しいノードが先にできるので、作ったノードで上書きし、
        /// 破棄では自分が載っている所だけ外す
        /// </summary>
        private static readonly Dictionary<Renderer, Node> s_displayed = new Dictionary<Renderer, Node>();

        /// <summary>
        /// プレビューが original の面に貼っている結果 RT（縞を掛ける前・Tocolo の編集を全部重ねたもの）と、その元テクスチャ。
        /// 面は元のメッシュのサブメッシュ submesh の三角形 triangle（サブメッシュの中の番号）と、元のマテリアル枠 slot で指す。
        /// プレビューが無い・その枠を差し替えていなければ false
        /// </summary>
        internal static bool TryGetDisplayedTexture(Renderer original, int slot, int submesh, int triangle, out RenderTexture texture, out Texture2D source)
        {
            texture = null;
            source = null;
            if (original == null || !s_displayed.TryGetValue(original, out var node)) return false;
            return node.TryGetTexture(original, slot, submesh, triangle, out texture, out source);
        }

        internal sealed class Node : IRenderFilterNode, IDisposable
        {
            private readonly Dictionary<Renderer, Material[]> _overrides;
            /// <summary>借りているマテリアルの複製（PreviewMaterialCache。新旧のノードで共有する）</summary>
            private readonly List<PreviewMaterialCache.Lease> _leases;
            private readonly List<PreviewTextureCache.Entry> _entries;
            /// <summary>ハイライトを掛けた RT（このノードの所有）</summary>
            private readonly List<RenderTexture> _owned;
            /// <summary>「このパーツだけ」で分けたメッシュ（SplitMeshCache。新旧のノードで共有する）</summary>
            private readonly Dictionary<Renderer, Split.SplitMeshCache.Entry> _meshes;
            /// <summary>Renderer ごと・差し替えたマテリアル枠ごとの、縞の無い結果 RT と元テクスチャ（差し替えていない枠は plain が null）</summary>
            private readonly Dictionary<Renderer, (RenderTexture plain, Texture2D source)[]> _slotTextures =
                new Dictionary<Renderer, (RenderTexture, Texture2D)[]>();
            private bool _disposed;

            public RenderAspects WhatChanged => _meshes.Count > 0 ? RenderAspects.Material | RenderAspects.Mesh : RenderAspects.Material;

            public Node(
                Dictionary<Renderer, Material[]> overrides,
                List<PreviewMaterialCache.Lease> leases,
                List<PreviewTextureCache.Entry> entries,
                List<RenderTexture> owned,
                Dictionary<Renderer, Split.SplitMeshCache.Entry> meshes,
                Dictionary<RenderTexture, (RenderTexture plain, Texture2D source)> plainOf)
            {
                _overrides = overrides;
                _leases = leases;
                _entries = entries;
                _owned = owned;
                _meshes = meshes;

                // 複製のマテリアルは新旧のノードで共有され、差してある RT は一番新しいノードのものに替わる。
                // マテリアルから RT を読まず、このノードが借りたときの RT（Lease.rt）で引く
                var rtOfClone = new Dictionary<Material, RenderTexture>();
                foreach (var lease in leases)
                {
                    if (lease?.Material != null && !rtOfClone.ContainsKey(lease.Material)) rtOfClone.Add(lease.Material, lease.rt);
                }
                foreach (var pair in overrides)
                {
                    var slots = new (RenderTexture, Texture2D)[pair.Value.Length];
                    for (int i = 0; i < slots.Length; i++)
                    {
                        var material = pair.Value[i];
                        if (material == null || !rtOfClone.TryGetValue(material, out var rt) || rt == null) continue;
                        slots[i] = plainOf.TryGetValue(rt, out var plain) ? plain : (rt, null);
                    }
                    _slotTextures[pair.Key] = slots;
                    s_displayed[pair.Key] = this;
                }
            }

            /// <summary>
            /// original の面（元のメッシュのサブメッシュ submesh・その中の三角形 triangle、元のマテリアル枠 slot）に貼った縞の無い結果 RT。
            /// 「このパーツだけ」で移した三角形は、移した先（末尾に足した枠）のものを返す。差し替えていない枠なら false
            /// </summary>
            public bool TryGetTexture(Renderer original, int slot, int submesh, int triangle, out RenderTexture texture, out Texture2D source)
            {
                texture = null;
                source = null;
                if (_disposed || original == null || !_slotTextures.TryGetValue(original, out var slots)) return false;
                if (_meshes.TryGetValue(original, out var split) && split?.moves != null)
                {
                    // MeshSplitter は同じ三角形を最初の移し先にだけ入れる
                    for (int i = 0; i < split.moves.Count; i++)
                    {
                        var move = split.moves[i];
                        if (move.submesh != submesh || move.triangles == null || !Contains(move.triangles, triangle)) continue;
                        slot = split.firstAppended + i;
                        break;
                    }
                }
                if (slot < 0 || slot >= slots.Length || slots[slot].plain == null) return false;
                (texture, source) = slots[slot];
                return true;
            }

            private static bool Contains(IReadOnlyList<int> list, int value)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] == value) return true;
                }
                return false;
            }

            public void OnFrame(Renderer original, Renderer proxy)
            {
                if (_disposed || original == null || proxy == null) return;
                if (_meshes.TryGetValue(original, out var split) && split.mesh != null
                    && RendererMeshAccess.GetSharedMesh(proxy) != split.mesh)
                {
                    RendererMeshAccess.SetSharedMesh(proxy, split.mesh);
                }
                if (_overrides.TryGetValue(original, out var materials)) proxy.sharedMaterials = materials;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                foreach (var original in _slotTextures.Keys)
                {
                    if (s_displayed.TryGetValue(original, out var node) && node == this) s_displayed.Remove(original);
                }
                _slotTextures.Clear();
                foreach (var lease in _leases) PreviewMaterialCache.Release(lease);
                _leases.Clear();
                foreach (var entry in _entries) PreviewTextureCache.Release(entry);
                _entries.Clear();
                foreach (var rt in _owned) RecolorPipeline.DestroyWorkTexture(rt);
                _owned.Clear();
                foreach (var mesh in _meshes.Values) Split.SplitMeshCache.Release(mesh);
                _meshes.Clear();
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

    /// <summary>
    /// プレビューの結果 RT のキャッシュ（参照カウント付き）。鍵は
    /// (テクスチャ, そのテクスチャに効く編集と利用者のハッシュ, 作業解像度, テクスチャの中身のハッシュ)。
    /// 参照が 0 になった RT はその場で破棄する（ノードの作り直しの間は新旧で共有される）。
    /// 各 Entry は元テクスチャのハンドル（SourceTexture）も持ち、RT と同時に手放す。
    /// これで表示中のノードがある間はデコード結果が残り、編集の変更で RT を作り直すたびに元画像を読み直さない
    /// </summary>
    internal static class PreviewTextureCache
    {
        internal readonly struct Key : IEquatable<Key>
        {
            private readonly int _textureId;
            private readonly int _editsHash;
            private readonly int _size;
            private readonly Hash128 _contentsHash;

            internal Key(Texture2D texture, int editsHash, int size)
            {
                _textureId = texture != null ? texture.GetInstanceID() : 0;
                _editsHash = editsHash;
                _size = size;
                _contentsHash = texture != null ? texture.imageContentsHash : default;
            }

            public bool Equals(Key other) =>
                _textureId == other._textureId
                && _editsHash == other._editsHash
                && _size == other._size
                && _contentsHash.Equals(other._contentsHash);

            public override bool Equals(object obj) => obj is Key other && Equals(other);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = _textureId;
                    h = h * 397 ^ _editsHash;
                    h = h * 397 ^ _size;
                    h = h * 397 ^ _contentsHash.GetHashCode();
                    return h;
                }
            }
        }

        internal sealed class Entry
        {
            public Key key;
            public RenderTexture texture;
            /// <summary>元テクスチャのハンドル（Entry が所有。Entry の破棄で Dispose）。無ければ null</summary>
            public SourceTexture source;
            public int refCount;
        }

        private static readonly Dictionary<Key, Entry> s_entries = new Dictionary<Key, Entry>();

        /// <summary>キャッシュ中の件数（テスト用）</summary>
        internal static int Count => s_entries.Count;

        /// <summary>鍵が一致し RT が生きていれば参照を 1 つ増やして返す。無ければ null</summary>
        internal static Entry TryAcquire(in Key key)
        {
            if (!s_entries.TryGetValue(key, out var entry)) return null;
            if (entry.texture == null || !entry.texture.IsCreated())
            {
                // 描画デバイスのリセット等で中身を失った RT は外して作り直させる（持っているノードは破棄時に Release する）
                s_entries.Remove(key);
                return null;
            }
            entry.refCount++;
            return entry;
        }

        /// <summary>RT と元テクスチャのハンドル（null 可）の所有権を受け取って登録し、参照 1 で返す</summary>
        internal static Entry Add(in Key key, RenderTexture texture, SourceTexture source = null)
        {
            // 同じ鍵が残っていれば外すだけ（持っているノードの破棄で解放される）
            s_entries.Remove(key);
            var entry = new Entry { key = key, texture = texture, source = source, refCount = 1 };
            s_entries.Add(key, entry);
            return entry;
        }

        /// <summary>参照を 1 つ減らし、0 になったら RT を破棄する</summary>
        internal static void Release(Entry entry)
        {
            if (entry == null) return;
            entry.refCount--;
            if (entry.refCount > 0) return;

            if (s_entries.TryGetValue(entry.key, out var current) && ReferenceEquals(current, entry))
            {
                s_entries.Remove(entry.key);
            }
            DestroyEntry(entry);
        }

        /// <summary>RT を破棄し、元テクスチャのハンドルを手放す</summary>
        private static void DestroyEntry(Entry entry)
        {
            RecolorPipeline.DestroyWorkTexture(entry.texture);
            entry.texture = null;
            entry.source?.Dispose();
            entry.source = null;
        }

        /// <summary>
        /// キャッシュを空にする。destroyInUse = true なら参照中の RT も破棄する（ドメインリロード前）。
        /// false なら参照中の RT は外すだけで、持っているノードの Release で破棄される
        /// </summary>
        internal static void Clear(bool destroyInUse)
        {
            if (destroyInUse)
            {
                foreach (var entry in s_entries.Values) DestroyEntry(entry);
            }
            s_entries.Clear();
        }
    }
}
