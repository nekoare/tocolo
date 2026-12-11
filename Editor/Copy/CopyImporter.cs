using System;
using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Pipeline;
using Nekoare.ClickRecolor.Editor.Preset;
using Nekoare.ClickRecolor.Editor.SceneTool;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Copy
{
    internal enum ImportMode
    {
        /// <summary>移す先の編集の後ろに足す</summary>
        Add,
        /// <summary>入った編集と同じテクスチャの、移す先の編集だけを置き換える（他のテクスチャの編集は残す）</summary>
        ReplaceSameTexture,
    }

    internal sealed class ImportResult
    {
        public readonly List<RecolorEdit> edits = new List<RecolorEdit>();
        public readonly List<RecolorPresetEdit> presets = new List<RecolorPresetEdit>();
        public readonly List<(string name, AnchorFailure reason)> failed = new List<(string name, AnchorFailure reason)>();
        /// <summary>足した種（Ctrl＋クリック）の一部を移せなかった編集の名前</summary>
        public readonly List<string> partial = new List<string>();
        /// <summary>「アバター全体」の連結を移す先で作り直した編集の名前（メンバーごとの設定は既定に戻ることがある）</summary>
        public readonly List<string> regrouped = new List<string>();
        /// <summary>画像を作れなかった編集の名前</summary>
        public readonly List<string> missingImages = new List<string>();
        /// <summary>コンポーネントを付けられなかった（Project の Prefab など）</summary>
        public bool noComponent;
    }

    /// <summary>コピーのファイルを移す先のアバターに読み込む</summary>
    internal static class CopyImporter
    {
        private sealed class Planned
        {
            public CopyEntry entry;
            public RecolorEdit edit;
        }

        internal static ImportResult Apply(GameObject targetRoot, CopyFile file, ImportMode mode)
        {
            var result = new ImportResult();
            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Tocolo: プロファイルを読み込む");

            var component = TargetResolver.GetOrAddComponent(targetRoot);
            if (component == null)
            {
                result.noComponent = true;
                return result;
            }
            if (component.edits == null) component.edits = new List<RecolorEdit>();

            var planned = Plan(file, targetRoot.transform, result);
            var plannedPresets = PlanPresets(file, targetRoot.transform, result);
            // 画像は資産を作るので RecordObject より前に（作った画像ファイルは Undo では消えない）
            foreach (var p in planned)
            {
                if (string.IsNullOrEmpty(p.entry.imageKey)) continue;
                var image = file.images.Find(i => i.key == p.entry.imageKey);
                p.edit.decalTexture = CopiedImageStore.GetOrCreate(image);
                if (p.edit.decalTexture == null) result.missingImages.Add(EditRowInfo.DisplayName(p.edit));
            }

            Undo.RecordObject(component, "Tocolo: プロファイルを読み込む");
            var existing = new List<RecolorEdit>(component.edits);
            if (component.presetEdits == null) component.presetEdits = new List<RecolorPresetEdit>();
            var existingPresets = new List<RecolorPresetEdit>(component.presetEdits);
            foreach (var preset in plannedPresets)
            {
                component.presetEdits.Add(preset);
                result.presets.Add(preset);
            }

            var islandGroups = new Dictionary<string, List<RecolorEdit>>();
            foreach (var p in planned)
            {
                component.edits.Add(p.edit);
                result.edits.Add(p.edit);
                if (!string.IsNullOrEmpty(p.entry.islandGroupKey))
                {
                    if (!islandGroups.TryGetValue(p.entry.islandGroupKey, out var list)) islandGroups[p.entry.islandGroupKey] = list = new List<RecolorEdit>();
                    list.Add(p.edit);
                }
            }
            foreach (var list in islandGroups.Values)
            {
                if (list.Count < 2) continue;
                string groupId = Guid.NewGuid().ToString("N");
                foreach (var e in list) e.groupId = groupId;
            }
            foreach (var p in planned)
            {
                if (!p.entry.wasGroupHead) continue;
                // 共有の種色は元のテクスチャの色なので捨て、移す先のテクスチャから取り直させる（色違いの衣装で範囲が外れる）
                p.edit.hasSeedOklab = false;
                p.edit.seedOklab = default;
                EditGroups.Link(component, p.edit);
                result.regrouped.Add(EditRowInfo.DisplayName(p.edit));
            }

            if (mode == ImportMode.ReplaceSameTexture)
            {
                var textures = new HashSet<Texture2D>();
                foreach (var p in planned) if (p.edit.sourceTexture != null) textures.Add(p.edit.sourceTexture);
                RemoveSameTexture(component, existing, textures);
                // プリセットの編集は適用先で比べる（テクスチャで比べると、同じ素体の別の服に当てたプリセットまで消える）
                foreach (var old in existingPresets)
                {
                    if (old != null && plannedPresets.Exists(p => PresetApply.Overlaps(p.targets, old.targets))) component.presetEdits.Remove(old);
                }
            }

            EditorUtility.SetDirty(component);
            Undo.CollapseUndoOperations(undoGroup);
            return result;
        }

        /// <summary>
        /// existing（読み込む前からあった編集）のうち、ファイルから入った編集（場所を持つもの）と同じテクスチャのものを消す。
        /// 全部は消さない: 素体や衣装が違うと移せない編集が出るので、関係ない編集まで消えると代わりが入らない。
        /// 「アバター全体」を作り直したメンバーのテクスチャは数えない（アバターの全テクスチャに付くので、数えると素体の編集まで消える）
        /// </summary>
        private static void RemoveSameTexture(ClickRecolor component, List<RecolorEdit> existing, HashSet<Texture2D> added)
        {
            foreach (var e in existing)
            {
                if (e == null || e.sourceTexture == null || !added.Contains(e.sourceTexture)) continue;
                if (EditGroups.IsGrouped(e)) EditGroups.RemoveMember(component, e);
                else component.edits.Remove(e);
            }
        }

        /// <summary>
        /// ファイルのプリセットの編集を、移す先の物に付け直して作る。適用先が 1 つも見つからない・適用先にテクスチャが無い物は result.failed に入れて作らない。
        /// 種と枠はそのまま使う（当て直すと、移す先のテクスチャで色の分け方や「同じ色にする」の組が変わることがある）
        /// </summary>
        private static List<RecolorPresetEdit> PlanPresets(CopyFile file, Transform targetRoot, ImportResult result)
        {
            var planned = new List<RecolorPresetEdit>();
            if (file.presets == null) return planned;
            foreach (var entry in file.presets)
            {
                if (entry == null || string.IsNullOrEmpty(entry.presetJson)) continue;
                RecolorPresetEdit preset;
                try
                {
                    preset = CopyFileIO.PresetFromJson(entry.presetJson);
                }
                catch (ArgumentException)
                {
                    continue;
                }
                foreach (var path in entry.targetPaths)
                {
                    var found = CopyAnchor.FindByPath(targetRoot, path);
                    if (found != null && !preset.targets.Contains(found)) preset.targets.Add(found);
                }
                if (preset.targets.Count == 0)
                {
                    result.failed.Add((preset.name, AnchorFailure.TargetNotFound));
                    continue;
                }
                preset.excludedRenderers = FindRenderers(targetRoot, entry.excludedPaths);
                preset.offRenderers = FindRenderers(targetRoot, entry.offPaths);
                preset.islandJoins = MoveIslandJoins(targetRoot, preset.islandJoins, entry.islandPaths);
                preset.textures = PresetApply.MainTextures(PresetCarriers.RangeRenderers(preset));
                if (preset.textures.Count == 0)
                {
                    result.failed.Add((preset.name, AnchorFailure.TextureNotFound));
                    continue;
                }
                planned.Add(preset);
            }
            return planned;
        }

        /// <summary>
        /// 島の上書きを、パスで移す先の Renderer に付け直す。見つからない（パスが無い・空・Renderer でない）上書きは捨てる:
        /// 残すと Renderer の無い上書きが一覧に「効いていない」と並ぶだけで、直す手がかりが無い
        /// </summary>
        private static List<RecolorPresetIslandJoin> MoveIslandJoins(Transform targetRoot, List<RecolorPresetIslandJoin> joins, List<string> paths)
        {
            var result = new List<RecolorPresetIslandJoin>();
            if (joins == null || paths == null) return result;
            for (int i = 0; i < joins.Count && i < paths.Count; i++)
            {
                if (string.IsNullOrEmpty(paths[i])) continue;
                var found = CopyAnchor.FindByPath(targetRoot, paths[i]);
                var renderer = found != null ? found.GetComponent<Renderer>() : null;
                if (renderer == null) continue;
                var join = joins[i];
                join.renderer = renderer;
                result.Add(join);
            }
            return result;
        }

        private static List<Renderer> FindRenderers(Transform targetRoot, List<string> paths)
        {
            var result = new List<Renderer>();
            if (paths == null) return result;
            foreach (var path in paths)
            {
                var found = CopyAnchor.FindByPath(targetRoot, path);
                var renderer = found != null ? found.GetComponent<Renderer>() : null;
                if (renderer != null && !result.Contains(renderer)) result.Add(renderer);
            }
            return result;
        }

        private static List<Planned> Plan(CopyFile file, Transform targetRoot, ImportResult result)
        {
            var planned = new List<Planned>();
            foreach (var entry in file.edits)
            {
                if (entry == null || string.IsNullOrEmpty(entry.editJson)) continue;
                RecolorEdit edit;
                try
                {
                    edit = CopyFileIO.EditFromJson(entry.editJson);
                }
                catch (ArgumentException)
                {
                    continue;
                }
                edit.groupId = null;

                var failure = CopyAnchor.Resolve(entry.seed, targetRoot, out var renderer, out var texture);
                if (failure != AnchorFailure.None)
                {
                    result.failed.Add((edit.name, failure));
                    continue;
                }
                edit.seedRenderer = renderer;
                edit.sourceTexture = texture;
                edit.seedSubmesh = entry.seed.submesh;
                edit.seedTriangle = entry.seed.triangle;
                edit.seedUv = entry.seed.uv;

                edit.extraSeeds = new List<RecolorSeed>();
                bool partial = false;
                foreach (var anchor in entry.extraSeeds)
                {
                    // 主の種と別のテクスチャに付いた種は使えない（その編集のテクスチャの外を指す）
                    if (CopyAnchor.Resolve(anchor, targetRoot, out var r, out var seedTexture) != AnchorFailure.None || seedTexture != texture)
                    {
                        partial = true;
                        continue;
                    }
                    edit.extraSeeds.Add(new RecolorSeed { renderer = r, submesh = anchor.submesh, triangle = anchor.triangle, uv = anchor.uv });
                }
                if (partial) result.partial.Add(EditRowInfo.DisplayName(edit));

                var basisRenderer = renderer;
                if (entry.basis != null && CopyAnchor.ResolveRenderer(entry.basis, targetRoot, out var b) == AnchorFailure.None) basisRenderer = b;
                var m = HairSpace.RootToBasis(targetRoot, HairSpace.BasisOf(basisRenderer));
                edit.gradientBoxPosition = entry.gradientBoxPosition;
                edit.gradientBoxRotation = entry.gradientBoxRotation;
                edit.gradientBoxSize = entry.gradientBoxSize;
                HairSpace.FromBasis(m, ref edit.gradientBoxPosition, ref edit.gradientBoxRotation, ref edit.gradientBoxSize);
                edit.boxPosition = entry.boxPosition;
                edit.boxRotation = entry.boxRotation;
                edit.boxSize = entry.boxSize;
                HairSpace.FromBasis(m, ref edit.boxPosition, ref edit.boxRotation, ref edit.boxSize);
                edit.decalBoxPosition = entry.decalBoxPosition;
                edit.decalBoxRotation = entry.decalBoxRotation;
                edit.decalBoxSize = entry.decalBoxSize;
                HairSpace.FromBasis(m, ref edit.decalBoxPosition, ref edit.decalBoxRotation, ref edit.decalBoxSize);
                edit.gradientTipTop = HairSpace.PointFromBasis(m, entry.gradientTipTop);
                edit.gradientTipRotation = TipReference.RotationToward(HairSpace.DirectionFromBasis(m, entry.gradientTipDirection));
                float scale = HairSpace.ScaleOf(m);
                if (scale > 1e-6f) edit.gradientTipLength = Mathf.Clamp(entry.gradientTipLength / scale, 0.005f, 0.5f);

                planned.Add(new Planned { entry = entry, edit = edit });
            }
            return planned;
        }
    }
}
