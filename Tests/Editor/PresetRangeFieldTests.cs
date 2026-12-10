using System.Collections.Generic;
using Nekoare.ClickRecolor.Editor.SceneTool;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nekoare.ClickRecolor.Tests
{
    /// <summary>色バーのプリセットの区画の範囲の欄（受け取る物・表示する名前・［この配色にする］を押せるか）</summary>
    public class PresetRangeFieldTests
    {
        private readonly List<Object> _cleanup = new List<Object>();
        private GameObject _root;

        [SetUp]
        public void SetUp()
        {
            _root = Track(new GameObject("Avatar"));
            _root.AddComponent<ClickRecolor>();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T obj) where T : Object
        {
            _cleanup.Add(obj);
            return obj;
        }

        private GameObject Child(string name, GameObject parent = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent((parent != null ? parent : _root).transform, false);
            return go;
        }

        /// <summary>メッシュとメインテクスチャのある Renderer を付けた子</summary>
        private GameObject Plate(string name)
        {
            var mesh = Track(new Mesh());
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };
            mesh.triangles = new[] { 0, 1, 2 };
            var texture = Track(new Texture2D(4, 4));
            var material = Track(new Material(Shader.Find("Standard")));
            material.SetTexture("_MainTex", texture);
            var go = Child(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        [Test]
        public void コンポーネントの付いた物とその子孫だけを受け取る()
        {
            var body = Child("Body");
            var hand = Child("Hand", body);
            var outside = Track(new GameObject("Outside"));

            var accepted = PresetRangeField.Acceptable(_root, new Object[] { body, outside, hand, _root });

            Assert.That(accepted, Is.EqualTo(new[] { body, hand, _root }));
        }

        [Test]
        public void GameObjectでない物と同じ物の重ねは受け取らない()
        {
            var body = Child("Body");
            var texture = Track(new Texture2D(2, 2));

            var accepted = PresetRangeField.Acceptable(_root, new Object[] { texture, body, body, null });

            Assert.That(accepted, Is.EqualTo(new[] { body }));
        }

        [Test]
        public void 対象が無ければ何も受け取らない()
        {
            Assert.That(PresetRangeField.Acceptable(null, new Object[] { Child("Body") }), Is.Empty);
            Assert.That(PresetRangeField.Acceptable(_root, null), Is.Empty);
        }

        [Test]
        public void 足すと今の範囲の後ろに並び_入っている物は足さない()
        {
            var a = Child("A");
            var b = Child("B");
            var range = new List<GameObject> { a };

            int added = PresetRangeField.Add(range, new[] { b, a });

            Assert.That(added, Is.EqualTo(1));
            Assert.That(range, Is.EqualTo(new[] { a, b }));
        }

        [Test]
        public void 消えた物と対象の外の物は範囲として扱わない()
        {
            var a = Child("A");
            var gone = Child("Gone");
            var outside = Track(new GameObject("Outside"));
            var range = new List<GameObject> { gone, a, outside };
            Object.DestroyImmediate(gone);

            Assert.That(PresetRangeField.Alive(range, _root), Is.EqualTo(new[] { a }));
            Assert.That(PresetRangeField.Alive(range, null), Is.Empty);
        }

        [Test]
        public void 範囲が空なら押せず_理由は範囲が空()
        {
            Assert.That(PresetRangeField.Block(null, new GameObject[0], 3), Is.EqualTo(PresetApplyBlock.NoRange));
        }

        [Test]
        public void プリセットに色が無ければ押せない()
        {
            Assert.That(PresetRangeField.Block(null, new[] { Plate("Plate") }, 0), Is.EqualTo(PresetApplyBlock.EmptyPreset));
        }

        [Test]
        public void 範囲に色を変えられるRendererが無ければ押せない()
        {
            Assert.That(PresetRangeField.Block(null, new[] { Child("Empty") }, 3), Is.EqualTo(PresetApplyBlock.NoRenderer));
        }

        [Test]
        public void 範囲のRendererがどれも除外リストなら押せない()
        {
            var plate = Plate("Plate");
            var component = _root.GetComponent<ClickRecolor>();
            component.excludedRenderers.Add(plate.GetComponent<Renderer>());

            Assert.That(PresetRangeField.Block(component, new[] { plate }, 3), Is.EqualTo(PresetApplyBlock.NoRenderer));
            Assert.That(PresetRangeField.Block(component, new[] { plate, Plate("Other") }, 3), Is.EqualTo(PresetApplyBlock.None),
                "除外でない物が1つあれば押せる");
        }

        [Test]
        public void 範囲にテクスチャのあるRendererがあり_プリセットに色があれば押せる()
        {
            var parent = Child("Clothes");
            var plate = Plate("Plate");
            plate.transform.SetParent(parent.transform, false);

            Assert.That(PresetRangeField.Block(null, new[] { parent }, 3), Is.EqualTo(PresetApplyBlock.None));
        }
    }
}
