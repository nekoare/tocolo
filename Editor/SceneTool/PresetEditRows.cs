using System;
using UnityEditor;
using UnityEngine;

namespace Nekoare.ClickRecolor.Editor.SceneTool
{
    /// <summary>
    /// プリセットの編集への書き込み（一覧のチェック・外す、パネルの当てたあとの調整）。どれも取り消しできる。
    /// 編集は id で引き直す: 取り消しで presetEdits の List ごと入れ替わるので、描いたときの参照に書くと古い編集に書く
    /// </summary>
    internal static class PresetEditRows
    {
        /// <summary>有効を切り替える。書き換えたら true</summary>
        internal static bool SetEnabled(ClickRecolor component, string presetId, bool enabled)
        {
            int index = IndexOf(component, presetId);
            if (index < 0 || component.presetEdits[index].enabled == enabled) return false;
            Undo.RecordObject(component, "Tocolo: 配色の編集の有効を切り替え");
            component.presetEdits[index].enabled = enabled;
            EditorUtility.SetDirty(component);
            return true;
        }

        /// <summary>一覧から外す。外したら true</summary>
        internal static bool Remove(ClickRecolor component, string presetId)
        {
            int index = IndexOf(component, presetId);
            if (index < 0) return false;
            Undo.RecordObject(component, "Tocolo: 配色の編集を外す");
            component.presetEdits.RemoveAt(index);
            EditorUtility.SetDirty(component);
            return true;
        }

        /// <summary>id のプリセットの編集（無ければ null）</summary>
        internal static RecolorPresetEdit Find(ClickRecolor component, string presetId)
        {
            int index = IndexOf(component, presetId);
            return index < 0 ? null : component.presetEdits[index];
        }

        /// <summary>当てたあとの調整（パネルのスライダー）を範囲に収めて書く。書き換えたら true</summary>
        internal static bool SetAdjust(ClickRecolor component, string presetId, PresetAdjust adjust)
        {
            var preset = Find(component, presetId);
            if (preset == null) return false;
            adjust = adjust.Clamped();
            if (PresetAdjust.Of(preset).Equals(adjust)) return false;
            Undo.RecordObject(component, "Tocolo: 配色の調整");
            adjust.WriteTo(preset);
            EditorUtility.SetDirty(component);
            return true;
        }

        private static int IndexOf(ClickRecolor component, string presetId)
        {
            if (component == null || component.presetEdits == null || presetId == null) return -1;
            return component.presetEdits.FindIndex(p => p != null && p.id == presetId);
        }
    }

    /// <summary>プリセットの編集の、当てたあとの調整 5 つ（RecolorPresetEdit の同名の欄）</summary>
    internal struct PresetAdjust : IEquatable<PresetAdjust>
    {
        public float strength;
        public float brightness;
        public float saturation;
        public float gamma;
        public float shadowDepth;
        public float smudgeSuppression;

        /// <summary>初期値（RecolorPresetEdit の欄の初期値をそのまま使う）</summary>
        internal static PresetAdjust Default => s_default;

        // パネルが描くたびに引くので、編集を 1 つ作って読むのは最初の 1 回だけにする
        private static readonly PresetAdjust s_default = Of(new RecolorPresetEdit());

        internal bool IsDefault => Equals(Default);

        internal static PresetAdjust Of(RecolorPresetEdit preset) => new PresetAdjust
        {
            strength = preset.strength,
            brightness = preset.brightness,
            saturation = preset.saturation,
            gamma = preset.gamma,
            shadowDepth = preset.shadowDepth,
            smudgeSuppression = preset.smudgeSuppression,
        };

        internal void WriteTo(RecolorPresetEdit preset)
        {
            preset.strength = strength;
            preset.brightness = brightness;
            preset.saturation = saturation;
            preset.gamma = gamma;
            preset.shadowDepth = shadowDepth;
            preset.smudgeSuppression = smudgeSuppression;
        }

        /// <summary>RecolorPresetEdit の [Range] と同じ範囲に収める</summary>
        internal PresetAdjust Clamped() => new PresetAdjust
        {
            strength = Mathf.Clamp01(strength),
            brightness = Mathf.Clamp(brightness, -RecolorPresetEdit.MaxBrightness, RecolorPresetEdit.MaxBrightness),
            saturation = Mathf.Clamp(saturation, 0f, RecolorPresetEdit.MaxSaturation),
            gamma = Mathf.Clamp(gamma, RecolorPresetEdit.MinGamma, RecolorPresetEdit.MaxGamma),
            shadowDepth = Mathf.Clamp(shadowDepth, 0f, RecolorPresetEdit.MaxShadowDepth),
            smudgeSuppression = Mathf.Clamp01(smudgeSuppression),
        };

        public bool Equals(PresetAdjust other) =>
            strength == other.strength && brightness == other.brightness && saturation == other.saturation
            && gamma == other.gamma && shadowDepth == other.shadowDepth && smudgeSuppression == other.smudgeSuppression;

        public override bool Equals(object obj) => obj is PresetAdjust other && Equals(other);

        public override int GetHashCode() => (strength, brightness, saturation, gamma, shadowDepth, smudgeSuppression).GetHashCode();

        public override string ToString() => $"({strength}, {brightness}, {saturation}, {gamma}, {shadowDepth}, {smudgeSuppression})";
    }
}
