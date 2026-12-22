using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidFingerConformTests
    {
        private const string ModelPath = "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
        private static readonly Vector3 PalmDown = Vector3.down;

        [Test]
        public void Given_NeighborFrameForbidsExtending_When_BuildingTrack_Then_ExtensionStaysWithinLimit()
        {
            var raw = new float[60];
            var limits = new float[60];
            for (int frame = 0; frame < 60; frame++) limits[frame] = float.NegativeInfinity;
            for (int frame = 20; frame <= 30; frame += 2) raw[frame] = -30f;
            limits[34] = 0f;
            HumanoidFingerCurlTrack unlimited = HumanoidFingerCurlTrack.Build(raw);
            HumanoidFingerCurlTrack limited = HumanoidFingerCurlTrack.Build(raw, limits);
            Assert.That(unlimited.Sample(34), Is.LessThan(-5f), "한계가 없으면 펴기가 이웃 프레임으로 번짐");
            Assert.That(limited.Sample(34), Is.EqualTo(0f).Within(0.01f), "펴면 안 되는 프레임에서는 펴지 않음");
            Assert.That(limited.Sample(22), Is.LessThan(-20f), "한계에서 먼 프레임의 펴기는 유지함");
            limits[34] = float.NegativeInfinity;
            limits[26] = -12f;
            Assert.That(HumanoidFingerCurlTrack.Build(raw, limits).Sample(26), Is.EqualTo(-12f).Within(0.01f), "한계 각도까지만 폄");
        }

        [Test]
        public void Given_SingleFrameCurl_When_BuildingTrack_Then_RampsWithoutJump()
        {
            // 프레임별 풀이는 접촉 경계에서 수십 도씩 튀므로 궤적은 프레임당 6도 이내로만 바뀌어야 함.
            var raw = new float[80];
            for (int frame = 30; frame < 50; frame++) raw[frame] = -40f;
            HumanoidFingerCurlTrack track = HumanoidFingerCurlTrack.Build(raw);
            for (int frame = 1; frame < raw.Length; frame++)
                Assert.That(Mathf.Abs(track.Sample(frame) - track.Sample(frame - 1)), Is.LessThanOrEqualTo(6.01f), $"프레임 {frame}");
            Assert.That(track.Sample(40), Is.LessThan(-38f), "긴 접촉 구간 안쪽은 다 적용함");
            Assert.That(track.Sample(10), Is.EqualTo(0f).Within(0.01f), "먼 프레임은 그대로 둠");
        }

        [Test]
        public void Given_OnlyMeasuredFramesFilled_When_BuildingTrack_Then_SkippedFramesFollowNeighbours()
        {
            // 준비는 측정 간격마다만 재므로 건너뛴 프레임이 0으로 남아 궤적이 톱니가 되면 안 됨.
            var raw = new float[61];
            for (int frame = 0; frame < raw.Length; frame += HumanoidFingerCurlTrack.MeasureFrameStride) raw[frame] = 20f;
            HumanoidFingerCurlTrack track = HumanoidFingerCurlTrack.Build(raw);
            for (int frame = 0; frame < raw.Length; frame++)
                Assert.That(track.Sample(frame), Is.EqualTo(20f).Within(0.01f), $"프레임 {frame}");
        }

        [Test]
        public void Given_NoCurlOrOutOfRangeFrame_When_UsingTrack_Then_ReturnsNullOrHoldsEnds()
        {
            Assert.That(HumanoidFingerCurlTrack.Build(new float[30]), Is.Null);
            var raw = new float[30];
            for (int frame = 0; frame < raw.Length; frame++) raw[frame] = frame;
            HumanoidFingerCurlTrack track = HumanoidFingerCurlTrack.Build(raw);
            Assert.That(track.Sample(28f), Is.Not.EqualTo(track.Sample(29f)), "값이 프레임마다 달라야 끝 고정을 검증함");
            Assert.That(track.Sample(29.4f), Is.EqualTo(track.Sample(29f)));
            Assert.That(track.Sample(-0.5f), Is.EqualTo(track.Sample(0f)));
            Assert.That(track.Sample(float.NaN), Is.EqualTo(0f));
        }

        [Test]
        public void Given_SingleMeasuredFrameExtension_When_BuildingTrack_Then_KeepsMostOfThePeak()
        {
            // 측정 프레임 하나뿐인 짧은 접촉도 평활로 깎여 손가락이 잠긴 채 남으면 안 됨.
            var raw = new float[60];
            raw[20] = -30f;
            HumanoidFingerCurlTrack track = HumanoidFingerCurlTrack.Build(raw);
            Assert.That(track.Sample(20), Is.LessThan(-20f));
            Assert.That(track.Sample(40), Is.EqualTo(0f).Within(0.01f), "먼 프레임은 그대로 둠");
        }

        [Test]
        public void Given_CurlNextToSmallerCurls_When_BuildingTrack_Then_NeighboursAreNotOverBent()
        {
            // 굽힘은 그 프레임 손 위치에서 표면 직전까지의 값이라, 더 가까운 이웃 프레임으로 번지면 손끝이 표면을 넘음.
            var raw = new float[60];
            for (int frame = 0; frame < raw.Length; frame++) raw[frame] = 6f;
            raw[20] = 30f;
            HumanoidFingerCurlTrack track = HumanoidFingerCurlTrack.Build(raw);
            for (int frame = 0; frame < raw.Length; frame++)
                Assert.That(track.Sample(frame), Is.LessThanOrEqualTo(6.01f), $"프레임 {frame}");
        }

        [Test]
        public void Given_PalmPushStepAtLimits_When_Limiting_Then_CutsToRemainingBudgetInsteadOfDropping()
        {
            Vector3 up = Vector3.up;
            // 상한과 같은 크기의 걸음은 부동소수 오차로 넘어도 버리지 않음.
            Assert.That(HumanoidMotionPlaybackController.LimitPalmPushStep(Vector3.zero, Vector3.zero, up * 0.0150001f).magnitude,
                Is.EqualTo(0.015f).Within(1e-6f));
            // 10mm 뒤 6mm는 남은 5mm만.
            Assert.That(HumanoidMotionPlaybackController.LimitPalmPushStep(Vector3.zero, up * 0.010f, up * 0.006f).magnitude,
                Is.EqualTo(0.005f).Within(1e-6f));
            // 손 밀기 70mm 뒤 12mm는 전체 상한 80mm까지 10mm만.
            Assert.That(HumanoidMotionPlaybackController.LimitPalmPushStep(up * 0.070f, Vector3.zero, up * 0.012f).magnitude,
                Is.EqualTo(0.010f).Within(1e-6f));
            // 예산이 남지 않으면 0.
            Assert.That(HumanoidMotionPlaybackController.LimitPalmPushStep(up * 0.080f, Vector3.zero, up * 0.004f), Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void Given_StrideMeasuredPushes_When_FillingSkippedFrames_Then_InterpolatesAndHoldsTail()
        {
            var measured = new Vector3[6];
            measured[2] = new Vector3(2f, 0f, 0f);
            measured[4] = new Vector3(4f, 0f, 0f);
            Vector3[] filled = HumanoidMotionPlaybackController.FillSkippedFrames(measured, 2);
            Assert.That(filled[1].x, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(filled[3].x, Is.EqualTo(3f).Within(1e-5f));
            Assert.That(filled[5].x, Is.EqualTo(4f).Within(1e-5f), "끝에 남는 프레임은 마지막 측정값");
        }

        [Test]
        public void Given_HandAndPalmTracks_When_Summing_Then_AddsPerFrameAndKeepsLoneTrack()
        {
            var hand = new Vector3[40];
            var palm = new Vector3[40];
            for (int frame = 0; frame < hand.Length; frame++)
            {
                hand[frame] = new Vector3(0.02f, 0f, 0f);
                palm[frame] = new Vector3(0f, 0.004f, 0f);
            }
            HumanoidHandPushoutTrack handTrack = HumanoidHandPushoutTrack.Build(hand);
            HumanoidHandPushoutTrack palmTrack = HumanoidHandPushoutTrack.Build(palm);
            Vector3 sum = HumanoidHandPushoutTrack.Sum(handTrack, palmTrack, 0.08f).Sample(20f);
            Assert.That(sum.x, Is.EqualTo(0.02f).Within(1e-5f));
            Assert.That(sum.y, Is.EqualTo(0.004f).Within(1e-5f));
            Assert.That(HumanoidHandPushoutTrack.Sum(handTrack, palmTrack, 0.01f).Sample(20f).magnitude, Is.EqualTo(0.01f).Within(1e-5f), "합이 상한을 넘으면 상한까지만");
            Assert.That(HumanoidHandPushoutTrack.Sum(handTrack, null, 0.08f), Is.SameAs(handTrack));
            Assert.That(HumanoidHandPushoutTrack.Sum(null, palmTrack, 0.08f), Is.SameAs(palmTrack));
            Assert.That(HumanoidHandPushoutTrack.Sum(null, null, 0.08f), Is.Null);
        }

        [Test]
        public void Given_ExtensionGainVersusTipTravel_When_Judging_Then_OnlyEfficientExtensionIsWorthwhile()
        {
            // 마디 길이 5cm를 36도 펴면 끝이 약 31mm 움직임.
            Assert.That(HumanoidFingerConform.IsExtensionWorthwhile(0.0023f, -36f, 0.05f), Is.False, "많이 펴도 2.3mm만 빠지면 펴지 않음");
            Assert.That(HumanoidFingerConform.IsExtensionWorthwhile(0.005f, -36f, 0.05f), Is.True, "같은 각도로 5mm 빠지면 폄");
            Assert.That(HumanoidFingerConform.IsExtensionWorthwhile(0.0023f, -6f, 0.05f), Is.True, "6도 펴서 2.3mm 빠지면 폄");
            Assert.That(HumanoidFingerConform.IsExtensionWorthwhile(0.023f, -36f, 0.5f), Is.False, "열 배 큰 모델에서도 같은 비율로 판정함");
            Assert.That(HumanoidFingerConform.IsExtensionWorthwhile(-0.001f, -12f, 0.05f), Is.False, "더 깊어지는 펴기는 하지 않음");
        }

        [Test]
        public void Given_DepthAfterThumbCurl_When_ComparingWithUntouched_Then_OnlyDeeperInsideClearanceCounts()
        {
            Assert.That(HumanoidFingerConform.IsDeeperThanUntouched(0.0017f, 0.0088f), Is.True, "잠긴 엄지가 더 깊어지면 막음");
            Assert.That(HumanoidFingerConform.IsDeeperThanUntouched(-0.0042f, 0.0024f), Is.True, "밖에 있던 엄지가 안으로 들어가면 막음");
            Assert.That(HumanoidFingerConform.IsDeeperThanUntouched(0.008f, -0.002f), Is.False, "빠지는 펴기는 둠");
            Assert.That(HumanoidFingerConform.IsDeeperThanUntouched(-0.03f, -0.01f), Is.False, "목표 거리 밖에서 가까워지는 것은 둠");
            Assert.That(HumanoidFingerConform.IsDeeperThanUntouched(0.002f, 0.0023f), Is.False, "측정 오차 수준의 차이는 둠");
            Assert.That(HumanoidFingerConform.IsDeeperThanUntouched(float.NegativeInfinity, 0.001f), Is.True, "표면 후보가 없던 엄지가 안으로 들어가면 막음");
        }

        [Test]
        public void Given_OnlyOneFingerSearched_When_Coupling_Then_FarFingersDoNotReduceItsExtension()
        {
            // 멀리 뜬 손가락이 0으로 평균에 들어가면 잠긴 한 손가락의 펴기가 12도 제한에 깎임.
            var curls = new[] { -40f, 0f, 0f, 0f };
            HumanoidFingerConform.CoupleCurls(curls, new[] { true, false, false, false });
            Assert.That(curls[0], Is.EqualTo(-40f).Within(0.001f));
        }

        [Test]
        public void Given_OneFingerFarFromOthers_When_Coupling_Then_StaysWithinSpreadOfMeanAndFarFingerIsZero()
        {
            // 한 손가락만 크게 펴면 부채꼴로 어긋나므로 평균에서 12도 이내로 묶음.
            var curls = new[] { -40f, 0f, 0f, 0f };
            HumanoidFingerConform.CoupleCurls(curls, new[] { true, true, true, true });
            Assert.That(curls[0], Is.EqualTo(-22f).Within(0.001f));
            Assert.That(curls[1], Is.EqualTo(0f).Within(0.001f));

            var partial = new[] { -30f, -30f, 25f, -30f };
            HumanoidFingerConform.CoupleCurls(partial, new[] { true, true, false, true });
            Assert.That(partial[2], Is.EqualTo(0f), "표면에서 먼 손가락은 건드리지 않음");
            Assert.That(partial[0], Is.EqualTo(-30f).Within(0.001f), "먼 손가락은 평균에 넣지 않음");
        }

        [Test]
        public void Given_StraightFinger_When_Curling_Then_BendsTowardPalmAndZeroKeepsPose()
        {
            Transform[] chain = CreateStraightFinger(out GameObject root);
            try
            {
                Vector3 tipBefore = chain[2].position;
                HumanoidFingerConform.ApplyCurl(chain, PalmDown, 0f);
                Assert.That(chain[2].position, Is.EqualTo(tipBefore));
                HumanoidFingerConform.ApplyCurl(chain, PalmDown, 30f);
                Assert.That(chain[2].position.y, Is.LessThan(tipBefore.y - 0.005f), "양수는 손바닥 쪽으로 굽힘");
                Assert.That(Flex(chain[0], chain[1], chain[2]), Is.GreaterThan(20f), "굽힐 때는 둘째 마디가 주로 움직임");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Given_ExtremeRequests_When_Curling_Then_StaysInsideJointLimits()
        {
            Transform[] chain = CreateStraightFinger(out GameObject root);
            try
            {
                // 과하게 펴도 첫 마디는 손등 쪽 20도까지만, 둘째 마디는 역으로 꺾이지 않아야 함.
                HumanoidFingerConform.ApplyCurl(chain, PalmDown, -200f);
                Vector3 proximal = (chain[1].position - chain[0].position).normalized;
                Assert.That(Vector3.Angle(Vector3.right, proximal), Is.LessThanOrEqualTo(20.1f));
                Assert.That(proximal.y, Is.GreaterThan(0f), "음수는 손등 쪽");
                Assert.That(Flex(chain[0], chain[1], chain[2]), Is.EqualTo(0f).Within(0.1f));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }

            chain = CreateStraightFinger(out root);
            try
            {
                HumanoidFingerConform.ApplyCurl(chain, PalmDown, 400f);
                Vector3 proximal = (chain[1].position - chain[0].position).normalized;
                Assert.That(Vector3.Angle(Vector3.right, proximal), Is.LessThanOrEqualTo(90.1f));
                Assert.That(Flex(chain[0], chain[1], chain[2]), Is.EqualTo(110f).Within(0.5f), "둘째 마디는 110도에서 멈춤");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Given_MirroredHands_When_ResolvingPalmNormal_Then_BothPointToSamePalmSide()
        {
            var root = new GameObject("hands");
            try
            {
                Transform left = Child(root.transform, Vector3.zero), right = Child(root.transform, Vector3.zero);
                // 팔을 벌린 기본 자세: 왼손은 -X, 오른손은 +X로 뻗고 검지가 앞(+Z). 손바닥은 둘 다 아래를 봄.
                Vector3 leftNormal = HumanoidFingerConform.PalmNormal(left,
                    Child(left, new Vector3(-1f, 0f, 0.5f)), Child(left, new Vector3(-1f, 0f, -0.5f)), false);
                Vector3 rightNormal = HumanoidFingerConform.PalmNormal(right,
                    Child(right, new Vector3(1f, 0f, 0.5f)), Child(right, new Vector3(1f, 0f, -0.5f)), true);
                Assert.That(Vector3.Dot(leftNormal, Vector3.down), Is.GreaterThan(0.999f));
                Assert.That(Vector3.Dot(rightNormal, Vector3.down), Is.GreaterThan(0.999f));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Given_HandsAwayFromBody_When_Measuring_Then_LeavesFingersUntouched()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (asset == null) Assert.Ignore($"테스트 모델이 없음: {ModelPath}");
            GameObject model = Object.Instantiate(asset);
            try
            {
                Animator animator = model.GetComponentInChildren<Animator>(true);
                HumanoidHandContactField field = HumanoidHandContactField.TryCreate(animator);
                Assert.That(field, Is.Not.Null);
                foreach (bool isRight in new[] { false, true })
                {
                    HumanoidFingerConform fingers = HumanoidFingerConform.TryCreate(animator, isRight, field);
                    Assert.That(fingers, Is.Not.Null, "기준 모델은 네 손가락 본과 표본이 모두 있어야 함");
                    Transform distal = animator.GetBoneTransform(isRight ? HumanBodyBones.RightIndexDistal : HumanBodyBones.LeftIndexDistal);
                    Quaternion before = distal.rotation;
                    Assert.That(fingers.MeasurePalmPush(), Is.EqualTo(Vector3.zero), "몸에서 먼 손은 더 밀지 않음");
                    var curls = new[] { 9f, 9f, 9f, 9f, 9f };
                    Assert.That(fingers.Measure(curls), Is.EqualTo(float.NegativeInfinity), "몸에서 먼 손은 엄지 펴기 한계가 없음");
                    Assert.That(curls, Is.EqualTo(new float[HumanoidFingerConform.DigitCount]), "쉬는 자세의 손은 몸에서 멀어 보정하지 않음");
                    Assert.That(Quaternion.Angle(before, distal.rotation), Is.LessThan(0.001f), "재는 동안 자세를 바꾸지 않음");
                }
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
        }

        [Test]
        public void Given_HandBuriedInChest_When_Measuring_Then_SearchRestoresPoseAndStaysInsideLimits()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (asset == null) Assert.Ignore($"테스트 모델이 없음: {ModelPath}");
            GameObject model = Object.Instantiate(asset);
            try
            {
                Animator animator = model.GetComponentInChildren<Animator>(true);
                HumanoidHandContactField field = HumanoidHandContactField.TryCreate(animator);
                HumanoidFingerConform fingers = HumanoidFingerConform.TryCreate(animator, true, field);
                animator.GetBoneTransform(HumanBodyBones.RightHand).position = animator.GetBoneTransform(HumanBodyBones.Chest).position;
                Assert.That(field.GatherAroundHand(true), Is.True, "가슴에 묻힌 손은 표면 후보가 있어 탐색을 탐");
                Assert.That(fingers.MeasurePalmPush().magnitude, Is.InRange(0.001f, 0.0151f), "묻힌 손바닥은 상한 안에서 더 밂");
                var joints = new[]
                {
                    HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightLittleDistal,
                    HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbDistal,
                };
                var before = new Quaternion[joints.Length];
                for (int i = 0; i < joints.Length; i++) before[i] = animator.GetBoneTransform(joints[i]).localRotation;
                var curls = new float[HumanoidFingerConform.DigitCount];
                float thumbLimit = fingers.Measure(curls);
                fingers.DoesThumbCurlDeepen(-18f);
                Assert.That(thumbLimit, Is.LessThanOrEqualTo(curls[HumanoidFingerConform.ThumbIndex]), "고른 엄지 펴기는 깊어지지 않는 한계 안에 있음");
                for (int i = 0; i < joints.Length; i++)
                    Assert.That(Quaternion.Angle(before[i], animator.GetBoneTransform(joints[i]).localRotation), Is.LessThan(0.001f), "탐색과 엄지 깊이 확인 뒤 자세를 되돌림");
                foreach (float curl in curls)
                    Assert.That(curl, Is.InRange(-60f, 30f));
                Assert.That(curls[HumanoidFingerConform.ThumbIndex], Is.InRange(-36f, 0f), "엄지는 한계 안에서 펴기만 함");

                // 재생기가 손가락 본을 다시 쓰지 않는 모델에서 굽힘이 평가마다 누적되지 않아야 함.
                Transform thumb = animator.GetBoneTransform(HumanBodyBones.RightThumbProximal);
                Quaternion thumbBefore = thumb.localRotation;
                var bend = new[] { 20f, 20f, 20f, 20f, -20f };
                fingers.Apply(bend);
                Assert.That(Quaternion.Angle(before[0], animator.GetBoneTransform(joints[0]).localRotation), Is.GreaterThan(1f), "굽힘이 적용됨");
                Assert.That(Quaternion.Angle(thumbBefore, thumb.localRotation), Is.GreaterThan(1f), "엄지도 펴짐");
                fingers.RestoreApplied();
                Assert.That(Quaternion.Angle(thumbBefore, thumb.localRotation), Is.LessThan(0.001f), "엄지도 되돌림");
                for (int i = 0; i < joints.Length; i++)
                    Assert.That(Quaternion.Angle(before[i], animator.GetBoneTransform(joints[i]).localRotation), Is.LessThan(0.001f), "되돌리면 굽히기 전 자세");
                fingers.RestoreApplied();
                for (int i = 0; i < joints.Length; i++)
                    Assert.That(Quaternion.Angle(before[i], animator.GetBoneTransform(joints[i]).localRotation), Is.LessThan(0.001f), "두 번 되돌려도 그대로");

                // 굽히지 않은 손가락은 되돌리지도 않아 다른 보정이 그 본에 쓴 값이 남아야 함.
                fingers.Apply(new[] { 20f, 0f, 0f, 0f, 0f });
                Quaternion writtenByOther = thumbBefore * Quaternion.Euler(0f, 0f, 15f);
                thumb.localRotation = writtenByOther;
                fingers.RestoreApplied();
                Assert.That(Quaternion.Angle(writtenByOther, thumb.localRotation), Is.LessThan(0.001f), "펴지 않은 엄지는 되돌리지 않음");

                // 모델이 먼저 파괴된 뒤(Play 종료, 캐릭터 교체) 되돌려도 예외가 없어야 함.
                fingers.Apply(bend);
                Object.DestroyImmediate(animator.GetBoneTransform(HumanBodyBones.RightIndexDistal).gameObject);
                Assert.DoesNotThrow(() => fingers.RestoreApplied(), "파괴된 본은 건너뜀");
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
        }

        // +X로 곧게 뻗은 세 마디 손가락. 손바닥은 아래(-Y)를 봄.
        private static Transform[] CreateStraightFinger(out GameObject root)
        {
            root = new GameObject("finger");
            Transform proximal = Child(root.transform, Vector3.zero);
            Transform middle = Child(proximal, new Vector3(0.03f, 0f, 0f));
            Transform distal = Child(middle, new Vector3(0.02f, 0f, 0f));
            return new[] { proximal, middle, distal };
        }

        private static Transform Child(Transform parent, Vector3 localPosition)
        {
            var child = new GameObject("bone").transform;
            child.SetParent(parent, false);
            child.localPosition = localPosition;
            return child;
        }

        // 첫 마디 방향 대비 둘째 마디가 손바닥 쪽으로 굽은 각도.
        private static float Flex(Transform proximal, Transform middle, Transform distal)
        {
            Vector3 first = (middle.position - proximal.position).normalized;
            Vector3 second = (distal.position - middle.position).normalized;
            return Vector3.SignedAngle(first, second, Vector3.Cross(Vector3.right, PalmDown));
        }
    }
}
