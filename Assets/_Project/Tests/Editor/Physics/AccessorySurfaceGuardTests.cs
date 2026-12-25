using System.Collections.Generic;
using System.Linq;
using FbxMotion.ClothPhysics;
using MagicaCloth2;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.ClothPhysics
{
    /// <summary>
    /// 몸 앞에 늘어진 장식물(넥타이)의 파묻힘 방지 검증.
    /// 가슴 구를 줄인 뒤 넥타이가 조끼 속으로 들어가던 회귀 방지.
    /// </summary>
    public class AccessorySurfaceGuardTests
    {
        const float ClothFrontZ = 0.11f;
        const float TieTopY = 1.35f;
        const float TieBottomY = 0.99f;
        const int TieBones = 5;
        GameObject root;

        [TearDown]
        public void TearDown()
        {
            if (root != null) Object.DestroyImmediate(root);
        }

        static Transform Bone(string name, Transform parent, Vector3 position)
        {
            var bone = new GameObject(name).transform;
            bone.SetParent(parent, false);
            bone.position = position;
            return bone;
        }

        /// <summary>이름으로 해석되는 최소 신체, 앞면이 평평한 옷, z가 tieZ인 넥타이를 만듦. 넥타이는 tieXs마다 한 가닥이고, 비우면 가운데 하나임.</summary>
        CharacterPhysicsSetup BuildModel(float tieZ, params float[] tieXs)
        {
            root = new GameObject("TieModel");
            root.AddComponent<Animator>();
            var hips = Bone("Hips", root.transform, new Vector3(0f, 0.9f, 0f));
            var spine = Bone("Spine", hips, new Vector3(0f, 1.05f, 0f));
            var chest = Bone("Chest", spine, new Vector3(0f, 1.2f, 0f));
            Bone("Head", Bone("Neck", chest, new Vector3(0f, 1.4f, 0f)), new Vector3(0f, 1.5f, 0f));
            foreach (float x in tieXs.DefaultIfEmpty(0f))
            {
                Transform parent = chest;
                for (int i = 0; i < TieBones; i++)
                    parent = Bone($"necktie{x}_{i}", parent, new Vector3(x, TieBoneY(i), tieZ));
            }

            var bones = new[] { hips, spine, chest };
            var vertices = new List<Vector3>();
            var weights = new List<BoneWeight>();
            for (float y = 0.85f; y < 1.4f; y += 0.01f)
                for (float x = -0.1f; x <= 0.1f; x += 0.01f)
                {
                    vertices.Add(new Vector3(x, y, ClothFrontZ));
                    weights.Add(new BoneWeight { boneIndex0 = y < 1f ? 0 : y < 1.1f ? 1 : 2, weight0 = 1f });
                }
            var cloth = new GameObject("Vest").AddComponent<SkinnedMeshRenderer>();
            cloth.transform.SetParent(root.transform, false);
            cloth.bones = bones;
            cloth.sharedMesh = new Mesh
            {
                vertices = vertices.ToArray(),
                boneWeights = weights.ToArray(),
                bindposes = bones.Select(b => b.worldToLocalMatrix).ToArray(),
            };
            return root.AddComponent<CharacterPhysicsSetup>();
        }

        static float TieBoneY(int index) => Mathf.Lerp(TieTopY, TieBottomY, index / (TieBones - 1f));

        static float Radius(Transform sphere) => sphere.GetComponent<MagicaSphereCollider>().GetSize().x;

        static List<Transform> SurfaceSpheres(CharacterPhysicsSetup setup)
        {
            return setup.generatedCloths.Single().SerializeData.colliderCollisionConstraint.colliderList
                .Where(c => c.name.StartsWith(AccessorySurfaceGuard.ColliderPrefix)).Select(c => c.transform).ToList();
        }

        [Test]
        public void Given_TieInFrontOfVest_When_Setup_Then_InwardMotionIsBlocked()
        {
            var setup = BuildModel(0.14f);
            setup.Setup();

            var data = setup.generatedCloths.Single().SerializeData;
            Assert.That(data.motionConstraint.useBackstop, Is.True, setup.lastReport);
            Assert.That(data.motionConstraint.backstopRadius, Is.GreaterThan(1f), "안쪽 제한면은 평면에 가까워야 함.");
            Assert.That(data.normalAlignmentSetting.alignmentMode, Is.EqualTo(NormalAlignmentSettings.AlignmentMode.Transform));
            Assert.That(data.normalAlignmentSetting.adjustmentTransform.position.z, Is.LessThan(-1f), "기준점은 몸 뒤에 있어야 함.");
            var spheres = SurfaceSpheres(setup);
            Assert.That(spheres.Select(s => s.parent.name).Distinct(), Is.EquivalentTo(new[] { "Chest", "Spine", "Hips" }),
                "구는 옷이 따라가는 몸통 본에 붙어야 함.");
            Assert.That(spheres.All(s => s.position.z < ClothFrontZ), Is.True, "구 중심은 옷 안쪽이어야 함.");
            Assert.That(spheres.Max(s => s.position.y), Is.EqualTo(TieBoneY(2)).Within(0.001f), "옷깃 속 매듭 두 마디에는 구를 두지 않음.");
        }

        [Test]
        public void Given_ChestTurned_When_Rebuilt_Then_SpheresKeepSamePlaceOnBody()
        {
            var setup = BuildModel(0.14f);
            setup.Setup();
            var rest = SurfaceSpheres(setup).Select(s => s.localPosition).ToList();

            root.transform.Find("Hips/Spine").localRotation = Quaternion.Euler(20f, 120f, 0f);
            setup.Rebuild();

            var turned = SurfaceSpheres(setup).Select(s => s.localPosition).ToList();
            Assert.That(turned.Count, Is.EqualTo(rest.Count));
            for (int i = 0; i < rest.Count; i++)
                Assert.That(Vector3.Distance(rest[i], turned[i]), Is.LessThan(0.02f), $"구 {i}");
        }

        [Test]
        public void Given_VestReturnedByClothAsset_When_Rebuilt_Then_SpheresStay()
        {
            // 치마와 조끼가 한 렌더러인 모델을 재생 중 다시 만드는 경우. 천 에셋이 본 목록 끝에 기준 본과 렌더러를 남김.
            var setup = BuildModel(0.14f);
            setup.Setup();
            var before = SurfaceSpheres(setup).Select(s => s.localPosition).ToList();
            var vest = root.GetComponentInChildren<SkinnedMeshRenderer>();
            vest.bones = vest.bones.Append(vest.bones[0]).Append(vest.transform).ToArray();

            setup.Rebuild();

            Assert.That(SurfaceSpheres(setup).Select(s => s.localPosition), Is.EqualTo(before), setup.lastReport);
        }

        [Test]
        public void Given_CharacterTwiceAsBig_When_Rebuilt_Then_SpheresGrowWithBody()
        {
            var setup = BuildModel(0.14f);
            setup.Setup();
            var before = SurfaceSpheres(setup).Select(s => (s.position, radius: Radius(s) * s.lossyScale.x)).ToList();

            root.transform.localScale = Vector3.one * 2f;
            setup.Rebuild();

            var spheres = SurfaceSpheres(setup);
            Assert.That(spheres.Count, Is.EqualTo(before.Count), setup.lastReport);
            for (int i = 0; i < before.Count; i++)
            {
                Assert.That(Vector3.Distance(spheres[i].position, before[i].position * 2f), Is.LessThan(0.001f), $"구 {i} 위치");
                Assert.That(Radius(spheres[i]) * spheres[i].lossyScale.x, Is.EqualTo(before[i].radius * 2f).Within(0.001f), $"구 {i} 반경");
            }
        }

        [Test]
        public void Given_GuardedTie_When_ParametersReapplied_Then_InwardLimitSurvives()
        {
            var setup = BuildModel(0.14f);
            setup.Setup();

            setup.ReapplyParameters();

            Assert.That(setup.generatedCloths.Single().SerializeData.motionConstraint.useBackstop, Is.True);
        }

        [TestCase(0f)]
        [TestCase(-0.04f, 0.04f)]
        [TestCase(-0.06f, -0.03f, 0f, 0.03f, 0.06f)]
        public void Given_TiesCloseToVest_When_Setup_Then_SpheresStayClearOfRestingTies(params float[] tieXs)
        {
            // 옷에서 1cm 떨어진 넥타이. 구가 기본 자세부터 겹치면 첫 프레임에 넥타이를 밀어내 부풀림. 옆 가닥과도 겹치지 않아야 함.
            const float tieZ = ClothFrontZ + 0.01f;
            var setup = BuildModel(tieZ, tieXs);
            setup.Setup();

            var spheres = SurfaceSpheres(setup);
            Assert.That(spheres, Is.Not.Empty, setup.lastReport);
            foreach (var sphere in spheres)
                foreach (float x in tieXs)
                {
                    Vector3 center = sphere.position;
                    var nearest = new Vector3(x, Mathf.Clamp(center.y, TieBottomY, TieTopY), tieZ);
                    Assert.That(Vector3.Distance(center, nearest), Is.GreaterThanOrEqualTo(Radius(sphere) - 1e-4f), $"{sphere.name}, 가닥 {x}");
                }
            var colliders = setup.generatedCloths.Single().SerializeData.colliderCollisionConstraint.colliderList;
            Assert.That(colliders.Count, Is.LessThanOrEqualTo(32), "천 하나의 콜라이더 상한");
            Assert.That(root.GetComponentsInChildren<ColliderComponent>().Where(c => c.name.StartsWith(RestPoseColliderFit.AccessoryColliderPrefix)),
                Is.Empty, "구로 바꾼 몸통 콜라이더는 남기지 않음.");
        }

        [Test]
        public void Given_RibbonBehindBody_When_Setup_Then_NothingChanges()
        {
            var setup = BuildModel(-0.14f);
            setup.Setup();

            Assert.That(SurfaceSpheres(setup), Is.Empty);
            Assert.That(setup.generatedCloths.Single().SerializeData.normalAlignmentSetting.adjustmentTransform == null, Is.True);
        }
    }
}
