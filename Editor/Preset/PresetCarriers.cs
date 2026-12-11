using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.Preset
{
    /// <summary>
    /// プリセットの編集を、テクスチャごとの保存しない RecolorEdit（運び役）に見せかけて、普通の編集と同じ「テクスチャごとの編集の並び」に載せる。
    /// 運び役は component.edits に入っていない。id で編集を引き直す・連結を探す処理には渡さないこと（並びを作る所とパイプラインだけ）
    /// </summary>
    internal static class PresetCarriers
    {
        // 同じ組に同じオブジェクトを返すため。重複の判定（警告を 1 回だけ出す等）を編集のオブジェクトで行う所があり、
        // 呼ぶたびに作り直すと同じ編集が別物に見える。プリセットの編集が消えたら一緒に消えるよう弱い参照で持つ
        private static readonly ConditionalWeakTable<RecolorPresetEdit, Dictionary<int, RecolorEdit>> s_carriers =
            new ConditionalWeakTable<RecolorPresetEdit, Dictionary<int, RecolorEdit>>();

        /// <summary>
        /// component のプリセットの編集の運び役（プリセット×テクスチャごとに 1 つ。同じ組には同じオブジェクトを返す）。
        /// id = preset.id + "@" + テクスチャの InstanceID。enabled・name・目標色（枠 0 の色）は呼ぶたびに今の値に合わせる。
        /// 消えたテクスチャ・同じプリセットで重複したテクスチャは飛ばす
        /// </summary>
        internal static IReadOnlyList<RecolorEdit> CarriersOf(ClickRecolor component)
        {
            var result = new List<RecolorEdit>();
            if (component == null || component.presetEdits == null) return result;
            var seen = new HashSet<int>();
            foreach (var preset in component.presetEdits)
            {
                if (preset?.textures == null) continue;
                var byTexture = s_carriers.GetValue(preset, _ => new Dictionary<int, RecolorEdit>());
                seen.Clear();
                foreach (var texture in preset.textures)
                {
                    if (texture == null) continue;
                    int textureId = texture.GetInstanceID();
                    if (!seen.Add(textureId)) continue;
                    if (!byTexture.TryGetValue(textureId, out var carrier))
                    {
                        carrier = new RecolorEdit();
                        byTexture.Add(textureId, carrier);
                    }
                    Refresh(carrier, preset, texture, textureId);
                    result.Add(carrier);
                }
            }
            return result;
        }

        private static void Refresh(RecolorEdit carrier, RecolorPresetEdit preset, Texture2D texture, int textureId)
        {
            carrier.id = preset.id + "@" + textureId;
            carrier.name = preset.name;
            carrier.enabled = preset.enabled;
            carrier.sourceTexture = texture;
            carrier.hasTarget = true;
            carrier.preset = preset;
            carrier.targetColor = preset.slotColors != null && preset.slotColors.Count > 0 ? preset.slotColors[0] : Color.white;
            // 位置マップの膨張の回数（RecolorPipeline.FillIterations）を、地図を広げた幅に合わせる
            carrier.padding = PresetLabels.Padding;
        }

        /// <summary>運び役を先、component.edits を後に並べたもの（プリセットを先に当て、普通の編集をその上に重ねる）</summary>
        internal static IEnumerable<RecolorEdit> EditsOf(ClickRecolor component)
        {
            if (component == null) yield break;
            foreach (var carrier in CarriersOf(component)) yield return carrier;
            if (component.edits == null) yield break;
            foreach (var edit in component.edits) yield return edit;
        }

        /// <summary>
        /// 枠 slot の色の設定を持つ保存しない編集（targetColor = preset.slotColors[slot]、色の設定のほかの値は既定値）。
        /// 運び役でない・色の無い枠なら null
        /// </summary>
        internal static RecolorEdit SlotEdit(RecolorEdit carrier, int slot)
        {
            var preset = carrier?.preset;
            if (preset?.slotColors == null || slot < 0 || slot >= preset.slotColors.Count) return null;
            return new RecolorEdit
            {
                id = carrier.id,
                name = carrier.name,
                enabled = carrier.enabled,
                sourceTexture = carrier.sourceTexture,
                preset = preset,
                targetColor = preset.slotColors[slot],
                hasTarget = true,
            };
        }

        /// <summary>適用先の Renderer（targets とその子から excludedRenderers を除く。無効な物も含む。重複なし・見つけた順）</summary>
        internal static List<Renderer> RangeRenderers(RecolorPresetEdit preset)
        {
            var result = new List<Renderer>();
            if (preset?.targets == null) return result;
            var seen = new HashSet<Renderer>();
            foreach (var target in preset.targets)
            {
                if (target == null) continue;
                foreach (var renderer in target.GetComponentsInChildren<Renderer>(true))
                {
                    if (preset.excludedRenderers != null && preset.excludedRenderers.Contains(renderer)) continue;
                    if (seen.Add(renderer)) result.Add(renderer);
                }
            }
            return result;
        }

        /// <summary>色を変える所を決めるもの（targets・excludedRenderers・seeds・seedSlots・測り方・referenceLightness）の畳み込み。色は入れない（色だけ変えたときに地図を作り直さない）</summary>
        internal static int ShapeHash(int h, RecolorPresetEdit preset)
        {
            unchecked
            {
                if (preset == null) return h * 31 + 1;
                if (preset.targets != null)
                {
                    h = h * 31 + preset.targets.Count;
                    foreach (var target in preset.targets) h = h * 31 + (target != null ? target.GetInstanceID() : 0);
                }
                if (preset.excludedRenderers != null)
                {
                    h = h * 31 + preset.excludedRenderers.Count;
                    foreach (var renderer in preset.excludedRenderers) h = h * 31 + (renderer != null ? renderer.GetInstanceID() : 0);
                }
                if (preset.seeds != null)
                {
                    h = h * 31 + preset.seeds.Count;
                    foreach (var seed in preset.seeds) h = h * 31 + seed.GetHashCode();
                }
                if (preset.seedSlots != null)
                {
                    h = h * 31 + preset.seedSlots.Count;
                    foreach (var slot in preset.seedSlots) h = h * 31 + slot;
                }
                // 島の上書きは場所（地図）だけを鍵に入れる。色は描くたびに決めるので、AllHash の枠の色に従う
                if (preset.islandJoins != null)
                {
                    h = h * 31 + preset.islandJoins.Count;
                    foreach (var join in preset.islandJoins)
                    {
                        h = h * 31 + (join.renderer != null ? join.renderer.GetInstanceID() : 0);
                        h = h * 31 + join.submesh;
                        h = h * 31 + join.triangle;
                    }
                }
                h = h * 31 + preset.lightnessWeight.GetHashCode();
                h = h * 31 + preset.chromaWeight.GetHashCode();
                h = h * 31 + preset.maxDistance.GetHashCode();
                h = h * 31 + preset.referenceLightness.GetHashCode();
                return h;
            }
        }

        /// <summary>見た目を決めるもの全部（ShapeHash＋enabled＋境目のぼかし＋当てたあとの調整＋slotColors）</summary>
        internal static int AllHash(int h, RecolorPresetEdit preset)
        {
            unchecked
            {
                h = ShapeHash(h, preset);
                if (preset == null) return h;
                h = h * 31 + (preset.enabled ? 1 : 0);
                h = h * 31 + preset.boundaryBlur.GetHashCode();
                h = h * 31 + preset.strength.GetHashCode();
                h = h * 31 + preset.brightness.GetHashCode();
                h = h * 31 + preset.saturation.GetHashCode();
                h = h * 31 + preset.gamma.GetHashCode();
                h = h * 31 + preset.shadowDepth.GetHashCode();
                h = h * 31 + preset.smudgeSuppression.GetHashCode();
                if (preset.slotColors != null)
                {
                    h = h * 31 + preset.slotColors.Count;
                    foreach (var color in preset.slotColors) h = h * 31 + color.GetHashCode();
                }
                return h;
            }
        }
    }
}
