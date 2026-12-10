using Nekoare.ClickRecolor.Editor.Pipeline;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>
    /// 範囲に入るメッシュの広さのテスト。板 A（1 辺 1・UV の左半分）と板 B（1 辺 2・UV の右半分）で、マスクは 8×8
    /// </summary>
    public class SurfaceAreaTests
    {
        private const int Size = 8;

        private static readonly Vector3[] Positions =
        {
            new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(1f, 1f, 0f), new Vector3(0f, 1f, 0f),
            new Vector3(10f, 0f, 0f), new Vector3(12f, 0f, 0f), new Vector3(12f, 2f, 0f), new Vector3(10f, 2f, 0f),
        };

        private static readonly Vector2[] Uvs =
        {
            new Vector2(0f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 1f), new Vector2(0f, 1f),
            new Vector2(0.5f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
        };

        private static readonly int[] Triangles = { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7 };

        /// <summary>列 fromX 以上 toX 未満を value で塗ったマスク</summary>
        private static byte[] Mask(int fromX, int toX, byte value = 255)
        {
            var mask = new byte[Size * Size];
            for (int y = 0; y < Size; y++)
            {
                for (int x = fromX; x < toX; x++) mask[y * Size + x] = value;
            }
            return mask;
        }

        private static float Selected(byte[] mask, int[] triangles = null, Vector2? uvScale = null, Vector2? uvOffset = null) =>
            SurfaceArea.Selected(Positions, Uvs, triangles ?? Triangles, uvScale ?? Vector2.one, uvOffset ?? Vector2.zero, mask, Size, Size);

        [Test]
        public void 範囲に入る三角形の面積だけを足す()
        {
            Assert.That(Selected(Mask(0, 4)), Is.EqualTo(1f).Within(1e-4f), "左半分は板 A");
            Assert.That(Selected(Mask(4, 8)), Is.EqualTo(4f).Within(1e-4f), "右半分は板 B");
        }

        [Test]
        public void 範囲の境目をまたぐ三角形は_入っている分だけ足す()
        {
            // 板 A の三角形 1 枚（面積 0.5）。UV の左 1/4 だけが範囲で、見る 4 点のうち 1 点だけが入る
            Assert.That(Selected(Mask(0, 2), new[] { 0, 1, 2 }), Is.EqualTo(0.125f).Within(1e-4f));
        }

        [Test]
        public void 全部が範囲なら_面積の合計になる()
        {
            Assert.That(Selected(Mask(0, 8)), Is.EqualTo(5f).Within(1e-4f));
        }

        [Test]
        public void UVの上で同じ広さでも_メッシュの上で広い方が広い()
        {
            Assert.That(Selected(Mask(4, 8)), Is.GreaterThan(Selected(Mask(0, 4))));
        }

        [Test]
        public void 薄く選ばれた所は_その分だけ足す()
        {
            Assert.That(Selected(Mask(0, 8, 128)), Is.EqualTo(5f * 128f / 255f).Within(1e-4f));
        }

        [Test]
        public void TilingとOffsetを掛けた位置でマスクを見る()
        {
            // u × 0.5 + 0.5: 板 A は 0.5〜0.75（列 4・5）、板 B は 0.75〜1（列 6・7）へ移る
            var scale = new Vector2(0.5f, 1f);
            var offset = new Vector2(0.5f, 0f);

            Assert.That(Selected(Mask(0, 4), uvScale: scale, uvOffset: offset), Is.EqualTo(0f));
            Assert.That(Selected(Mask(4, 6), uvScale: scale, uvOffset: offset), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(Selected(Mask(6, 8), uvScale: scale, uvOffset: offset), Is.EqualTo(4f).Within(1e-4f));
        }

        [Test]
        public void 頂点の番号が足りない三角形は飛ばす()
        {
            var triangles = new[] { 0, 1, 2, 0, 2, 99, 4, 5, 6, 4, 6, -1, 0, 1 };

            Assert.That(Selected(Mask(0, 8), triangles), Is.EqualTo(0.5f + 2f).Within(1e-4f));
        }

        [Test]
        public void マスクが無ければ0()
        {
            Assert.That(Selected(null), Is.EqualTo(0f));
            Assert.That(Selected(new byte[Size]), Is.EqualTo(0f), "大きさが合わないマスク");
        }
    }
}
