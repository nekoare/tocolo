using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// アバターの色がプリセットの色より多いときの、色の組分けのテスト
    /// </summary>
    public class ColorGroupingTests
    {
        private static Color C(string hex)
        {
            Assert.That(ColorUtility.TryParseHtmlString("#" + hex, out var color), Is.True, hex);
            return color;
        }

        private static bool[] Neutrals(params string[] hexes) => ColorGrouping.Neutrals(hexes.Select(C).ToList());

        /// <summary>広い順に並べた (名前, 16進, 広さ) を組に分け、組を「名前+名前」の形で返す</summary>
        private static string[] Group(int groupCount, params (string name, string hex, float area)[] colors) =>
            Group(groupCount, 0f, colors);

        private static string[] Group(int groupCount, float mergeDistance, params (string name, string hex, float area)[] colors)
        {
            var groups = ColorGrouping.Group(colors.Select(c => C(c.hex)).ToList(), colors.Select(c => c.area).ToList(), groupCount, mergeDistance, lightnessScale: 0f);
            return groups.Select(g => string.Join("+", g.Select(i => colors[i].name))).ToArray();
        }

        // ── 白・黒・グレーの判定 ──

        [Test]
        public void 色味がほとんど無い色は_白黒グレーとして扱う()
        {
            // オフホワイト・青みの墨・赤みの黒。どれも色味がわずかに乗っている
            Assert.That(Neutrals("FAF0E8", "20242C", "23181C"), Is.EqualTo(new[] { true, true, true }));
        }

        [Test]
        public void はっきりした色は_淡くても暗くても色味のある色として扱う()
        {
            Assert.That(Neutrals("F4C6CF", "1B2A4E"), Is.EqualTo(new[] { false, false }));
        }

        [Test]
        public void 境目の色は_色相の近いはっきりした色があればその仲間になる()
        {
            // 青みの黒と紺
            Assert.That(Neutrals("1A1A2E", "1F2A55"), Is.EqualTo(new[] { false, false }));
        }

        [Test]
        public void 境目の色は_色相の近い色が無ければ白黒グレーとして扱う()
        {
            // 青みの黒と赤
            Assert.That(Neutrals("1A1A2E", "C8102E"), Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void 境目の色どうしは_仲間の根拠にならない()
        {
            // 青みの黒とくすみ青。どちらも境目なので、どちらも白黒グレー
            Assert.That(Neutrals("1A1A2E", "8FA3B8"), Is.EqualTo(new[] { true, true }));
        }

        // ── 組分け ──

        [Test]
        public void 色の数が組の数以下なら_1色ずつの組になり並びは変わらない()
        {
            var groups = Group(4, ("赤", "C8102E", 5f), ("濃い赤", "8A0A1E", 3f), ("白", "FFFFFF", 1f));

            Assert.That(groups, Is.EqualTo(new[] { "赤", "濃い赤", "白" }));
        }

        [Test]
        public void 色相の近い色が同じ組になる()
        {
            var groups = Group(4,
                ("白", "FFFFFF", 30f), ("紺", "1F2A55", 25f), ("明るい紺", "3A4A8A", 8f), ("黒", "151515", 6f),
                ("赤", "C8102E", 5f), ("濃い赤", "8A0A1E", 2f), ("金", "D4AF37", 1f));

            Assert.That(groups, Is.EqualTo(new[] { "白+黒", "紺+明るい紺", "赤+濃い赤", "金" }));
        }

        [Test]
        public void 白黒グレーは_明るさの近い色どうしでまとまる()
        {
            var groups = Group(4,
                ("黒", "1A1A1A", 40f), ("白", "F5F5F5", 15f), ("グレー", "555555", 10f), ("赤", "B0122A", 8f),
                ("濃い赤", "6E0A18", 4f), ("ピンク", "E8A0B4", 3f));

            Assert.That(groups, Is.EqualTo(new[] { "黒+グレー", "白", "赤+濃い赤", "ピンク" }));
        }

        [Test]
        public void 白黒グレーと色味のある色は_ほかにまとめる相手がある間は同じ組にならない()
        {
            // 生成りは橙・山吹と色相が近いが、色味がほとんど無いので墨の側に入る
            var groups = Group(4,
                ("朱", "B22D35", 30f), ("生成り", "F4EDE0", 20f), ("墨", "2B2B33", 12f), ("橙", "D98A2B", 8f),
                ("山吹", "E3B23C", 6f), ("緑", "3F6B4F", 5f), ("えんじ", "7A1F2B", 4f), ("灰桜", "C9A0A8", 2f));

            Assert.That(groups, Is.EqualTo(new[] { "朱+えんじ+灰桜", "生成り+墨", "橙+山吹", "緑" }));
        }

        [Test]
        public void 少しずつ色相の違う色が並んでいても_1つの組につながらない()
        {
            // 隣どうしは近いが、赤と黄は遠い。近い色を 1 つずつ足していくと、赤・朱・橙が 1 組になって黄だけが残る
            var groups = Group(3,
                ("赤", "CE7069", 5f), ("朱", "CB764E", 4f), ("橙", "BD8130", 3f), ("黄", "A0902A", 2f), ("青", "5194D5", 1f));

            Assert.That(groups, Is.EqualTo(new[] { "赤+朱", "橙+黄", "青" }));
        }

        [Test]
        public void 白黒グレーしか残っていなければ_色味のある色とも同じ組になる()
        {
            var groups = Group(1, ("白", "FFFFFF", 3f), ("赤", "C8102E", 2f), ("黒", "151515", 1f));

            Assert.That(groups, Is.EqualTo(new[] { "白+赤+黒" }));
        }

        [Test]
        public void 組の先頭は_その組でいちばん広い色()
        {
            // 濃い赤の方が広い。組の先頭（プリセットの色がそのまま入る色）は濃い赤
            var groups = Group(1, ("濃い赤", "8A0A1E", 5f), ("赤", "C8102E", 1f));

            Assert.That(groups, Is.EqualTo(new[] { "濃い赤+赤" }));
        }

        [Test]
        public void 組は_広さの合計の広い順に並ぶ()
        {
            // いちばん広いのは白だが、赤の 2 色を足すと白より広い
            var groups = Group(2, ("白", "FFFFFF", 10f), ("赤", "C8102E", 8f), ("濃い赤", "8A0A1E", 6f));

            Assert.That(groups, Is.EqualTo(new[] { "赤+濃い赤", "白" }));
        }

        [Test]
        public void 広さが分からなければ_渡した並びの順で組と先頭が決まる()
        {
            var groups = Group(2, ("白", "FFFFFF", 0f), ("赤", "C8102E", 0f), ("濃い赤", "8A0A1E", 0f));

            Assert.That(groups, Is.EqualTo(new[] { "白", "赤+濃い赤" }));
        }

        [Test]
        public void 組の数が0以下なら_空を返す()
        {
            Assert.That(Group(0, ("白", "FFFFFF", 1f)), Is.Empty);
        }

        // ── 近い色を先にまとめる ──

        [Test]
        public void しきい値より近い色は_色の数が組の数以下でも同じ組になる()
        {
            var groups = Group(4, 0.04f, ("肌", "FDE9E6", 3f), ("明るい肌", "FEEFEE", 2f), ("赤", "C8102E", 1f));

            Assert.That(groups, Is.EqualTo(new[] { "肌+明るい肌", "赤" }));
        }

        [Test]
        public void しきい値が0なら_近い色もまとめない()
        {
            var groups = Group(4, 0f, ("肌", "FDE9E6", 3f), ("明るい肌", "FEEFEE", 2f), ("赤", "C8102E", 1f));

            Assert.That(groups, Is.EqualTo(new[] { "肌", "明るい肌", "赤" }));
        }

        [Test]
        public void 少しずつ違う色が並んでいても_端どうしがしきい値より遠ければ1つにつながらない()
        {
            // 隣どうしの差は 0.034 と 0.023、端どうしは 0.057。隣を 1 つずつ足していくと 3 色とも 1 組になる
            var groups = Group(4, 0.04f, ("暗いグレー", "808080", 3f), ("グレー", "8A8A8A", 2f), ("明るいグレー", "919191", 1f));

            Assert.That(groups, Is.EqualTo(new[] { "暗いグレー", "グレー+明るいグレー" }));
        }
    }
}
