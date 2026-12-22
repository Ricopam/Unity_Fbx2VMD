using FbxMotion.FBXImporter;
using NUnit.Framework;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidHandPushoutTests
    {
        private const string ModelPath = "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";

        [Test]
        public void Given_SingleFramePenetration_When_BuildingTrack_Then_RampsInAndOutWithoutJump()
        {
            var raw = new Vector3[60];
            raw[30] = new Vector3(0f, 0f, 0.03f);
            HumanoidHandPushoutTrack track = HumanoidHandPushoutTrack.Build(raw);
            Assert.That(track.Sample(30).z, Is.GreaterThan(0.02f), "관통 프레임은 대부분 밀어냄");
            float maximumStep = 0f;
            for (int frame = 1; frame < raw.Length; frame++)
                maximumStep = Mathf.Max(maximumStep, (track.Sample(frame) - track.Sample(frame - 1)).magnitude);
            Assert.That(maximumStep, Is.LessThanOrEqualTo(0.0081f), "한 프레임 관통이 손 순간이동으로 바뀌면 안 됨");
            Assert.That(track.Sample(10), Is.EqualTo(Vector3.zero), "먼 프레임은 그대로 둠");
        }

        [Test]
        public void Given_FrameBeyondClipEnd_When_Sampling_Then_HoldsLastPush()
        {
            // 재생 시각 × 프레임 속도의 반올림으로 마지막 프레임을 넘어도 손이 다시 파묻히면 안 됨.
            var raw = new Vector3[30];
            for (int frame = 0; frame < raw.Length; frame++) raw[frame] = new Vector3(0f, 0.02f, 0f);
            HumanoidHandPushoutTrack track = HumanoidHandPushoutTrack.Build(raw);
            Assert.That(track.Sample(29.4f), Is.EqualTo(track.Sample(29f)));
            Assert.That(track.Sample(-0.5f), Is.EqualTo(track.Sample(0f)));
            Assert.That(track.Sample(float.NaN), Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void Given_SuddenLargePushOrFlip_When_BuildingTrack_Then_ChangesAtMostLimitPerFrame()
        {
            // 큰 관통이 갑자기 시작되거나 방향이 돌아도 프레임당 8mm 이내로만 바뀌어야 함.
            var raw = new Vector3[80];
            for (int frame = 30; frame < 50; frame++) raw[frame] = new Vector3(0f, 0f, 0.08f);
            for (int frame = 50; frame < 60; frame++) raw[frame] = new Vector3(0.08f, 0f, 0f);
            HumanoidHandPushoutTrack track = HumanoidHandPushoutTrack.Build(raw);
            for (int frame = 1; frame < raw.Length; frame++)
                Assert.That((track.Sample(frame) - track.Sample(frame - 1)).magnitude, Is.LessThanOrEqualTo(0.0081f), $"프레임 {frame}");
            Assert.That(track.Sample(40).z, Is.GreaterThan(0.07f), "긴 관통 구간 안쪽은 다 밀어냄");
            // 관통 시작 프레임에 거의 다 밀어야 함(변화 상한 때문에 늦게 따라가며 파묻힌 채 보이지 않게 미리 밀기 시작).
            Assert.That(track.Sample(30).magnitude, Is.GreaterThan(0.07f));
            Assert.That(track.Sample(25).magnitude, Is.GreaterThan(0.03f), "큰 관통 앞에서 미리 밀기 시작함");
        }

        [Test]
        public void Given_CeilingInsidePushWindow_When_BuildingTrack_Then_StaysUnderCeilingAndChangesAtMostLimitPerFrame()
        {
            // 소매 날개 접힘 상한: 40프레임은 10mm까지만 허용. 이웃의 큰 값을 끌어와도 넘지 않고, 천장 앞뒤로 서서히 풀림.
            var raw = new Vector3[80];
            for (int frame = 30; frame < 50; frame++) raw[frame] = new Vector3(0f, 0f, 0.08f);
            var ceilings = new float[80];
            for (int frame = 0; frame < ceilings.Length; frame++) ceilings[frame] = float.PositiveInfinity;
            ceilings[40] = 0.01f;
            HumanoidHandPushoutTrack track = HumanoidHandPushoutTrack.Build(raw, ceilings);
            Assert.That(track.Sample(40).magnitude, Is.LessThanOrEqualTo(0.0101f));
            Assert.That(track.Sample(41).magnitude, Is.LessThanOrEqualTo(0.0181f), "천장은 프레임당 8mm씩만 풀림");
            for (int frame = 1; frame < raw.Length; frame++)
                Assert.That((track.Sample(frame) - track.Sample(frame - 1)).magnitude, Is.LessThanOrEqualTo(0.0081f), $"프레임 {frame}");
            Assert.That(track.Sample(32).z, Is.GreaterThan(0.07f), "천장에서 먼 프레임은 그대로 밀어냄");
        }

        [Test]
        public void Given_NoPenetration_When_BuildingTrack_Then_ReturnsNull()
        {
            Assert.That(HumanoidHandPushoutTrack.Build(new Vector3[20]), Is.Null);
            Assert.That(HumanoidHandPushoutTrack.Build(null), Is.Null);
        }

        [Test]
        public void Given_OppositeOutlierFrame_When_BuildingTrack_Then_KeepsNeighbourDirection()
        {
            // 깊은 관통에서 반대편 면을 잡은 한 프레임이 방향을 뒤집지 않아야 함.
            var raw = new Vector3[40];
            for (int frame = 10; frame < 30; frame++) raw[frame] = new Vector3(0f, 0f, 0.02f);
            raw[20] = new Vector3(0f, 0f, -0.05f);
            Vector3 push = HumanoidHandPushoutTrack.Build(raw).Sample(20);
            Assert.That(push.z, Is.GreaterThan(0.015f));
        }

        [Test]
        public void Given_ReachablePush_When_SolvingArm_Then_MovesWristAndKeepsHandRotation()
        {
            var root = new GameObject("arm");
            try
            {
                Transform upper = CreateChild(root.transform, Vector3.zero);
                Transform lower = CreateChild(upper, new Vector3(0.25f, 0f, 0f));
                Transform hand = CreateChild(lower, new Vector3(0.1f, -0.2f, 0f));
                hand.rotation = Quaternion.Euler(10f, 20f, 30f);
                Quaternion handRotation = hand.rotation;
                Vector3 target = hand.position + new Vector3(0f, 0f, 0.03f);
                Assert.That(HumanoidArmPushoutSolver.TryApply(upper, lower, hand, new Vector3(0f, 0f, 0.03f)), Is.True);
                Assert.That(Vector3.Distance(hand.position, target), Is.LessThan(0.001f));
                Assert.That(Quaternion.Angle(hand.rotation, handRotation), Is.LessThan(0.01f));

                float armLength = Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, hand.position);
                Assert.That(HumanoidArmPushoutSolver.TryApply(upper, lower, hand, new Vector3(1f, 0f, 0f)), Is.True,
                    "팔 길이 밖 목표는 닿는 거리까지만 옮김(적용·미적용 갈림 방지)");
                Assert.That(Vector3.Distance(upper.position, hand.position), Is.LessThan(armLength));
                Assert.That(Quaternion.Angle(hand.rotation, handRotation), Is.LessThan(0.01f));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Given_HandInsideChest_When_Measuring_Then_PushesOutOnlyWhenPenetrating()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (asset == null) Assert.Ignore($"테스트 모델이 없음: {ModelPath}");
            GameObject model = Object.Instantiate(asset);
            try
            {
                Animator animator = model.GetComponentInChildren<Animator>(true);
                HumanoidHandContactField field = HumanoidHandContactField.TryCreate(animator);
                Assert.That(field, Is.Not.Null);
                Assert.That(field.MeasurePush(true, out _), Is.EqualTo(Vector3.zero), "기본 자세의 손은 몸에 파묻히지 않음");

                Transform hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                Transform chest = animator.GetBoneTransform(HumanBodyBones.Chest);
                hand.position = chest.position;
                Vector3 push = field.MeasurePush(true, out float depth);
                Assert.That(depth, Is.GreaterThan(0.003f));
                Assert.That(push.magnitude, Is.EqualTo(depth + HumanoidHandContactField.SurfaceClearanceMeters).Within(1e-4f));
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
        }

        [Test]
        public void Given_HelperBonesUnderHips_When_Resolving_Then_ClothHemStaysBodyAndLegDeformBecomesLimb()
        {
            // 골반 아래 상의 밑단 본은 몸 표면(손이 밑단 안으로 들어가는 회귀), 허벅지와 같은 자리의 다리 변형 본은 다리.
            var root = new GameObject("rig");
            try
            {
                Transform hips = CreateChild(root.transform, new Vector3(0f, 1f, 0f));
                Transform upperLeg = CreateChild(hips, new Vector3(0.1f, -0.08f, 0f));
                Transform hem = CreateChild(hips, new Vector3(0.12f, -0.02f, 0.08f));
                Transform legDeform = CreateChild(hips, new Vector3(0.1f, -0.08f, 0.002f));
                var bones = new[] { hips, upperLeg, hem, legDeform };
                var bindposes = System.Array.ConvertAll(bones, bone => bone.worldToLocalMatrix);
                var parts = new System.Collections.Generic.Dictionary<Transform, HumanoidContactPart>
                {
                    [hips] = HumanoidContactPart.Body,
                    [upperLeg] = HumanoidContactPart.Leg,
                };
                HumanoidContactPart[] result = HumanoidContactBodyParts.Resolve(bones, bindposes, parts);
                Assert.That(result[2], Is.EqualTo(HumanoidContactPart.Body), "상의·치마 밑단 본은 몸통 표면");
                Assert.That(result[3], Is.EqualTo(HumanoidContactPart.Leg), "허벅지와 겹친 다리 변형 본은 다리");

                // 골반이 이 메시 본 목록에 없어도(옷이 별도 메시) 밑단은 몸통으로 남아야 함.
                var clothBones = new[] { upperLeg, hem };
                var clothBindposes = System.Array.ConvertAll(clothBones, bone => bone.worldToLocalMatrix);
                HumanoidContactPart[] cloth = HumanoidContactBodyParts.Resolve(clothBones, clothBindposes, parts);
                Assert.That(cloth[1], Is.EqualTo(HumanoidContactPart.Body));
                Assert.That(HumanoidContactBodyParts.Resolve(new[] { hem }, new[] { hem.worldToLocalMatrix }, parts)[0],
                    Is.EqualTo(HumanoidContactPart.None), "Humanoid 본이 없는 별도 메시는 판정에서 뺌");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Given_PointBehindSurface_When_FindingNearest_Then_ReportsDepthAlongNormalOnlyWithinReach()
        {
            // 법선 +Z 표면 뒤 10mm 점은 깊이 10mm, 앞쪽 점은 음수, 탐색 거리 밖은 판정 없음.
            HumanoidContactSurfaceGrid grid = Plane(0f, Vector3.forward);
            Assert.That(grid.TryFindNearest(new Vector3(0.001f, 0f, -0.01f), out HumanoidContactHit hit), Is.True);
            Assert.That(hit.DepthOf(new Vector3(0.001f, 0f, -0.01f)), Is.EqualTo(0.01f).Within(1e-5f));
            Assert.That(grid.TryFindNearest(new Vector3(0f, 0f, 0.01f), out HumanoidContactHit front), Is.True);
            Assert.That(front.DepthOf(new Vector3(0f, 0f, 0.01f)), Is.LessThan(0f));
            Assert.That(grid.TryFindNearest(new Vector3(0f, 0f, -0.1f), out _), Is.False);
            grid.Clear();
            Assert.That(grid.TryFindNearest(Vector3.zero, out _), Is.False, "비운 뒤에는 후보 없음");
        }

        [Test]
        public void Given_ScatteredSurface_When_FindingNearest_Then_MatchesExhaustiveSearch()
        {
            // 격자 탐색은 전수 탐색과 같은 정점을 골라야 함. 비우고 다른 위치·크기로 다시 채워도 이전 내용이 남지 않아야 함.
            // 마지막 묶음은 격자 주기(1.28m)보다 넓게 퍼져 서로 다른 칸이 같은 자리에 접히는 경우를 봄.
            const float reach = 0.04f;
            var random = new System.Random(7);
            var grid = new HumanoidContactSurfaceGrid(reach);
            var rounds = new[] { (center: Vector3.zero, extent: 0.15f), (center: new Vector3(1f, 2f, -3f), extent: 0.08f), (center: new Vector3(-2f, 0f, 1f), extent: 4f) };
            foreach (var round in rounds)
            {
                grid.Clear();
                var points = new List<Vector3>();
                for (int i = 0; i < 3000; i++)
                {
                    points.Add(round.center + RandomOffset(random, round.extent));
                    // 법선 x에 번호를 실어 어느 정점을 골랐는지 확인함.
                    grid.Add(points[i], new Vector3(i, 0f, 0f));
                }
                for (int q = 0; q < 500; q++)
                {
                    // 절반은 정점 근처에서 물어 넓게 퍼진 묶음에서도 찾는 경우가 나오게 함.
                    Vector3 query = q % 2 == 0
                        ? round.center + RandomOffset(random, round.extent + 0.05f)
                        : points[random.Next(points.Count)] + RandomOffset(random, 0.03f);
                    int expected = -1;
                    float expectedDistance = reach * reach;
                    for (int i = 0; i < points.Count; i++)
                    {
                        float distance = (points[i] - query).sqrMagnitude;
                        if (distance < expectedDistance) { expectedDistance = distance; expected = i; }
                    }
                    bool found = grid.TryFindNearest(query, out HumanoidContactHit hit);
                    Assert.That(found, Is.EqualTo(expected >= 0), $"질의 {q}");
                    if (!found) continue;
                    Assert.That((int)hit.Normal.x, Is.EqualTo(expected), $"질의 {q}");
                    Assert.That(hit.SquaredDistance, Is.EqualTo(expectedDistance), $"질의 {q}");
                }
            }
        }

        [Test]
        public void Given_SearchedGrid_When_AddingCloserPoint_Then_NextSearchFindsIt()
        {
            // 질의 뒤에 넣은 정점도 다음 질의에 반영돼야 함(칸 묶음을 다시 만듦).
            var grid = new HumanoidContactSurfaceGrid(0.04f);
            grid.Add(new Vector3(0.03f, 0f, 0f), Vector3.up);
            Assert.That(grid.TryFindNearest(Vector3.zero, out HumanoidContactHit first), Is.True);
            Assert.That(first.Normal, Is.EqualTo(Vector3.up));
            grid.Add(new Vector3(0.01f, 0f, 0f), Vector3.right);
            Assert.That(grid.TryFindNearest(Vector3.zero, out HumanoidContactHit second), Is.True);
            Assert.That(second.Normal, Is.EqualTo(Vector3.right));
        }

        [Test]
        public void Given_DuplicatePositions_When_FindingNearest_Then_FirstAddedWins()
        {
            // UV 경계처럼 위치가 같은 정점은 먼저 넣은 쪽 법선을 씀. 순서가 바뀌면 준비 결과와 캐시 키가 달라짐.
            var grid = new HumanoidContactSurfaceGrid(0.04f);
            grid.Add(Vector3.zero, Vector3.up);
            grid.Add(Vector3.zero, Vector3.right);
            Assert.That(grid.TryFindNearest(new Vector3(0.001f, 0.002f, 0.003f), out HumanoidContactHit hit), Is.True);
            Assert.That(hit.Normal, Is.EqualTo(Vector3.up));
        }

        [Test]
        public void Given_HandInGapUnderHem_When_ResolvingLayers_Then_UsesClothDepth()
        {
            // 피부(z=0) 바깥 12mm, 피부를 덮은 옷 밑단(z=30mm) 안쪽 손 → 옷 바깥으로 밀 깊이 18mm(2026-12-01 밑단 묻힘 회귀).
            Vector3 point = new Vector3(0f, 0f, 0.012f);
            Resolve(point, Plane(0f, Vector3.forward), Plane(0.03f, Vector3.forward), out float depth, out Vector3 normal);
            Assert.That(depth, Is.EqualTo(0.018f).Within(1e-4f));
            Assert.That(normal, Is.EqualTo(Vector3.forward));
        }

        [Test]
        public void Given_NoCoveringSkinOrOppositeCloth_When_ResolvingLayers_Then_KeepsNearestDepth()
        {
            Vector3 point = new Vector3(0f, 0f, 0.012f);
            // 피부 없이 옷만 있으면(밑단 아래 허벅지) 최근접 기준만 씀.
            Assert.That(HumanoidContactSurface.TryResolveLayeredDepth(point, false, default, true,
                Hit(Plane(0.03f, Vector3.forward), point), out float clothOnly, out _), Is.True);
            Assert.That(clothOnly, Is.EqualTo(0.018f).Within(1e-4f), "옷만 있으면 옷이 최근접");
            // 옷이 피부와 다른 방향(가장자리·매듭 장식)이면 옷 깊이로 밀지 않음.
            Resolve(point, Plane(0f, Vector3.forward), Plane(0.03f, Vector3.up), out float sideways, out _);
            Assert.That(sideways, Is.LessThan(0f));
            // 피부 안쪽으로 들어간 손은 그대로 피부 깊이.
            Resolve(new Vector3(0f, 0f, -0.01f), Plane(0f, Vector3.forward), Plane(0.02f, Vector3.forward), out float inside, out _);
            Assert.That(inside, Is.EqualTo(0.01f).Within(1e-4f));
            // 옷 가장자리 아래로 비스듬히 벗어난 점(밑단 아래)은 덮이지 않았으므로 밀지 않음.
            Vector3 belowEdge = new Vector3(0f, -0.04f, 0.02f);
            Resolve(belowEdge, Plane(0f, Vector3.forward), Plane(0.03f, Vector3.forward), out float edge, out _);
            Assert.That(edge, Is.LessThan(0f));
        }

        [Test]
        public void Given_HumanoidModel_When_MappingParts_Then_SeparatesLegsFromArms()
        {
            // 손이 빠져나올 표면에 다리는 넣고 팔은 넣지 않으려면 팔·다리가 다른 부위여야 함.
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (asset == null) Assert.Ignore($"테스트 모델이 없음: {ModelPath}");
            GameObject model = Object.Instantiate(asset);
            try
            {
                Animator animator = model.GetComponentInChildren<Animator>(true);
                var parts = HumanoidContactBodyParts.Map(animator);
                Assert.That(parts[animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg)], Is.EqualTo(HumanoidContactPart.Leg));
                Assert.That(parts[animator.GetBoneTransform(HumanBodyBones.RightFoot)], Is.EqualTo(HumanoidContactPart.Leg));
                Assert.That(parts[animator.GetBoneTransform(HumanBodyBones.RightLowerArm)], Is.EqualTo(HumanoidContactPart.Arm));
                Assert.That(parts[animator.GetBoneTransform(HumanBodyBones.Spine)], Is.EqualTo(HumanoidContactPart.Body));
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
        }

        [Test]
        public void Given_MaterialNames_When_ResolvingExclusion_Then_KeepsPelvisFollowingSkirtParts()
        {
            // 머리카락은 늘 빼고, 치마는 몸통 본(골반) 지배 정점만 남김(허리띠·끈은 손이 파고들지 않게 몸 표면으로 둠).
            Assert.That(HumanoidContactVertices.ExclusionOf("18.hair01"), Is.EqualTo(HumanoidContactVertices.MaterialExclusion.Always));
            Assert.That(HumanoidContactVertices.ExclusionOf("33.skirt01"), Is.EqualTo(HumanoidContactVertices.MaterialExclusion.UnlessBodyBone));
            Assert.That(HumanoidContactVertices.ExclusionOf("39.Skirt-L"), Is.EqualTo(HumanoidContactVertices.MaterialExclusion.UnlessBodyBone));
            Assert.That(HumanoidContactVertices.ExclusionOf("46.clothes01"), Is.EqualTo(HumanoidContactVertices.MaterialExclusion.None));
        }

        private static Vector3 RandomOffset(System.Random random, float extent) => new Vector3(
            (float)(random.NextDouble() * 2 - 1) * extent,
            (float)(random.NextDouble() * 2 - 1) * extent,
            (float)(random.NextDouble() * 2 - 1) * extent);

        private static HumanoidContactSurfaceGrid Plane(float z, Vector3 normal)
        {
            var grid = new HumanoidContactSurfaceGrid(0.04f);
            for (int x = -5; x <= 5; x++)
            for (int y = -5; y <= 5; y++)
                grid.Add(new Vector3(x * 0.005f, y * 0.005f, z), normal);
            return grid;
        }

        private static HumanoidContactHit Hit(HumanoidContactSurfaceGrid grid, Vector3 point)
        {
            Assert.That(grid.TryFindNearest(point, out HumanoidContactHit hit), Is.True);
            return hit;
        }

        private static void Resolve(Vector3 point, HumanoidContactSurfaceGrid skin, HumanoidContactSurfaceGrid cloth,
            out float depth, out Vector3 normal)
        {
            Assert.That(HumanoidContactSurface.TryResolveLayeredDepth(point, true, Hit(skin, point), true, Hit(cloth, point),
                out depth, out normal), Is.True);
        }

        private static Transform CreateChild(Transform parent, Vector3 offset)
        {
            var child = new GameObject("bone").transform;
            child.SetParent(parent, false);
            child.position = parent.position + offset;
            return child;
        }
    }
}
