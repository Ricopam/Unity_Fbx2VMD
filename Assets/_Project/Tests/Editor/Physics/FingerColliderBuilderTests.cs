using System.Collections.Generic;
using FbxMotion.ClothPhysics;
using MagicaCloth2;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.ClothPhysics
{
    public class FingerColliderBuilderTests
    {
        GameObject root;
        Dictionary<HumanBodyBones, Transform> bones;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Hand");
            bones = new Dictionary<HumanBodyBones, Transform>();
            // 왼손 검지만 세 마디를 3cm 간격으로 둠.
            Transform parent = root.transform;
            for (int joint = 0; joint < 3; joint++)
            {
                var go = new GameObject("Index" + joint);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = new Vector3(0.03f, 0f, 0f);
                bones[HumanBodyBones.LeftIndexProximal + joint] = go.transform;
                parent = go.transform;
            }
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
        }

        Transform Resolve(HumanBodyBones bone) => bones.TryGetValue(bone, out Transform t) ? t : null;

        [Test]
        public void Given_OneCompleteFinger_When_Build_Then_TwoCapsulesAlongFinger()
        {
            List<ColliderComponent> colliders = FingerColliderBuilder.Build(Resolve, 32);

            Assert.AreEqual(2, colliders.Count, "마디 본이 없는 손가락은 건너뜀");
            var first = (MagicaCapsuleCollider)colliders[0];
            StringAssert.StartsWith(BodyColliderBuilder.AutoNamePrefix, first.name, "재설정 때 접두사로 지워져야 함");
            Assert.AreEqual(bones[HumanBodyBones.LeftIndexProximal], first.transform.parent);
            Assert.That(Vector3.Distance(first.transform.position, new Vector3(0.045f, 0f, 0f)), Is.LessThan(1e-4f), "첫마디 가운데");
            Assert.That(Vector3.Angle(first.transform.up, Vector3.right), Is.LessThan(0.1f), "캡슐 축이 손가락 방향");
            Assert.That(first.GetSize().x, Is.EqualTo(0.009f).Within(1e-4f), "반경은 마디 길이의 0.3배");
            Vector3 tipCapsuleSize = ((MagicaCapsuleCollider)colliders[1]).GetSize();
            Assert.That(tipCapsuleSize.x, Is.LessThan(tipCapsuleSize.y), "축 + 방향(손끝 쪽)이 더 가늘어야 함");
        }

        [Test]
        public void Given_NoRoomForWholeFinger_When_Build_Then_CreatesNothing()
        {
            Assert.AreEqual(0, FingerColliderBuilder.Build(Resolve, 1).Count);
            Assert.AreEqual(0, root.GetComponentsInChildren<ColliderComponent>(true).Length, "남는 충돌체 객체가 없어야 함");
        }
    }
}
