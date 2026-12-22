using System.Collections.Generic;
using System.Linq;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class MotionQualityAnalyzerTests
    {
        private static readonly string[] BoneNames = { "LeftUpperArm" };
        private static readonly string[] MuscleNames = { "Left Arm Twist In-Out" };

        // 본 하나가 Y축으로 프레임당 일정 각도씩 도는 시퀀스(근육 0, 발 고정).
        private static List<MotionQualityPose> Turning(int count, float degreesPerFrame)
        {
            var poses = new List<MotionQualityPose>();
            for (int frame = 0; frame < count; frame++)
                poses.Add(Pose(Quaternion.Euler(0f, frame * degreesPerFrame, 0f), 0f, Vector3.zero));
            return poses;
        }

        private static MotionQualityPose Pose(Quaternion bone, float muscle, Vector3 toe) =>
            new MotionQualityPose(new[] { bone }, new[] { muscle },
                new[] { toe + Vector3.up * 0.1f, new Vector3(0.2f, 0.1f, 0f) },
                new[] { toe, new Vector3(0.2f, 0f, 0f) });

        [Test]
        public void Given_SmoothTurn_When_Analyzing_Then_ReportsNoWindows()
        {
            List<MotionQualityPose> poses = Turning(30, 5f);

            List<MotionQualityWindow> windows = MotionQualityAnalyzer.Analyze(poses, poses, BoneNames, MuscleNames);

            Assert.That(windows, Is.Empty);
        }

        [Test]
        public void Given_OneFrameFlipInBothStages_When_Analyzing_Then_ReportsFlipButNoAddedAcceleration()
        {
            // 원본부터 있던 뒤집힘은 항상 문제지만, 보정이 늘린 가속은 아님.
            List<MotionQualityPose> poses = Turning(20, 2f);
            poses[10] = Pose(Quaternion.Euler(0f, 20f + 90f, 0f), 0f, Vector3.zero);

            List<MotionQualityWindow> windows = MotionQualityAnalyzer.Analyze(poses, poses, BoneNames, MuscleNames);

            MotionQualityWindow flip = windows.Single(window => window.Kind == MotionQualityIssueKind.RotationFlip);
            Assert.That(flip.StartFrame, Is.EqualTo(10));
            Assert.That(flip.EndFrame, Is.EqualTo(11));
            Assert.That(flip.PeakFinal, Is.GreaterThan(60f));
            Assert.That(windows.Any(window => window.Kind == MotionQualityIssueKind.AddedAcceleration), Is.False);
        }

        [Test]
        public void Given_CorrectionAddsJerk_When_Analyzing_Then_ReportsAddedAccelerationOnlyThere()
        {
            List<MotionQualityPose> pre = Turning(20, 2f);
            List<MotionQualityPose> final = Turning(20, 2f);
            final[8] = Pose(Quaternion.Euler(0f, 16f + 20f, 0f), 0f, Vector3.zero);

            List<MotionQualityWindow> windows = MotionQualityAnalyzer.Analyze(pre, final, BoneNames, MuscleNames);

            MotionQualityWindow jerk = windows.Single(window => window.Kind == MotionQualityIssueKind.AddedAcceleration);
            Assert.That(jerk.StartFrame, Is.EqualTo(8));
            Assert.That(jerk.PreAtPeak, Is.LessThan(1f));
        }

        [Test]
        public void Given_MuscleBeyondRange_When_Analyzing_Then_ReportsOutOfRangeWindow()
        {
            List<MotionQualityPose> poses = Turning(20, 1f);
            for (int frame = 5; frame <= 7; frame++)
                poses[frame] = Pose(poses[frame].Bones[0], -5f, Vector3.zero);

            List<MotionQualityWindow> windows = MotionQualityAnalyzer.Analyze(poses, poses, BoneNames, MuscleNames);

            MotionQualityWindow range = windows.Single(window => window.Kind == MotionQualityIssueKind.MuscleOutOfRange);
            Assert.That((range.StartFrame, range.EndFrame, range.FrameCount), Is.EqualTo((5, 7, 3)));
            Assert.That(range.PeakFinal, Is.EqualTo(5f));
        }

        [Test]
        public void Given_GroundedToeSlidesOnlyAfterCorrection_When_Analyzing_Then_ReportsFootSlide()
        {
            List<MotionQualityPose> pre = Turning(20, 1f);
            List<MotionQualityPose> final = Turning(20, 1f);
            final[12] = Pose(final[12].Bones[0], 0f, new Vector3(0.03f, 0f, 0f));

            List<MotionQualityWindow> windows = MotionQualityAnalyzer.Analyze(pre, final, BoneNames, MuscleNames);

            MotionQualityWindow slide = windows.Single(window => window.Kind == MotionQualityIssueKind.FootSlide);
            Assert.That(slide.Part, Is.EqualTo("LeftToes"));
            Assert.That((slide.StartFrame, slide.EndFrame), Is.EqualTo((12, 13)));
            Assert.That(slide.PeakFinal, Is.EqualTo(30f).Within(0.1f));
        }

        [Test]
        public void Given_FinalAnkleSnapsHigherThanPre_When_Analyzing_Then_ReportsAnkleJump()
        {
            List<MotionQualityPose> pre = Turning(20, 1f);
            List<MotionQualityPose> final = Turning(20, 1f);
            for (int frame = 10; frame < 20; frame++)
                final[frame] = Pose(final[frame].Bones[0], 0f, new Vector3(0f, 0.05f, 0f));

            List<MotionQualityWindow> windows = MotionQualityAnalyzer.Analyze(pre, final, BoneNames, MuscleNames);

            MotionQualityWindow jump = windows.Single(window => window.Kind == MotionQualityIssueKind.AnkleJump);
            Assert.That((jump.Part, jump.StartFrame, jump.EndFrame), Is.EqualTo(("LeftAnkle", 10, 10)));
            Assert.That(jump.PeakFinal, Is.EqualTo(50f).Within(0.1f));
        }

        [Test]
        public void Given_LiftedToeSlidesAfterCorrection_When_Analyzing_Then_IgnoresSlide()
        {
            // 접지 중 미끄럼만 문제 — 들린 발가락의 수평 이동은 걸음이라 제외함.
            List<MotionQualityPose> pre = Turning(20, 1f);
            List<MotionQualityPose> final = Turning(20, 1f);
            for (int frame = 10; frame < 20; frame++)
                final[frame] = Pose(final[frame].Bones[0], 0f, new Vector3(0.03f * (frame - 9), 0.2f, 0f));

            List<MotionQualityWindow> windows = MotionQualityAnalyzer.Analyze(pre, final, BoneNames, MuscleNames);

            Assert.That(windows.Any(window => window.Kind == MotionQualityIssueKind.FootSlide), Is.False);
        }

        [Test]
        public void Given_AnkleJumpAlreadyInPre_When_Analyzing_Then_DoesNotReportIt()
        {
            // 보정 전에도 같은 크기로 있던 발목 변화는 보정 악화가 아님.
            List<MotionQualityPose> pre = Turning(20, 1f);
            for (int frame = 10; frame < 20; frame++)
                pre[frame] = Pose(pre[frame].Bones[0], 0f, new Vector3(0f, 0.05f, 0f));

            List<MotionQualityWindow> windows = MotionQualityAnalyzer.Analyze(pre, pre, BoneNames, MuscleNames);

            Assert.That(windows.Any(window => window.Kind == MotionQualityIssueKind.AnkleJump), Is.False);
        }

        [Test]
        public void Given_IssuesWithinMergeGap_When_Grouping_Then_JoinsIntoOneWindow()
        {
            var values = new float[20];
            values[6] = 1f; values[9] = 4f; values[15] = 2f;

            List<MotionQualityWindow> windows = MotionQualityAnalyzer.Group(MotionQualityIssueKind.RotationFlip,
                "Bone", values, new float[20], frame => values[frame] > 0f);

            Assert.That(windows.Select(window => (window.StartFrame, window.EndFrame, window.PeakFrame, window.FrameCount)),
                Is.EqualTo(new[] { (6, 9, 9, 2), (15, 15, 15, 1) }));
        }

        [Test]
        public void Given_IssueInStartSettleFrames_When_Grouping_Then_IgnoresIt()
        {
            // 기본 자세에서 첫 프레임으로 넘어오는 시작 구간의 큰 변화는 문제로 보지 않음.
            var values = new float[20];
            values[1] = 80f;

            List<MotionQualityWindow> windows = MotionQualityAnalyzer.Group(MotionQualityIssueKind.RotationFlip,
                "Bone", values, new float[20], frame => values[frame] > 0f);

            Assert.That(windows, Is.Empty);
        }
    }
}
