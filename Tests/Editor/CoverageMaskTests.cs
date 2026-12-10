using System;
using System.Collections.Generic;
using System.Linq;
using Nekoare.ClickRecolor.Editor.Masks;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    public class CoverageMaskTests
    {
        private const int Size = 2048;

        private Mesh _mesh;
        private Texture2D _texture;

        [SetUp]
        public void SetUp()
        {
            Assert.That(UvRasterizer.IsAvailable, Is.True, "Rasterize.computeが読み込めません（.metaのGUIDを確認）");
            _texture = new Texture2D(4, 4);
        }

        [TearDown]
        public void TearDown()
        {
            CoverageMask.ClearCache();
            if (_mesh != null) UnityEngine.Object.DestroyImmediate(_mesh);
            if (_texture != null) UnityEngine.Object.DestroyImmediate(_texture);
        }

        /// <summary>
        /// どの三角形もテクスチャの全面に掛かるメッシュ（UV が 0..1 の外まで大きく広がっている）。
        /// 三角形ごとに UV を少しずつ変える（そっくり同じ三角形は 1 枚として塗られ、量が増えない）
        /// </summary>
        private Mesh MeshCoveringWholeTexture(int triangleCount)
        {
            var vertices = new Vector3[triangleCount * 3];
            var uv = new Vector2[triangleCount * 3];
            var triangles = new int[triangleCount * 3];
            for (int i = 0; i < triangleCount; i++)
            {
                vertices[i * 3 + 1] = Vector3.right;
                vertices[i * 3 + 2] = Vector3.up;
                uv[i * 3] = new Vector2(-10f - i, -10f);
                uv[i * 3 + 1] = new Vector2(30f + i, -10f);
                uv[i * 3 + 2] = new Vector2(-10f, 30f + i);
                triangles[i * 3] = i * 3;
                triangles[i * 3 + 1] = i * 3 + 1;
                triangles[i * 3 + 2] = i * 3 + 2;
            }
            _mesh = new Mesh { vertices = vertices, uv = uv, triangles = triangles };
            return _mesh;
        }

        private static int CoverageTextureCount() =>
            Resources.FindObjectsOfTypeAll<RenderTexture>().Count(rt => rt.name == "ClickRecolor_Coverage");

        [Test]
        public void 塗りが失敗しても_作りかけの被覆を残さない()
        {
            // 2048 で全面に掛かる三角形は 1 枚 65536 タイル。2100 枚で扱える量を超える
            var users = new List<(Mesh, int, Vector2, Vector2)> { (MeshCoveringWholeTexture(2100), 0, Vector2.one, Vector2.zero) };
            int before = CoverageTextureCount();

            Assert.Throws<InvalidOperationException>(() => CoverageMask.GetOrBuild(_texture, users, Size, Size, out _));

            Assert.That(CoverageTextureCount(), Is.EqualTo(before));
        }
    }
}
