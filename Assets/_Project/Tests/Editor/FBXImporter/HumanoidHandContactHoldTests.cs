using FbxMotion.FBXImporter;
using NUnit.Framework;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidHandContactHoldTests
    {
        private const string ModelPath = "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
        // 프레임당 5mm까지 머무는 것으로 보고, 12프레임 이상 이어져야 구간으로 삼음. 틈 4프레임까지 이어 붙임.
        private static readonly HumanoidHandContactHold.Settings Settings =
            new HumanoidHandContactHold.Settings(0.005f, 12, 4, 15f);

        [Test]
        public void Given_RestingHandWithNoisyDepth_When_Stabilizing_Then_PushStopsWobbling()
        {
            // 가만히 짚은 손: 잰 깊이만 30~50mm로 오르내림.
            const int frames = 120;
            var pushes = new Vector3[frames];
            for (int frame = 20; frame < 100; frame++)
                pushes[frame] = new Vector3(0f, 0f, frame % 2 == 0 ? 0.03f : 0.05f);
            Vector3[][] hand = { Fixed(frames, new Vector3(0.1f, 0f, 0.1f)) };
            Quaternion[][] rotations = { Identity(frames) };

            List<HumanoidHandContactHold.Segment> segments = HumanoidHandContactHold.FindSegments(pushes, null, hand, Settings);
            HumanoidHandContactHold.Smooth(pushes, segments, rotations, Settings.SigmaFrames, true);

            Assert.That(segments.Count, Is.EqualTo(1));
            Assert.That(segments[0].Start, Is.EqualTo(20));
            Assert.That(segments[0].End, Is.EqualTo(99));
            for (int frame = 21; frame < 100; frame++)
                Assert.That(Mathf.Abs(pushes[frame].z - pushes[frame - 1].z), Is.LessThan(0.001f), $"프레임 {frame}");
            Assert.That(pushes[60].z, Is.EqualTo(0.04f).Within(0.001f), "평균 깊이만큼은 밀어냄");
            Assert.That(pushes[10], Is.EqualTo(Vector3.zero), "구간 밖은 그대로 둠");
        }

        [Test]
        public void Given_RejectedAndBriefZeroFramesInsideHold_When_Stabilizing_Then_FillsFromNeighbours()
        {
            // 상한 초과로 버린 프레임과 한두 프레임 0으로 잰 틈이 손을 놓았다 다시 밀게 만들면 안 됨.
            const int frames = 80;
            var pushes = new Vector3[frames];
            var isMissing = new bool[frames];
            for (int frame = 10; frame < 70; frame++) pushes[frame] = new Vector3(0.06f, 0f, 0f);
            for (int frame = 30; frame < 36; frame++) { pushes[frame] = Vector3.zero; isMissing[frame] = true; }
            pushes[50] = pushes[51] = Vector3.zero;
            Vector3[][] hand = { Fixed(frames, Vector3.one) };
            Quaternion[][] rotations = { Identity(frames) };

            List<HumanoidHandContactHold.Segment> segments = HumanoidHandContactHold.FindSegments(pushes, isMissing, hand, Settings);
            HumanoidHandContactHold.Smooth(pushes, segments, rotations, Settings.SigmaFrames, true);

            Assert.That(segments.Count, Is.EqualTo(1));
            Assert.That(pushes[32].x, Is.EqualTo(0.06f).Within(0.0005f), "버린 프레임을 이웃 값으로 채움");
            Assert.That(pushes[50].x, Is.EqualTo(0.06f).Within(0.0005f), "짧은 틈을 이웃 값으로 채움");
        }

        [Test]
        public void Given_HandSweepingAcrossBody_When_FindingSegments_Then_LeavesPushUntouched()
        {
            // 몸을 스치고 지나가는 손은 표면 방향이 빨리 바뀌므로 고르게 하지 않음.
            const int frames = 60;
            var pushes = new Vector3[frames];
            var positions = new Vector3[frames];
            for (int frame = 0; frame < frames; frame++)
            {
                pushes[frame] = new Vector3(0f, 0.02f, 0f);
                positions[frame] = new Vector3(frame * 0.02f, 0f, 0f);
            }
            Assert.That(HumanoidHandContactHold.FindSegments(pushes, null, new[] { positions }, Settings), Is.Empty);
        }

        [Test]
        public void Given_BriefTouchAndLongGap_When_FindingSegments_Then_SkipsBriefAndKeepsTouchesApart()
        {
            // 11프레임 스친 접촉은 고르게 하지 않고, 5프레임 떨어졌다 다시 닿은 접촉은 이어 붙이지 않음.
            const int frames = 90;
            var pushes = new Vector3[frames];
            for (int frame = 0; frame < frames; frame++)
                if (frame is >= 5 and <= 15 or >= 30 and <= 49 or >= 55 and <= 74)
                    pushes[frame] = new Vector3(0f, 0f, 0.02f);

            List<HumanoidHandContactHold.Segment> segments =
                HumanoidHandContactHold.FindSegments(pushes, null, new[] { Fixed(frames, Vector3.one) }, Settings);

            Assert.That(segments.ConvertAll(segment => (segment.Start, segment.End)), Is.EqualTo(new[] { (30, 49), (55, 74) }));
        }

        [Test]
        public void Given_HandOnTurningModel_When_RecordedAtClipFrameRate_Then_SteadiesOnlyHandThatRidesAlong()
        {
            // 몸이 초당 180도로 돌아도 몸에서 본 손 속도로 가름. 한계(초속 0.3m에 체형 배율을 곱한 값)보다 1% 느리면 머무는 것이고 1% 빠르면 스치는 것임.
            const int frames = 120;
            const float frameRate = 60f;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (asset == null) Assert.Ignore($"테스트 모델이 없음: {ModelPath}");
            GameObject model = Object.Instantiate(asset);
            try
            {
                Animator animator = model.GetComponentInChildren<Animator>(true);
                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                float limitPerFrame = 0.3f * animator.humanScale / frameRate;
                HumanoidHandContactHold riding = HumanoidHandContactHold.TryCreate(animator, frames, frameRate);
                HumanoidHandContactHold sliding = HumanoidHandContactHold.TryCreate(animator, frames, frameRate);
                var ridingPush = new Vector3[frames];
                var slidingPush = new Vector3[frames];
                var palm = new Vector3[frames];
                var curls = new float[frames];
                var isMissing = new bool[frames];
                for (int frame = 0; frame < frames; frame++)
                {
                    model.transform.rotation = Quaternion.Euler(0f, 180f / frameRate * frame, 0f);
                    Vector3 onBody = hips.position + model.transform.rotation * new Vector3(0.1f, 0.2f, 0.3f);
                    riding.Record(frame, onBody + Vector3.up * (0.99f * limitPerFrame * frame));
                    sliding.Record(frame, onBody + Vector3.up * (1.01f * limitPerFrame * frame));
                    bool isEven = frame % 2 == 0;
                    ridingPush[frame] = slidingPush[frame] = model.transform.forward * (isEven ? 0.03f : 0.05f);
                    palm[frame] = model.transform.forward * (isEven ? 0f : 0.01f);
                    curls[frame] = frame % 4 == 0 ? -10f : -30f;
                }

                riding.Stabilize(ridingPush, isMissing);
                sliding.Stabilize(slidingPush, isMissing);
                riding.SmoothHeld(palm);
                float[] held = riding.HoldCurls(curls, isMissing, 2, null);

                Assert.That(ridingPush[60].magnitude, Is.EqualTo(0.04f).Within(0.001f), "몸에 붙은 손의 밀기를 고르게 함");
                Assert.That(slidingPush[60].magnitude, Is.EqualTo(0.03f).Within(1e-5f), "스치는 손의 밀기는 그대로 둠");
                Assert.That(palm[60].magnitude, Is.EqualTo(0.005f).Within(0.0005f), "0으로 잰 손바닥 밀기도 평균에 넣음");
                Assert.That(held[60], Is.EqualTo(-30f), "같은 구간의 손가락 굽힘을 값 하나로 고정함");
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
        }

        [Test]
        public void Given_HandRestingOnTurningBodyPart_When_Stabilizing_Then_PushFollowsThatPart()
        {
            // 손은 둘째 기준 본(돌아가는 부위)에 붙어 있고 나머지 기준 본에서는 움직여 보임. 밀어낼 방향은 그 부위를 따라 돌아야 함.
            const int frames = 90;
            var pushes = new Vector3[frames];
            var turning = new Quaternion[frames];
            var moving = new Vector3[frames];
            for (int frame = 0; frame < frames; frame++)
            {
                turning[frame] = Quaternion.AngleAxis(frame, Vector3.up);
                pushes[frame] = turning[frame] * new Vector3(0f, 0f, frame % 2 == 0 ? 0.03f : 0.05f);
                moving[frame] = new Vector3(frame * 0.02f, 0f, 0f);
            }
            Vector3[][] hand = { moving, Fixed(frames, Vector3.forward), moving };
            Quaternion[][] rotations = { Identity(frames), turning, Identity(frames) };

            List<HumanoidHandContactHold.Segment> segments = HumanoidHandContactHold.FindSegments(pushes, null, hand, Settings);
            HumanoidHandContactHold.Smooth(pushes, segments, rotations, Settings.SigmaFrames, true);

            Assert.That(segments.Count, Is.EqualTo(1));
            Assert.That(segments[0].Anchor, Is.EqualTo(1), "손이 덜 움직여 보이는 부위를 기준으로 고름");
            Vector3 local = Quaternion.Inverse(turning[45]) * pushes[45];
            Assert.That(local.z, Is.EqualTo(0.04f).Within(0.001f));
            Assert.That(Mathf.Abs(local.x), Is.LessThan(0.0005f), "부위 기준 방향이 유지됨");
        }

        [Test]
        public void Given_ZeroPalmPushInsideHold_When_SmoothingHeld_Then_AveragesZerosToo()
        {
            // 손바닥 추가 밀기는 0도 잰 값이라 평균에 넣어야 띄엄띄엄한 값이 손을 들썩이게 하지 않음.
            const int frames = 60;
            var palm = new Vector3[frames];
            for (int frame = 0; frame < frames; frame += 2) palm[frame] = new Vector3(0f, 0f, 0.01f);
            var segments = new List<HumanoidHandContactHold.Segment> { new HumanoidHandContactHold.Segment(0, frames - 1, 0) };

            HumanoidHandContactHold.Smooth(palm, segments, new[] { Identity(frames) }, Settings.SigmaFrames, false);

            Assert.That(palm[30].z, Is.EqualTo(0.005f).Within(0.0005f));
            Assert.That(Mathf.Abs(palm[31].z - palm[30].z), Is.LessThan(0.0005f));
        }

        [Test]
        public void Given_NoisyFingerCurlInsideHold_When_HoldingConstant_Then_SegmentGetsOneValueAndRestStaysUntouched()
        {
            // 두 프레임마다 잰 굽힘 각이 -10도와 -30도를 오가고, 재지 못한 프레임에는 엉뚱한 값(-90도)이 남아 있음.
            // 재지 못한 프레임을 고르는 데 섞으면 하위 20% 위치에 -90도가 걸릴 만큼 많이 둠.
            const int frames = 80;
            var curls = new float[frames];
            var isMissing = new bool[frames];
            for (int frame = 0; frame < frames; frame += 2) curls[frame] = frame % 4 == 0 ? -10f : -30f;
            for (int frame = 30; frame < 46; frame += 2)
            {
                curls[frame] = -90f;
                isMissing[frame] = true;
            }
            var segments = new List<HumanoidHandContactHold.Segment> { new HumanoidHandContactHold.Segment(13, 72, 0) };

            float[] held = HumanoidHandContactHold.HoldConstant(curls, isMissing, segments, 2, null);

            for (int frame = 14; frame <= 72; frame += 2)
                Assert.That(held[frame], Is.EqualTo(-30f), $"프레임 {frame}: 펴는 쪽 값 하나로 고정, 재지 못한 값은 따르지 않음");
            Assert.That(held[41], Is.EqualTo(0f), "측정 프레임 사이는 그대로 둠");
            Assert.That(held[12], Is.EqualTo(-10f), "구간 밖은 그대로 둠");
            Assert.That(held[76], Is.EqualTo(-10f), "구간 밖은 그대로 둠");
            Assert.That(curls[16], Is.EqualTo(-10f), "원본 배열은 바꾸지 않음");
        }

        [Test]
        public void Given_BriefSpikeAndExtendLimit_When_HoldingConstant_Then_IgnoresSpikeAndRespectsStrictestLimit()
        {
            const int frames = 60;
            var segments = new List<HumanoidHandContactHold.Segment> { new HumanoidHandContactHold.Segment(0, frames - 1, 0) };
            // 대부분 0도인데 두 프레임만 -30도로 튐: 구간 전체를 그 값으로 펴지 않음.
            var spiky = new float[frames];
            spiky[20] = spiky[22] = -30f;
            // 꾸준히 -20도를 원하지만 한 프레임의 펴기 한계가 -5도: 구간 전체가 그 한계를 넘지 않음.
            var steady = new float[frames];
            var limits = new float[frames];
            System.Array.Fill(limits, float.NegativeInfinity);
            for (int frame = 0; frame < frames; frame += 2) steady[frame] = -20f;
            limits[30] = -5f;

            float[] heldSpiky = HumanoidHandContactHold.HoldConstant(spiky, null, segments, 2, null);
            float[] heldSteady = HumanoidHandContactHold.HoldConstant(steady, null, segments, 2, limits);

            Assert.That(heldSpiky[20], Is.EqualTo(0f));
            Assert.That(heldSteady[10], Is.EqualTo(-5f));
            Assert.That(heldSteady[50], Is.EqualTo(-5f));
        }

        private static Vector3[] Fixed(int frames, Vector3 position)
        {
            var positions = new Vector3[frames];
            System.Array.Fill(positions, position);
            return positions;
        }

        private static Quaternion[] Identity(int frames)
        {
            var rotations = new Quaternion[frames];
            System.Array.Fill(rotations, Quaternion.identity);
            return rotations;
        }
    }
}
