using Fbx2Vmd.FBXImporter;
using NUnit.Framework;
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

        private static Transform CreateChild(Transform parent, Vector3 offset)
        {
            var child = new GameObject("bone").transform;
            child.SetParent(parent, false);
            child.position = parent.position + offset;
            return child;
        }
    }
}
