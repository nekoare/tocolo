using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Split
{
    /// <summary>
    /// 「このパーツだけ」の編集の三角形を、三角形ごとの「含まれる編集の組」でグループに分けた計画。
    /// 同じ組の三角形は 1 つのテクスチャ（分けない編集＋組の編集を一覧の順に掛けたもの）を共有する。
    /// 編集ごとに 1 グループにしないのは、2 つの編集の範囲が一部だけ重なったとき、重なった三角形に両方の色を掛けるため
    /// </summary>
    internal sealed class SplitPlan
    {
        internal sealed class Group
        {
            /// <summary>組の鍵（元テクスチャの InstanceID と、組の編集の id を一覧の順に並べたもの）</summary>
            public string key;
            public Texture2D texture;
            /// <summary>組の編集（一覧の順）</summary>
            public readonly List<RecolorEdit> edits = new List<RecolorEdit>();

            /// <summary>組のテクスチャを元の何分の 1 の大きさで作るか。編集ごとに違えば一番大きい（画質の高い）方に合わせる</summary>
            public int TextureDivisor
            {
                get
                {
                    int divisor = int.MaxValue;
                    foreach (var edit in edits)
                    {
                        if (edit != null) divisor = System.Math.Min(divisor, System.Math.Max(1, (int)edit.separateTextureScale));
                    }
                    return divisor == int.MaxValue ? 1 : divisor;
                }
            }

            /// <summary>元の作業解像度 size から、組のテクスチャの作業解像度（下限 MinTextureSize）</summary>
            public int ScaledSize(int size) => System.Math.Max(System.Math.Min(size, MinTextureSize), size / TextureDivisor);
        }

        /// <summary>分けたパーツのテクスチャを縮めるときの下限（これより小さい元テクスチャは縮めない）</summary>
        internal const int MinTextureSize = 64;

        /// <summary>グループ（最初に現れた順）</summary>
        public readonly List<Group> groups = new List<Group>();

        /// <summary>(Renderer, サブメッシュ) → グループ → 移す三角形（サブメッシュ内ローカル番号、昇順）</summary>
        public readonly Dictionary<(Renderer renderer, int submesh), Dictionary<Group, List<int>>> triangles =
            new Dictionary<(Renderer, int), Dictionary<Group, List<int>>>();

        /// <summary>
        /// 分ける編集（Build に渡したもの）。「このパーツだけ」が ON でも分けなくていい編集（SplitNeed）は入らず、分けない編集と同じく元のテクスチャに掛ける
        /// </summary>
        public readonly HashSet<RecolorEdit> separating = new HashSet<RecolorEdit>();

        public bool IsEmpty => groups.Count == 0;

        /// <summary>edit を分けるか（分けない編集・分けなくていいと判定した編集は false）</summary>
        internal bool Separates(RecolorEdit edit) => edit != null && separating.Contains(edit);

        /// <summary>
        /// separated は分ける編集と、その編集で移す三角形（SplitSelection.Collect）を一覧の順に並べたもの。
        /// 分けなくていい編集（SplitNeed.IsNeeded が false）は呼び出し側で外しておく
        /// </summary>
        internal static SplitPlan Build(
            IReadOnlyList<(RecolorEdit edit, Dictionary<(Renderer renderer, int submesh), HashSet<int>> triangles)> separated)
        {
            var plan = new SplitPlan();
            if (separated == null) return plan;

            // (Renderer, サブメッシュ) → 三角形 → その三角形を含む編集（一覧の順）
            var editsOf = new Dictionary<(Renderer, int), SortedDictionary<int, List<RecolorEdit>>>();
            foreach (var (edit, sets) in separated)
            {
                if (edit == null || sets == null) continue;
                plan.separating.Add(edit);
                foreach (var pair in sets)
                {
                    if (!editsOf.TryGetValue(pair.Key, out var byTriangle))
                    {
                        byTriangle = new SortedDictionary<int, List<RecolorEdit>>();
                        editsOf.Add(pair.Key, byTriangle);
                    }
                    foreach (int t in pair.Value)
                    {
                        if (!byTriangle.TryGetValue(t, out var list))
                        {
                            list = new List<RecolorEdit>();
                            byTriangle.Add(t, list);
                        }
                        list.Add(edit);
                    }
                }
            }

            var groupOfKey = new Dictionary<string, Group>();
            foreach (var slot in editsOf)
            {
                var byGroup = new Dictionary<Group, List<int>>();
                foreach (var pair in slot.Value)
                {
                    var group = GroupFor(plan, groupOfKey, pair.Value);
                    if (!byGroup.TryGetValue(group, out var list))
                    {
                        list = new List<int>();
                        byGroup.Add(group, list);
                    }
                    list.Add(pair.Key);
                }
                plan.triangles.Add(slot.Key, byGroup);
            }
            return plan;
        }

        private static Group GroupFor(SplitPlan plan, Dictionary<string, Group> groupOfKey, List<RecolorEdit> edits)
        {
            var texture = edits[0].sourceTexture;
            var builder = new StringBuilder();
            builder.Append(texture != null ? texture.GetInstanceID() : 0);
            foreach (var edit in edits) builder.Append('|').Append(edit.id);
            string key = builder.ToString();
            if (groupOfKey.TryGetValue(key, out var group)) return group;

            group = new Group { key = key, texture = texture };
            group.edits.AddRange(edits);
            groupOfKey.Add(key, group);
            plan.groups.Add(group);
            return group;
        }

        /// <summary>
        /// group のテクスチャに掛ける編集を、group と同じテクスチャの編集（ordered、一覧の順）から選ぶ: 分けない編集と、組の編集
        /// </summary>
        internal List<RecolorEdit> EditsForGroup(IReadOnlyList<RecolorEdit> ordered, Group group)
        {
            var result = new List<RecolorEdit>();
            foreach (var edit in ordered)
            {
                if (edit == null) continue;
                if (!Separates(edit) || group.edits.Contains(edit)) result.Add(edit);
            }
            return result;
        }

        /// <summary>group のテクスチャの位置マップ・毛先マップに描く三角形（group に移す三角形だけ）。移す三角形が無ければ null</summary>
        internal Pipeline.TriangleFilter FilterFor(Group group)
        {
            var result = new Dictionary<(Renderer, int), HashSet<int>>();
            foreach (var pair in triangles)
            {
                if (pair.Value.TryGetValue(group, out var list)) result[pair.Key] = new HashSet<int>(list);
            }
            return Pipeline.TriangleFilter.Only(result);
        }

        /// <summary>元のテクスチャ texture の位置マップ・毛先マップに描く三角形（texture のどのグループにも移さない三角形）。移す三角形が無ければ null</summary>
        internal Pipeline.TriangleFilter FilterExcludingGroupsOf(Texture2D texture)
        {
            var result = new Dictionary<(Renderer, int), HashSet<int>>();
            foreach (var pair in triangles)
            {
                foreach (var byGroup in pair.Value)
                {
                    if (byGroup.Key.texture != texture) continue;
                    if (!result.TryGetValue(pair.Key, out var set))
                    {
                        set = new HashSet<int>();
                        result.Add(pair.Key, set);
                    }
                    set.UnionWith(byGroup.Value);
                }
            }
            return Pipeline.TriangleFilter.Except(result);
        }

        /// <summary>元のテクスチャ（分けていない三角形が使う方）に掛ける編集: 分けない編集だけ（分けなくていいと判定した編集も含む）</summary>
        internal List<RecolorEdit> EditsForOriginal(IReadOnlyList<RecolorEdit> ordered)
        {
            var result = new List<RecolorEdit>();
            foreach (var edit in ordered)
            {
                if (edit != null && !Separates(edit)) result.Add(edit);
            }
            return result;
        }
    }
}
