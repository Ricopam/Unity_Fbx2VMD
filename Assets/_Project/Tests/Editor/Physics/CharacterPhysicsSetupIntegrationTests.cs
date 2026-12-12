using System.Collections.Generic;
using System.Linq;
using Fbx2Vmd.ClothPhysics;
using MagicaCloth2;
using NUnit.Framework;
using UnityEngine;
using VRM;

namespace Tests.Editor.ClothPhysics
{
    /// <summary>
    /// CharacterPhysicsSetup의 비 Humanoid(Generic) 경로 통합 검증.
    /// 이름 패턴 폴백으로 스프링 본과 장식물 클로스가 생성되어야 함.
    /// </summary>
    public class CharacterPhysicsSetupIntegrationTests
    {
        readonly List<GameObject> created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in created)
                if (go != null) Object.DestroyImmediate(go);
            created.Clear();
        }

        Transform Bone(string name, Transform parent, Vector3 pos)
        {
            var go = new GameObject(name);
            created.Add(go);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            return go.transform;
        }

        /// <summary>Avatar 없는 Generic 릭 + 머리카락/장식물/스커트 본.</summary>
        GameObject BuildGenericModel()
        {
            var root = new GameObject("GenericModel");
            created.Add(root);
            root.AddComponent<Animator>(); // Avatar null → isHuman=false

            var hips = Bone("Hips", root.transform, new Vector3(0, 0.9f, 0));
            var spine = Bone("Spine", hips, new Vector3(0, 1.05f, 0));
            var chest = Bone("Chest", spine, new Vector3(0, 1.2f, 0));
            var neck = Bone("Neck", chest, new Vector3(0, 1.4f, 0));
            var head = Bone("Head", neck, new Vector3(0, 1.5f, 0));

            // 머리카락 체인 (머리 하위)
            var hair1 = Bone("hair_front_01", head, new Vector3(0, 1.55f, 0.05f));
            var hair2 = Bone("hair_front_02", hair1, new Vector3(0, 1.5f, 0.1f));
            Bone("hair_front_03", hair2, new Vector3(0, 1.45f, 0.1f));

            // 장식물 체인 (가슴 하위 — 머리 외 부착점)
            var acc1 = Bone("ribbon_chain_01", chest, new Vector3(0.05f, 1.25f, -0.05f));
            var acc2 = Bone("ribbon_chain_02", acc1, new Vector3(0.06f, 1.15f, -0.08f));
            Bone("ribbon_chain_03", acc2, new Vector3(0.07f, 1.05f, -0.1f));

            // 스커트 본 (경고 대상)
            var sk1 = Bone("skirt_01", hips, new Vector3(0.1f, 0.9f, 0));
            Bone("skirt_02", sk1, new Vector3(0.12f, 0.7f, 0));
            return root;
        }

        [Test]
        public void Given_GenericRig_When_Setup_Then_FallbackResolvesCollidersAndAccessory()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            setup.Setup();

            Assert.That(setup.generatedColliders.Count, Is.GreaterThanOrEqualTo(4),
                "폴백 해석으로 최소 상체 콜라이더가 생성되어야 합니다.\n" + setup.lastReport);
            Assert.That(setup.generatedCloths.Count, Is.EqualTo(1),
                "신체측 장식물 클로스가 생성되어야 합니다.\n" + setup.lastReport);
            Assert.That(setup.generatedParts, Contains.Item(HairPart.Accessory));
            Assert.That(setup.lastReport, Does.Contain("폴백"));
            // 중첩된 장식물 본은 하나의 체인으로 묶여야 한다 (중복 루트 금지)
            Assert.That(setup.lastReport, Does.Contain("Accessory: 체인 1개"));
        }

        [Test]
        public void Given_GenericRig_When_Rebuilt_Then_HairUsesOnlySpringDynamics()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            setup.Rebuild();
            setup.Rebuild();

            var spring = root.GetComponentsInChildren<SpringHairDynamics>().Single();
            Assert.That(spring.Roots.Single().name, Is.EqualTo("hair_front_01"));
            Assert.That(spring.ColliderGroups, Is.Not.Empty);
            Assert.That(root.GetComponentsInChildren<VRMSpringBone>(), Is.Empty,
                "머리카락은 UniVRM 스프링 본 대신 체인 스프링을 써야 합니다.");
            Assert.That(setup.generatedCloths.SelectMany(c => c.SerializeData.rootBones)
                .Any(b => b.name.StartsWith("hair_")), Is.False);
            Assert.That(setup.generatedParts, Contains.Item(HairPart.Accessory));

            setup.ClearGenerated();
            Assert.That(root.GetComponentsInChildren<SpringHairDynamics>(), Is.Empty);
            Assert.That(root.GetComponentsInChildren<VRMSpringBoneColliderGroup>(), Is.Empty);
        }

        [Test]
        public void Given_GenericRig_When_HeadMoves_Then_SpringRotatesHair()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            setup.Setup();
            var spring = root.GetComponentsInChildren<SpringHairDynamics>().Single();
            var hair = spring.Roots.Single().GetChild(0);
            Quaternion rest = hair.localRotation;
            spring.Simulate(1f / 60f);

            spring.RestorePose();
            hair.parent.parent.position += Vector3.right * 0.03f;
            spring.Simulate(1f / 60f);

            Assert.That(Quaternion.Angle(rest, hair.localRotation), Is.GreaterThan(1f));
            spring.RestorePose();
            Assert.That(Quaternion.Angle(rest, hair.localRotation), Is.LessThan(0.01f),
                "물리 결과를 지우면 애니메이션 자세로 돌아가야 합니다.");
        }

        [Test]
        public void Given_GenericRig_When_Setup_Then_SkirtWarningReported()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            setup.Setup();

            Assert.That(setup.lastReport, Does.Contain("스커트 본"));
        }

        [Test]
        public void Given_GenericRig_When_SetupTwice_Then_Idempotent()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            setup.Setup();
            int firstColliders = setup.generatedColliders.Count;
            int firstCloths = setup.generatedCloths.Count;

            setup.Setup();

            Assert.That(setup.generatedColliders.Count, Is.EqualTo(firstColliders));
            Assert.That(setup.generatedCloths.Count, Is.EqualTo(firstCloths));
        }

        /// <summary>
        /// 완전성 판정 회귀: 스커트 본이 있는데 MeshCloth가 없으면 불완전으로
        /// 판정해야 한다 — 씬 직렬화 헤어 클로스만 유효한 플레이에서 스킵돼
        /// 런타임 전용 스커트가 영구 누락되는 사례의 재발 방지.
        /// </summary>
        [Test]
        public void Given_SkirtBonesButNoMeshCloth_Then_SetupIsIncomplete()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            var m = typeof(CharacterPhysicsSetup).GetMethod("IsSetupComplete",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.That(m, Is.Not.Null);

            Assert.That((bool)m.Invoke(setup, null), Is.False,
                "스커트 본 존재 + MeshCloth 부재 = 불완전으로 판정해야 합니다.");

            setup.autoSkirtCloth = false;
            Assert.That((bool)m.Invoke(setup, null), Is.True,
                "autoSkirtCloth 꺼짐이면 스커트 없어도 완전입니다.");
        }

        [Test]
        public void Given_NativeHair_When_Mc2ConversionSelected_Then_HairKeepsNativeSpring()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            setup.vrmConversionMode = CharacterPhysicsSetup.VrmConversionMode.ConvertToMc2;
            var native = root.AddComponent<VRMSpringBone>();
            var hair = root.transform.Find("Hips/Spine/Chest/Neck/Head/hair_front_01");
            native.RootBones.Add(hair);
            var outfit = root.AddComponent<VRMSpringBone>();
            outfit.RootBones.Add(root.transform.Find("Hips/Spine/Chest/ribbon_chain_01"));

            setup.Setup();

            Assert.That(native.enabled, Is.True);
            Assert.That(root.GetComponentsInChildren<VRMSpringBone>(), Is.EquivalentTo(new[] { native, outfit }));
            Assert.That(outfit.enabled, Is.False);
            // Transform은 자식을 열거하므로 EqualTo는 자식 구조가 같은 다른 본(리본 체인)도 같다고 판정함. 같은 객체인지로 비교함.
            Assert.That(setup.generatedCloths.SelectMany(c => c.SerializeData.rootBones),
                Has.None.SameAs(hair));
        }

        [Test]
        public void Given_MutualCollisionOff_When_Setup_Then_NoSyncPartners()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            var t = setup.tuning;
            t.useMutualCollision = false;
            setup.tuning = t;
            setup.Setup();

            foreach (var c in setup.generatedCloths)
                Assert.That(c.SerializeData.selfCollisionConstraint.syncMode,
                    Is.EqualTo(SelfCollisionConstraint.SelfCollisionMode.None),
                    $"{c.name}: 상호 충돌이 꺼져 있으면 syncMode는 None이어야 합니다.");
        }

        /// <summary>
        /// 스커트 누수 회귀: BoneClothLoop 스커트 클로스는 헤어 상호 충돌 대상이 아니다 —
        /// syncPartner로 잡히면 스커트가 머리카락에 충돌하게 된다.
        /// </summary>
        [Test]
        public void Given_GenericRig_When_Setup_Then_SkirtNotInMutualCollision()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            setup.skirtMode = CharacterPhysicsSetup.SkirtMode.BoneClothLoop;
            // 루프는 체인 루트 3개 필요 — 스커트 체인을 2개 더 추가해 총 3개로 맞춘다
            var hips = root.transform.Find("Hips");
            var sk3 = Bone("skirt_side_01", hips, new Vector3(-0.1f, 0.9f, 0));
            Bone("skirt_side_02", sk3, new Vector3(-0.12f, 0.7f, 0));
            var sk4 = Bone("skirt_back_01", hips, new Vector3(0f, 0.9f, -0.1f));
            Bone("skirt_back_02", sk4, new Vector3(0f, 0.7f, -0.12f));
            setup.Setup();

            var skirtLoop = setup.generatedCloths
                .FirstOrDefault(c => c != null && c.name == "MC2Cloth_SkirtLoop");
            Assert.That(skirtLoop, Is.Not.Null,
                "스커트 루프 클로스가 생성돼야 합니다.\n" + setup.lastReport);
            Assert.That(skirtLoop.SerializeData.selfCollisionConstraint.syncMode,
                Is.EqualTo(SelfCollisionConstraint.SelfCollisionMode.None));
            Assert.That(setup.generatedCloths
                    .Where(c => c != null)
                    .All(c => c.SerializeData.selfCollisionConstraint.syncPartner != skirtLoop),
                Is.True, "어느 클로스도 스커트 루프를 상호 충돌 상대로 지정하면 안 됩니다.");
        }

        /// <summary>
        /// 부위 마스크 회귀: 머리 측 Front 체인만 끄면 Front 스프링 본이 빠지고
        /// 신체측 Accessory 체인은 마스크 비대상이라 유지돼야 한다.
        /// </summary>
        [Test]
        public void Given_MaskExcludesFront_When_Setup_Then_FrontSkippedAccessoryKept()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            setup.hairPhysicsParts = HairPartMask.All & ~HairPartMask.Front;
            setup.Setup();

            Assert.That(root.GetComponentsInChildren<VRMSpringBone>(), Is.Empty,
                "Front 마스크가 꺼지면 앞머리 스프링 본이 없어야 합니다.\n" + setup.lastReport);
            Assert.That(setup.generatedParts, Contains.Item(HairPart.Accessory),
                "신체측 장식물 체인은 마스크 대상이 아니므로 유지돼야 합니다.\n" + setup.lastReport);
            Assert.That(setup.lastReport, Does.Contain("부위 마스크로 스킵"));
        }

        /// <summary>
        /// 부위 마스크 회귀: Tail만 켜면 머리 측 클로스가 전부 빠진다 —
        /// 트윈테일 전용 구성(레퍼런스식)의 직접 검증.
        /// </summary>
        [Test]
        public void Given_MaskTailOnly_When_Setup_Then_NoFrontHairSpring()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            setup.hairPhysicsParts = HairPartMask.Tail;
            setup.Setup();

            Assert.That(root.GetComponentsInChildren<SpringHairDynamics>(), Is.Empty);
            Assert.That(setup.generatedParts, Contains.Item(HairPart.Accessory));
        }

        /// <summary>
        /// 기본값 회귀: 마스크 미설정(All)은 기존 동작과 동일해야 한다.
        /// </summary>
        [Test]
        public void Given_DefaultMask_When_Setup_Then_HairAndAccessoriesEnabled()
        {
            var root = BuildGenericModel();
            var setup = root.AddComponent<CharacterPhysicsSetup>();
            Assert.That(setup.hairPhysicsParts, Is.EqualTo(HairPartMask.All),
                "신규 필드 기본값은 All이어야 기존 씬 동작이 보존됩니다.");
            setup.Setup();

            Assert.That(root.GetComponentsInChildren<SpringHairDynamics>().Single().name,
                Is.EqualTo(SpringHairBackend.ProductPrefix + HairPart.Front));
            Assert.That(setup.generatedParts, Contains.Item(HairPart.Accessory));
        }

        const string PronamaChanPrefabPath =
            "Assets/Plugins/VMDRecorderSample/Models/PronamaChan/PronamaChan.prefab";

        /// <summary>
        /// Phase 3 실모델 검증: PronamaChan은 Avatar 없는 Generic 리그라
        /// 이름 패턴 폴백 경로(center→Hips, *_L/*_R 측면)를 전부 통과해야 한다.
        /// </summary>
        [Test]
        public void Given_PronamaChanPrefab_When_Setup_Then_FallbackResolvesRealModel()
        {
            var prefab = UnityEditor.AssetDatabase
                .LoadAssetAtPath<GameObject>(PronamaChanPrefabPath);
            if (prefab == null)
                Assert.Ignore($"로컬 fixture가 없습니다: {PronamaChanPrefabPath}");

            var inst = Object.Instantiate(prefab);
            created.Add(inst);
            var animator = inst.GetComponentInChildren<Animator>(true);
            Assert.That(animator, Is.Not.Null);
            Assert.That(animator.isHuman, Is.False,
                "PronamaChan은 Generic 리그여야 폴백 경로 검증이 됩니다.");

            var map = NamePatternBoneResolver.Resolve(animator.transform);
            Assert.That(map.ContainsKey(HumanBodyBones.Head), Is.True,
                "이름 패턴으로 Head를 해석해야 합니다.");
            Assert.That(map.ContainsKey(HumanBodyBones.Hips), Is.True,
                "이름 패턴으로 Hips(center/lower_body)를 해석해야 합니다.");
            Assert.That(map.ContainsKey(HumanBodyBones.LeftUpperArm), Is.True,
                "arm_L 계열 이름으로 좌측 상완을 해석해야 합니다.");

            var setup = inst.AddComponent<CharacterPhysicsSetup>();
            setup.Setup();

            Assert.That(setup.generatedColliders.Count, Is.GreaterThanOrEqualTo(4),
                "실모델에서 최소 상체 콜라이더가 생성되어야 합니다.\n" + setup.lastReport);
            Assert.That(inst.GetComponentsInChildren<SpringHairDynamics>().Length, Is.GreaterThanOrEqualTo(1),
                "실모델 머리카락에 스프링이 생성되어야 합니다.\n" + setup.lastReport);
        }
    }
}
