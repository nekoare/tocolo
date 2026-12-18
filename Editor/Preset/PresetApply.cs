using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.NDMF;
using Nekoare.ClickRecolor.Editor.Picking;
using Nekoare.ClickRecolor.Editor.Pipeline;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Preset
{
    /// <summary>
    /// 適用先（Renderer かその親）にプリセットを当てる: 適用先の色を種に分け、種を枠に入れ、枠にプリセットの色を割り当てたプリセットの編集を作る
    /// </summary>
    internal static class PresetApply
    {
        /// <summary>色を読む作業 RT の長辺。いちばん大きいテクスチャをこの大きさにし、ほかも同じ倍率で縮める</summary>
        internal const int ReadbackMaxSize = 512;
        /// <summary>種を探す画素の数の上限。FindSeeds は画素数×種の数だけ回るので、超えたら等間隔に間引く</summary>
        internal const int MaxPixels = 1 << 17;

        /// <summary>
        /// targets（Renderer かその親）にプリセットを当てる。同じ適用先のプリセットの編集があれば書き換える。
        /// 無ければ、replaceId のプリセットの編集（色バーで適用先を変える前に当てた物）を新しい適用先に差し替え、それも無ければ足す。
        /// 差し替えずに足すと、前の適用先の編集が残り、重なった所に色が 2 回かかるため。
        /// ただし新しい適用先が replaceId の適用先と 1 つも重ならなければ（親子も見る）差し替えずに足す。
        /// ほかのプリセットの編集にも当てたメッシュがあれば、そちらではそのメッシュを外す（全部外れた編集は消す）。
        /// rotate なら、同じプリセット（setId と色が同じ）を続けて当てたとき色の当てはめを 1 つずつずらす（［色を入れ替える］）。
        /// rotate でなければずらさずに当てる（窓でプリセットを選んだとき。選び直すと最初の当てはめ方に戻る）。
        /// keepRotation があれば rotate に関係なくそのずれを保つ（メッシュを外す・戻すときの当て直し）。boundaryBlur は境目をぼかす幅。取り消し 1 回で戻る。
        /// 適用先にメインテクスチャを持つ Renderer が無い・色が読めない・プリセットの色が無いときは null（何も変えない）
        /// </summary>
        internal static RecolorPresetEdit Apply(ClickRecolor component, IReadOnlyList<GameObject> targets,
            IReadOnlyList<Color> colors, string setId, float mergeDistance, float boundaryBlur = RecolorPresetEdit.DefaultBoundaryBlur,
            bool rotate = true, string replaceId = null, int? keepRotation = null)
        {
            if (component == null || colors == null || colors.Count == 0) return null;
            var range = DistinctTargets(targets);
            if (range.Count == 0) return null;
            var sameRange = FindSameRange(component, range);
            // 前の編集と 1 つも重ならない適用先は、付け替えではなく別の物に当てたいことが多い。差し替えると前の物の色が黙って戻る
            var previous = FindById(component, replaceId);
            var existing = sameRange ?? (previous != null && Overlaps(previous.targets, range) ? previous : null);
            if (!TryReadRange(component, range, existing, out var off, out var excluded, out var pixels, out var readTextures)) return null;

            // 地図を作る側（PresetLabel.compute）は編集に覚えた測り方で画素を振り分ける。種を選んだ値と同じ物を覚えないと範囲がずれる
            float lightnessWeight = RecolorPresetEdit.DefaultLightnessWeight;
            float chromaWeight = RecolorPresetEdit.DefaultChromaWeight;
            float maxDistance = RecolorPresetEdit.DefaultMaxDistance;
            var seeds = PresetSplit.FindSeeds(pixels, lightnessWeight, chromaWeight, RecolorPresetEdit.MaxSeeds);
            if (seeds.Count == 0) return null;
            var areas = PresetSplit.Areas(pixels, seeds, lightnessWeight, chromaWeight, maxDistance);
            // 書き換える編集の「同じ色にする」組は、作り直した種に付け直して使う
            var together = PresetJoins.Resolve(seeds, existing?.joins, lightnessWeight, chromaWeight, PresetSplit.NearDistance);
            var (seedSlots, match) = SplitIntoSlots(seeds, areas, colors, mergeDistance, together);
            List<Color> ColorsAt(int rot, IReadOnlyList<int> order) => SlotColors(match, colors, rot, order);

            // 適用先が変わったときはずらさない（前の適用先で数えたずれは、新しい適用先の枠には意味が無い）
            bool step = !keepRotation.HasValue && rotate && sameRange != null && sameRange.sourceSetId == setId
                && SameColors(sameRange.slotColors, ColorsAt(sameRange.rotation, sameRange.colorOrder));
            int rotation = keepRotation.HasValue ? ((keepRotation.Value % colors.Count) + colors.Count) % colors.Count
                : step ? (sameRange.rotation + 1) % colors.Count
                : 0;
            // 手で入れ替えた並びは、ずれと同じときだけ引き継ぐ（選び直すと、ずれと一緒に最初の当てはめ方へ戻る）
            // 適用先を外したときは existing でなく previous から取る: 外した後の適用先が別の配色の編集と同じだと、existing はそちらになる
            var orderFrom = keepRotation.HasValue ? previous : step ? sameRange : null;
            var colorOrder = IsOrder(orderFrom?.colorOrder, colors.Count) ? orderFrom.colorOrder.ToList() : new List<int>();
            var preset = existing;

            Undo.RecordObject(component, "Tocolo: 配色を当てる");
            if (preset == null)
            {
                preset = RecolorPresetEdit.CreateNew();
                if (component.presetEdits == null) component.presetEdits = new List<RecolorPresetEdit>();
                component.presetEdits.Add(preset);
            }
            preset.name = NameOf(range);
            preset.enabled = true;
            preset.targets = range;
            preset.excludedRenderers = excluded;
            preset.offRenderers = off;
            preset.textures = readTextures;
            preset.seeds = seeds;
            preset.seedSlots = seedSlots.ToList();
            preset.slotColors = ColorsAt(rotation, colorOrder);
            preset.lightnessWeight = lightnessWeight;
            preset.chromaWeight = chromaWeight;
            preset.maxDistance = maxDistance;
            preset.referenceLightness = PresetSplit.ReferenceLightness(pixels);
            preset.sourceSetId = setId;
            preset.rotation = rotation;
            preset.seedAreas = areas.ToList();
            preset.sourceColors = colors.ToList();
            preset.colorOrder = colorOrder;
            preset.mergeDistance = mergeDistance;
            preset.boundaryBlur = ClampBoundaryBlur(boundaryBlur);
            YieldOverlaps(component, preset);
            EditorUtility.SetDirty(component);
            return preset;
        }

        /// <summary>
        /// 適用先の衣装の色の明るさ（Oklab L）を広い順に。同じ適用先のプリセットの編集があればその種を使い（テクスチャを読まない）、
        /// 無ければ当てるときと同じ読み方で求める。編集は足さない・変えない。適用先が空・色が読めなければ null
        /// </summary>
        internal static List<float> CostumeLightness(ClickRecolor component, IReadOnlyList<GameObject> targets)
        {
            if (component == null) return null;
            var range = DistinctTargets(targets);
            if (range.Count == 0) return null;
            var existing = FindSameRange(component, range);
            if (existing?.seeds != null && existing.seeds.Count > 0 && existing.seedAreas != null && existing.seedAreas.Count == existing.seeds.Count)
                return ByArea(existing.seeds, existing.seedAreas);

            if (!TryReadRange(component, range, existing, out _, out _, out var pixels, out _)) return null;
            var seeds = PresetSplit.FindSeeds(pixels, RecolorPresetEdit.DefaultLightnessWeight, RecolorPresetEdit.DefaultChromaWeight, RecolorPresetEdit.MaxSeeds);
            if (seeds.Count == 0) return null;
            var areas = PresetSplit.Areas(pixels, seeds, RecolorPresetEdit.DefaultLightnessWeight, RecolorPresetEdit.DefaultChromaWeight, RecolorPresetEdit.DefaultMaxDistance);
            return ByArea(seeds, areas);
        }

        private static List<float> ByArea(IReadOnlyList<Vector3> seeds, IReadOnlyList<float> areas) =>
            Enumerable.Range(0, seeds.Count).OrderByDescending(i => areas[i]).Select(i => seeds[i].x).ToList();

        /// <summary>
        /// 適用先の色を読む。除外リストの物と、existing で手で外したメッシュ（新しい適用先にある物だけ）は読まない。
        /// 新しく適用先に入ったメッシュのうち、今 Scene で見えていない物は外したメッシュにする（読める物が残らないときは外さない）。
        /// メインテクスチャを持つ物が無い・読めなければ false
        /// </summary>
        private static bool TryReadRange(ClickRecolor component, List<GameObject> range, RecolorPresetEdit existing,
            out List<Renderer> off, out List<Renderer> excluded, out List<Vector3> pixels, out List<Texture2D> readTextures)
        {
            var all = PresetCarriers.RangeRenderers(new RecolorPresetEdit { targets = range });
            // 書き換える編集で手で外したメッシュは、新しい適用先にあれば外したままにする
            var offList = existing?.offRenderers == null ? new List<Renderer>() : all.Where(existing.offRenderers.Contains).ToList();
            var renderers = Readable(component, range, all, offList);
            // 見え方は入ったときだけ見る。当て直すたびに見ると、表示を切り替えただけで配色の当たり方が変わり、手で入れたチェックも外れる
            var before = existing == null ? new HashSet<Renderer>()
                : new HashSet<Renderer>(PresetCarriers.RangeRenderers(new RecolorPresetEdit { targets = existing.targets }));
            var visible = PresetVisibility.CurrentFilter();
            var unseen = renderers.Where(r => !before.Contains(r) && !visible(r)).ToList();
            if (unseen.Count > 0)
            {
                var withoutUnseen = offList.Concat(unseen).ToList();
                var remaining = Readable(component, range, all, withoutUnseen);
                // 全部非表示の衣装を入れたときなどに何も当たらないと、壊れたように見える
                if (MainTextures(remaining).Count > 0)
                {
                    offList = withoutUnseen;
                    renderers = remaining;
                }
            }
            off = offList;
            excluded = all.Where(r => component.IsExcluded(r) || offList.Contains(r)).ToList();
            var textures = MainTextures(renderers);
            pixels = null;
            readTextures = null;
            return textures.Count > 0 && TryReadPixels(renderers, textures, out pixels, out readTextures);
        }

        /// <summary>range の Renderer から、除外リストの物と off を除いた物（色を読む物）</summary>
        private static List<Renderer> Readable(ClickRecolor component, List<GameObject> range, List<Renderer> all, List<Renderer> off) =>
            PresetCarriers.RangeRenderers(new RecolorPresetEdit
            {
                targets = range,
                excludedRenderers = all.Where(r => component.IsExcluded(r) || off.Contains(r)).ToList(),
            });

        /// <summary>
        /// 色バーの［適用先］の一覧で物を外したあと、presetId のプリセットの編集を外したあとの range に合わせる。
        /// 残りに当てられる物があれば、当てはめのずれ・調整・同じ色にする組を保ったまま当て直す。
        /// 空になった・残りが除外リストの物だけになったときは、その編集を消して色を元に戻す（足すとすぐ当たるのに、外しても色が残ると反映されていないように見える）。
        /// 取り消し 1 回で戻る。編集が無い・配色を覚えていない・色が読めないときは何も変えず false
        /// </summary>
        internal static bool SetRange(ClickRecolor component, string presetId, IReadOnlyList<GameObject> range)
        {
            var preset = component == null ? null : FindById(component, presetId);
            if (preset == null) return false;
            if (!CanApply(component, range))
            {
                Undo.RecordObject(component, "Tocolo: 配色の編集を外す");
                component.presetEdits.Remove(preset);
                EditorUtility.SetDirty(component);
                return true;
            }
            if (preset.sourceColors == null || preset.sourceColors.Count == 0) return false;
            return Apply(component, range, preset.sourceColors, preset.sourceSetId, preset.mergeDistance, preset.boundaryBlur,
                rotate: false, replaceId: preset.id, keepRotation: preset.rotation) != null;
        }

        /// <summary>renderer をパネルの［適用先］で外していなければ true</summary>
        internal static bool IsRendererOn(RecolorPresetEdit preset, Renderer renderer) =>
            preset?.offRenderers == null || !preset.offRenderers.Contains(renderer);

        /// <summary>
        /// 適用先の renderer を外す・戻す。外すときは種と枠をそのまま使い、外したメッシュに色を掛けないだけにする。
        /// 戻すときは色を読み直して種と枠を作り直す（当てはめのずれ・調整・同じ色にする組はそのまま）。
        /// 取り消し 1 回で戻る。外すと色を読めるメッシュが無くなる・配色を覚えていない編集なら何もせず false
        /// </summary>
        internal static bool SetRendererOn(ClickRecolor component, RecolorPresetEdit preset, Renderer renderer, bool on)
        {
            if (component == null || preset == null || renderer == null || IsRendererOn(preset, renderer) == on) return false;
            if (preset.sourceColors == null || preset.sourceColors.Count == 0) return false;
            var previous = preset.offRenderers == null ? new List<Renderer>() : new List<Renderer>(preset.offRenderers);
            var next = new List<Renderer>(previous);
            if (on) next.Remove(renderer);
            else next.Add(renderer);

            if (!on) return TurnOff(component, preset, renderer);
            Undo.RecordObject(component, "Tocolo: メッシュを戻す");
            preset.offRenderers = next;
            var applied = Apply(component, preset.targets, preset.sourceColors, preset.sourceSetId, preset.mergeDistance, preset.boundaryBlur,
                rotate: false, replaceId: preset.id, keepRotation: preset.rotation);
            if (applied != null) return true;
            preset.offRenderers = previous;
            return false;
        }

        // 読み直して種を作り直すと、外したメッシュの色が抜けた分だけほかの色のまとまり方と枠の色まで変わり、
        // 残したメッシュの見た目が動いてしまう。外すだけなら今の種で足りる（外した所の色の種は使われないだけ）
        private static bool TurnOff(ClickRecolor component, RecolorPresetEdit preset, Renderer renderer)
        {
            if (TexturesWithout(preset, new[] { renderer }, out _).Count == 0) return false;
            Undo.RecordObject(component, "Tocolo: メッシュを外す");
            MarkOff(preset, new[] { renderer });
            EditorUtility.SetDirty(component);
            return true;
        }

        /// <summary>preset から renderers も外したときに色を掛けるテクスチャ。excluded は外したあとの除く物の一覧</summary>
        private static List<Texture2D> TexturesWithout(RecolorPresetEdit preset, IEnumerable<Renderer> renderers, out List<Renderer> excluded)
        {
            excluded = preset.excludedRenderers == null ? new List<Renderer>() : new List<Renderer>(preset.excludedRenderers);
            foreach (var renderer in renderers)
                if (!excluded.Contains(renderer)) excluded.Add(renderer);
            return MainTextures(PresetCarriers.RangeRenderers(new RecolorPresetEdit { targets = preset.targets, excludedRenderers = excluded }));
        }

        /// <summary>preset の renderers をパネルの［適用先］で外した状態にする（種と枠はそのまま。Undo の記録は呼ぶ側）</summary>
        private static void MarkOff(RecolorPresetEdit preset, IReadOnlyCollection<Renderer> renderers)
        {
            var remainingTextures = TexturesWithout(preset, renderers, out var excluded);
            var off = preset.offRenderers == null ? new List<Renderer>() : new List<Renderer>(preset.offRenderers);
            foreach (var renderer in renderers)
                if (!off.Contains(renderer)) off.Add(renderer);
            preset.offRenderers = off;
            preset.excludedRenderers = excluded;
            // 外したメッシュにしか無いテクスチャも運ぶと、色を掛ける所の無いテクスチャを作り直すだけになる
            preset.textures = preset.textures == null ? remainingTextures : preset.textures.Where(remainingTextures.Contains).ToList();
        }

        // 両方の配色に残すと、後の配色の変え方（元の絵の色から作った物）が前の配色の結果に掛かって、どちらの配色の色にもならない。
        // 描くときに後の配色の範囲を前から引く作りにしないのは、何が起きたかがメッシュの一覧に出ず、ON に戻して直すこともできないため
        private static void YieldOverlaps(ClickRecolor component, RecolorPresetEdit winner)
        {
            var taken = new HashSet<Renderer>(PresetCarriers.RangeRenderers(winner));
            if (taken.Count == 0 || component.presetEdits == null) return;
            for (int i = component.presetEdits.Count - 1; i >= 0; i--)
            {
                var other = component.presetEdits[i];
                if (other == null || other == winner) continue;
                var lost = PresetCarriers.RangeRenderers(other).Where(taken.Contains).ToList();
                if (lost.Count == 0) continue;
                if (TexturesWithout(other, lost, out _).Count == 0) component.presetEdits.RemoveAt(i);
                else MarkOff(other, lost);
            }
        }

        /// <summary>当てたあとに「色の境目をぼかす」の値を変える（枠と色はそのまま）。編集が無ければ false</summary>
        internal static bool SetBoundaryBlur(ClickRecolor component, RecolorPresetEdit preset, float boundaryBlur)
        {
            if (component == null || preset == null) return false;
            Undo.RecordObject(component, "Tocolo: 色の境目をぼかす");
            preset.boundaryBlur = ClampBoundaryBlur(boundaryBlur);
            EditorUtility.SetDirty(component);
            return true;
        }

        /// <summary>0〜上限に収める。数でない値（壊れた保存値）は初期値にする</summary>
        internal static float ClampBoundaryBlur(float boundaryBlur) =>
            float.IsNaN(boundaryBlur) ? RecolorPresetEdit.DefaultBoundaryBlur : Mathf.Clamp(boundaryBlur, 0f, RecolorPresetEdit.MaxBoundaryBlur);

        /// <summary>
        /// 当てたあとに「近い色をまとめる」の値を変えて、覚えた種から枠と枠の色を決め直す（テクスチャは読み直さない）。
        /// 色の当てはめのずれ（rotation）はそのまま使う。広さや配色を覚えていない編集は何もせず false
        /// </summary>
        internal static bool Regroup(ClickRecolor component, RecolorPresetEdit preset, float mergeDistance)
        {
            if (component == null || preset?.seeds == null || preset.seeds.Count == 0) return false;
            if (preset.seedAreas == null || preset.seedAreas.Count != preset.seeds.Count) return false;
            if (preset.sourceColors == null || preset.sourceColors.Count == 0) return false;

            var (seedSlots, match) = SplitIntoSlots(preset.seeds, preset.seedAreas, preset.sourceColors, mergeDistance, PresetJoins.Resolve(preset));
            Undo.RecordObject(component, "Tocolo: 近い色をまとめる");
            preset.seedSlots = seedSlots.ToList();
            preset.slotColors = SlotColors(match, preset.sourceColors, preset.rotation, preset.colorOrder);
            preset.mergeDistance = mergeDistance;
            EditorUtility.SetDirty(component);
            return true;
        }

        /// <summary>
        /// preset の色が、colors（setId の配色）を当てた物で、色見本の 2 色を入れ替えられるか。
        /// 当てたあとで配色の色が直されていると、バーの見本と編集の色が違うので入れ替えられない
        /// </summary>
        internal static bool CanSwapColors(RecolorPresetEdit preset, IReadOnlyList<Color> colors, string setId) =>
            preset?.sourceColors != null && colors != null && colors.Count > 1 && preset.sourceSetId == setId && SameShown(preset.sourceColors, colors)
            && preset.seeds != null && preset.seeds.Count > 0 && preset.seedSlots != null && preset.seedSlots.Count == preset.seeds.Count
            && preset.seedAreas != null && preset.seedAreas.Count == preset.seeds.Count;

        // SequenceEqual にしないのは、シーンに保存して読み直した色は末尾の桁が変わることがあり、開き直しただけで別の色と見なされるため
        private static bool SameShown(IReadOnlyList<Color> a, IReadOnlyList<Color> b) =>
            a.Count == b.Count && Enumerable.Range(0, a.Count).All(i => a[i] == b[i]);

        /// <summary>
        /// 色見本の並び（ShownOrder）の a 番目と b 番目の色だけを入れ替える。ほかの色の当たる場所と枠の分け方は変えない。
        /// どこにも当たっていない色とも入れ替えられる。取り消し 1 回で戻る。入れ替えられなければ何もせず false
        /// </summary>
        internal static bool SwapColors(ClickRecolor component, RecolorPresetEdit preset, int a, int b)
        {
            if (component == null || !CanSwapColors(preset, preset?.sourceColors, preset?.sourceSetId)) return false;
            int count = preset.sourceColors.Count;
            if (a == b || a < 0 || b < 0 || a >= count || b >= count) return false;

            var order = IsOrder(preset.colorOrder, count) ? preset.colorOrder.ToList() : Enumerable.Range(0, count).ToList();
            int rotation = ((preset.rotation % count) + count) % count;
            int from = (a + rotation) % count, to = (b + rotation) % count;
            (order[from], order[to]) = (order[to], order[from]);

            var match = PresetSplit.MatchColorsByLightness(preset.seeds, preset.seedAreas, preset.seedSlots, preset.sourceColors);
            Undo.RecordObject(component, "Tocolo: 2色を入れ替える");
            preset.colorOrder = order;
            preset.slotColors = SlotColors(match, preset.sourceColors, rotation, order);
            EditorUtility.SetDirty(component);
            return true;
        }

        /// <summary>
        /// パネルの［適用先］の一覧に並べるメッシュ: 適用先にあるメッシュのうち、当てたときに除外リストに入っていなかった物（チェックを外した物も含む）。
        /// 今の除外リストではなく当てたときの控え（excludedRenderers からチェックを外した物を除いた分）で決める。
        /// 色の掛かり方は控えの方で決まるので、今の除外リストで決めると、色の付いたメッシュが一覧から消えたり、掛かっていないメッシュに
        /// チェックが付いて数えられたりする
        /// </summary>
        internal static List<Renderer> ListedRenderers(RecolorPresetEdit preset)
        {
            if (preset == null) return new List<Renderer>();
            var all = PresetCarriers.RangeRenderers(new RecolorPresetEdit { targets = preset.targets });
            if (preset.excludedRenderers == null) return all;
            return all.Where(r => !preset.excludedRenderers.Contains(r) || !IsRendererOn(preset, r)).ToList();
        }

        /// <summary>
        /// パネルに並べるプリセットの色。バーと同じ並び（プリセットの色の順を当てはめ方のずれだけ回す）にする:
        /// 枠の順（広い順）で並べると、同じプリセットでもバーと並びが違って見える。
        /// プリセットの色を覚えていない編集は枠の色
        /// </summary>
        internal static List<Color> ShownColors(RecolorPresetEdit preset)
        {
            if (preset == null) return new List<Color>();
            if (preset.sourceColors == null || preset.sourceColors.Count == 0)
                return preset.slotColors == null ? new List<Color>() : preset.slotColors.ToList();
            return ShownOrder(preset.sourceColors, preset, preset.sourceSetId);
        }

        /// <summary>
        /// 色バーに並べるプリセットの色の順。適用先の編集がこのプリセットで当てはめ方をずらしていれば、同じ数だけ回す
        /// （k 番目の見本は、プリセットの k 番目の色が当たるはずだった所に今当たっている色）。それ以外は colors のまま
        /// </summary>
        internal static List<Color> ShownOrder(IReadOnlyList<Color> colors, RecolorPresetEdit preset, string setId)
        {
            var shown = colors.ToList();
            if (preset == null || preset.sourceSetId != setId || shown.Count == 0) return shown;
            int rotation = ((preset.rotation % shown.Count) + shown.Count) % shown.Count;
            for (int k = 0; k < shown.Count; k++) shown[k] = ColorAt(colors, k + rotation, preset.colorOrder);
            return shown;
        }

        /// <summary>targets と同じ適用先のプリセットの編集（無ければ null）</summary>
        internal static RecolorPresetEdit FindForRange(ClickRecolor component, IReadOnlyList<GameObject> targets)
        {
            var range = DistinctTargets(targets);
            return component == null || range.Count == 0 ? null : FindSameRange(component, range);
        }

        private static (int[] seedSlots, int[] match) SplitIntoSlots(IReadOnlyList<Vector3> seeds, IReadOnlyList<float> areas,
            IReadOnlyList<Color> colors, float mergeDistance, IReadOnlyList<(int from, int to)> together)
        {
            var seedSlots = PresetSplit.AssignSlots(seeds, areas, Mathf.Min(colors.Count, RecolorPresetEdit.MaxSlots), mergeDistance, together);
            return (seedSlots, PresetSplit.MatchColorsByLightness(seeds, areas, seedSlots, colors));
        }

        private static List<Color> SlotColors(int[] match, IReadOnlyList<Color> colors, int rotation, IReadOnlyList<int> order)
            => match.Select(c => ColorAt(colors, c + rotation, order)).ToList();

        private static Color ColorAt(IReadOnlyList<Color> colors, int index, IReadOnlyList<int> order)
        {
            int i = index % colors.Count;
            return colors[IsOrder(order, colors.Count) ? order[i] : i];
        }

        /// <summary>order が 0〜count-1 の並べ替えか。入れ替えていない編集（空）や、色の数が変わった配色・壊れた保存値では false</summary>
        private static bool IsOrder(IReadOnlyList<int> order, int count)
            => order != null && order.Count == count && order.OrderBy(i => i).SequenceEqual(Enumerable.Range(0, count));

        /// <summary>
        /// targets が今すぐ当てられるか（適用先に、component の除外リストに無い、メッシュとメインテクスチャのある Renderer がある）。
        /// 除外リストを見るのは、当てるとき（TryReadRange）に除外リストの物を読まないため。見ないと押せるのに当たらない
        /// </summary>
        internal static bool CanApply(ClickRecolor component, IReadOnlyList<GameObject> targets)
        {
            var range = DistinctTargets(targets);
            if (range.Count == 0) return false;
            var renderers = PresetCarriers.RangeRenderers(new RecolorPresetEdit { targets = range });
            if (component != null) renderers = renderers.Where(r => !component.IsExcluded(r)).ToList();
            return MainTextures(renderers).Count > 0;
        }

        private static List<GameObject> DistinctTargets(IReadOnlyList<GameObject> targets)
        {
            var result = new List<GameObject>();
            if (targets == null) return result;
            foreach (var target in targets)
            {
                if (target != null && !result.Contains(target)) result.Add(target);
            }
            return result;
        }

        /// <summary>適用先の Renderer がメインに使うテクスチャ（見つけた順・重複なし）。テクスチャを貼ったスロットにサブメッシュがある物だけ</summary>
        internal static List<Texture2D> MainTextures(IEnumerable<Renderer> renderers)
        {
            var result = new List<Texture2D>();
            foreach (var renderer in renderers)
            {
                if (renderer == null) continue;
                var mesh = RendererMeshAccess.GetSharedMesh(renderer);
                if (mesh == null) continue;
                var materials = renderer.sharedMaterials;
                if (materials == null) continue;
                for (int i = 0; i < materials.Length; i++)
                {
                    if (MaterialTextureResolver.SubmeshOfSlot(i, mesh.subMeshCount) < 0) break;
                    if (!MaterialTextureResolver.TryGetMainTexture(materials[i], out var info) || info.texture == null) continue;
                    if (!result.Contains(info.texture)) result.Add(info.texture);
                }
            }
            return result;
        }

        /// <summary>
        /// 適用先が覆う所の画素の Oklab を全テクスチャ分 1 つの並びにする。画素の無かったテクスチャは readTextures に入れない。
        /// 1 つも読めなければ false
        /// </summary>
        private static bool TryReadPixels(
            List<Renderer> renderers, List<Texture2D> textures, out List<Vector3> pixels, out List<Texture2D> readTextures)
        {
            pixels = new List<Vector3>();
            readTextures = new List<Texture2D>();
            // テクスチャごとに長辺 ReadbackMaxSize へ縮めると、小さいテクスチャの色が大きいテクスチャの色と同じ重さで数えられ、
            // どの色が広いか（枠 0 になる色）が元の画素数の比とずれる。全部を同じ倍率で縮める
            int longest = textures.Max(t => Mathf.Max(t.width, t.height));
            float scale = Mathf.Min(1f, ReadbackMaxSize / (float)longest);
            foreach (var texture in textures)
            {
                var users = RecolorPreview.CollectUsers(renderers, texture);
                if (users.Count == 0) continue;
                int size = Mathf.Max(1, Mathf.RoundToInt(Mathf.Max(texture.width, texture.height) * scale));
                var read = RecolorPipeline.ReadCoveredOklab(texture, size, users);
                if (read == null || read.Count == 0) continue;
                pixels.AddRange(read);
                readTextures.Add(texture);
            }
            if (pixels.Count == 0) return false;
            pixels = Thin(pixels, MaxPixels);
            return true;
        }

        // テクスチャごとに上限を割り振ると広さの比が崩れるので、全部をつないだ並びから同じ間隔で拾う
        private static List<Vector3> Thin(List<Vector3> pixels, int max)
        {
            if (pixels.Count <= max) return pixels;
            int step = (pixels.Count + max - 1) / max;
            var result = new List<Vector3>(pixels.Count / step + 1);
            for (int i = 0; i < pixels.Count; i += step) result.Add(pixels[i]);
            return result;
        }

        private static RecolorPresetEdit FindById(ClickRecolor component, string id) =>
            string.IsNullOrEmpty(id) || component.presetEdits == null ? null : component.presetEdits.Find(p => p != null && p.id == id);

        /// <summary>2 つの適用先に、同じ物か、片方がもう片方の親になっている物の組があるか</summary>
        internal static bool Overlaps(List<GameObject> a, List<GameObject> b)
        {
            if (a == null || b == null) return false;
            foreach (var x in a)
            {
                if (x == null) continue;
                foreach (var y in b)
                {
                    if (y != null && (x.transform.IsChildOf(y.transform) || y.transform.IsChildOf(x.transform))) return true;
                }
            }
            return false;
        }

        /// <summary>targets が同じ組（並びは問わない）のプリセットの編集</summary>
        private static RecolorPresetEdit FindSameRange(ClickRecolor component, List<GameObject> range)
        {
            if (component.presetEdits == null) return null;
            var wanted = new HashSet<GameObject>(range);
            foreach (var preset in component.presetEdits)
            {
                if (preset?.targets == null) continue;
                if (wanted.SetEquals(preset.targets.Where(t => t != null))) return preset;
            }
            return null;
        }

        /// <summary>
        /// 編集の枠の色が、プリセットを今のずれで当てた色と同じか
        /// （同じ id のプリセットの色が書き換わっていたら、ずらさず当て直す）
        /// </summary>
        private static bool SameColors(List<Color> current, List<Color> expected)
            => current != null && current.Count > 0 && SameShown(current, expected);

        private static string NameOf(List<GameObject> range)
            => range.Count == 1 ? range[0].name : range[0].name + " +" + (range.Count - 1);
    }
}
