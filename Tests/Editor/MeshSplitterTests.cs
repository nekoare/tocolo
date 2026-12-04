using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.Split;
using NUnit.Framework;
using UnityEngine;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>「このパーツだけ」の三角形を末尾のサブメッシュへ移すメッシュの組み立てのテスト</summary>
    public class MeshSplitterTests
    {
        private readonly List<Object> _cleanup = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        /// <summary>サブメッシュ 0 に三角形 3 つ、サブメッシュ 1 に三角形 1 つ。ブレンドシェイプ 1 つ</summary>
        private Mesh CreateMesh()
        {
            var vertices = new Vector3[12];
            for (int i = 0; i < vertices.Length; i++) vertices[i] = new Vector3(i, i % 3, 0f);
            var mesh = new Mesh { vertices = vertices, uv = new Vector2[12] };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8 }, 0);
            mesh.SetTriangles(new[] { 9, 10, 11 }, 1);
            var deltas = new Vector3[12];
            deltas[0] = Vector3.up;
            mesh.AddBlendShapeFrame("shape", 100f, deltas, null, null);
            _cleanup.Add(mesh);
            return mesh;
        }

        private Mesh Split(Mesh source, int materialCount, out int firstAppended, params MeshSplitter.Move[] moves)
        {
            var mesh = MeshSplitter.Split(source, materialCount, moves, out firstAppended);
            if (mesh != null) _cleanup.Add(mesh);
            return mesh;
        }

        [Test]
        public void 移した三角形は元のサブメッシュから消えて末尾のサブメッシュに入る()
        {
            var mesh = Split(CreateMesh(), 2, out int first,
                new MeshSplitter.Move(0, new[] { 1 }),
                new MeshSplitter.Move(0, new[] { 2 }));

            Assert.That(first, Is.EqualTo(2));
            Assert.That(mesh.subMeshCount, Is.EqualTo(4));
            Assert.That(mesh.GetTriangles(0), Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(mesh.GetTriangles(1), Is.EqualTo(new[] { 9, 10, 11 }));
            Assert.That(mesh.GetTriangles(2), Is.EqualTo(new[] { 3, 4, 5 }));
            Assert.That(mesh.GetTriangles(3), Is.EqualTo(new[] { 6, 7, 8 }));
        }

        [Test]
        public void 頂点とブレンドシェイプは元のまま()
        {
            var source = CreateMesh();
            var mesh = Split(source, 2, out _, new MeshSplitter.Move(1, new[] { 0 }));

            Assert.That(mesh.vertices, Is.EqualTo(source.vertices));
            Assert.That(mesh.blendShapeCount, Is.EqualTo(1));
            Assert.That(mesh.GetTriangles(1), Is.Empty);
        }

        [Test]
        public void マテリアルがサブメッシュより少ないと分けない()
        {
            Assert.That(Split(CreateMesh(), 1, out _, new MeshSplitter.Move(0, new[] { 0 })), Is.Null);
        }

        [Test]
        public void マテリアルが多いときは最後のサブメッシュを揃えてから足す()
        {
            var mesh = Split(CreateMesh(), 3, out int first, new MeshSplitter.Move(1, new[] { 0 }));

            Assert.That(first, Is.EqualTo(3));
            // 余分なマテリアルが描く 2 番は、移した後の最後のサブメッシュ（空）の複製
            Assert.That(mesh.GetTriangles(2), Is.Empty);
            Assert.That(mesh.GetTriangles(3), Is.EqualTo(new[] { 9, 10, 11 }));
        }

        [Test]
        public void 移す三角形が無ければ作らない()
        {
            Assert.That(Split(CreateMesh(), 2, out _, new MeshSplitter.Move(0, new int[0])), Is.Null);
        }

        [Test]
        public void その場で分けると後ろに足したサブメッシュはそのままで更に後ろへ移る()
        {
            // 重ね貼りの表示用メッシュの形: 元のサブメッシュ 2 つの後ろに、重ね貼りのサブメッシュが 1 つ
            var mesh = CreateMesh();
            mesh.subMeshCount = 3;
            mesh.SetTriangles(new[] { 0, 2, 4 }, 2);

            Assert.That(MeshSplitter.SplitInPlace(mesh, 3, new[] { new MeshSplitter.Move(0, new[] { 1 }) }, out int first), Is.True);

            Assert.That(first, Is.EqualTo(3));
            Assert.That(mesh.subMeshCount, Is.EqualTo(4));
            Assert.That(mesh.GetTriangles(0), Is.EqualTo(new[] { 0, 1, 2, 6, 7, 8 }));
            Assert.That(mesh.GetTriangles(2), Is.EqualTo(new[] { 0, 2, 4 }));
            Assert.That(mesh.GetTriangles(3), Is.EqualTo(new[] { 3, 4, 5 }));
        }

        [Test]
        public void 分けたメッシュから元メッシュと移した三角形を引ける()
        {
            var source = CreateMesh();
            var moves = new List<MeshSplitter.Move> { new MeshSplitter.Move(0, new List<int> { 1 }) };
            var entry = SplitMeshCache.Acquire(source, 2, moves);
            try
            {
                // 呼び出し側の一覧を後から書き換えても、覚えた移し方は変わらない
                ((List<int>)moves[0].triangles).Add(2);

                Assert.That(SplitMeshCache.TryFind(entry.mesh, out var found), Is.True);
                Assert.That(found.source, Is.SameAs(source));
                Assert.That(found.materialCount, Is.EqualTo(2));
                Assert.That(found.moves[0].triangles, Is.EqualTo(new[] { 1 }));
                Assert.That(SplitMeshCache.TryFind(source, out _), Is.False);
            }
            finally
            {
                SplitMeshCache.Release(entry);
            }
        }
    }
}
