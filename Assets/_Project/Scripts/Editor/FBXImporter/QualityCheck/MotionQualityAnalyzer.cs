using System;
using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 한 프레임 품질 검사용 자세 값. 회전은 월드 기준, 발목·발가락은 [0]=왼쪽, [1]=오른쪽.
    /// </summary>
    internal readonly struct MotionQualityPose
    {
        internal MotionQualityPose(Quaternion[] bones, float[] muscles, Vector3[] ankles, Vector3[] toes)
        {
            Bones = bones ?? throw new ArgumentNullException(nameof(bones));
            Muscles = muscles ?? throw new ArgumentNullException(nameof(muscles));
            Ankles = ankles ?? throw new ArgumentNullException(nameof(ankles));
            Toes = toes ?? throw new ArgumentNullException(nameof(toes));
        }

        internal Quaternion[] Bones { get; }
        internal float[] Muscles { get; }
        internal Vector3[] Ankles { get; }
        internal Vector3[] Toes { get; }
    }

    internal enum MotionQualityIssueKind
    {
        // 보정과 무관하게 항상 문제로 보는 이상.
        RotationFlip,
        MuscleOutOfRange,
        // 보정 전보다 나빠진 경우만 문제로 보는 악화.
        AddedAcceleration,
        AnkleJump,
        FootSlide,
    }

    /// <summary>
    /// 같은 종류·부위의 문제 프레임을 묶은 구간. 값 단위는 회전 도, 근육 정규값, 거리 mm.
    /// </summary>
    internal readonly struct MotionQualityWindow
    {
        internal MotionQualityWindow(MotionQualityIssueKind kind, string part, int startFrame,
            int endFrame, int peakFrame, float peakFinal, float preAtPeak, int frameCount)
        {
            Kind = kind; Part = part; StartFrame = startFrame; EndFrame = endFrame;
            PeakFrame = peakFrame; PeakFinal = peakFinal; PreAtPeak = preAtPeak; FrameCount = frameCount;
        }

        internal MotionQualityIssueKind Kind { get; }
        internal string Part { get; }
        internal int StartFrame { get; }
        internal int EndFrame { get; }
        internal int PeakFrame { get; }
        internal float PeakFinal { get; }
        internal float PreAtPeak { get; }
        internal int FrameCount { get; }
    }

    /// <summary>
    /// 보정 전(접지·접촉 보정 직전)과 보정 후 자세 시퀀스를 비교해 문제 구간을 찾음.
    /// 뒤집힘·근육 범위 이탈은 항상, 나머지는 보정 전보다 나빠진 프레임만 문제로 봄.
    /// </summary>
    internal static class MotionQualityAnalyzer
    {
        internal const float FlipDegrees = 60f;
        // 최종 자세 근육은 정상 클립도 -1~1을 넘음(2026-12-01 satisfaction_2 전 프레임 몸통·팔다리 최대 2.00),
        // 아바타 변환이 깨진 클립은 8~79라 그 사이 값을 씀.
        internal const float MuscleLimit = 3f;
        internal const float AddedAccelerationDegrees = 10f;
        internal const float AnkleJumpAddedMillimeters = 20f;
        internal const float FootSlideAddedMillimeters = 10f;
        // 발가락이 클립 바닥(하위 2%) 높이에서 이 이내면 접지 중으로 봄.
        private const float ContactHeightMeters = 0.01f;
        private const float FloorPercentile = 0.02f;
        // 이 프레임 수 이하로 떨어진 같은 문제는 한 구간으로 묶음.
        private const int MergeGapFrames = 3;
        // 클립 시작은 기본 자세에서 첫 프레임으로 넘어오는 정착 구간이라 보지 않음(2026-12-01 satisfaction_2 f1 손 73~79도).
        internal const int StartSettleFrames = 5;
        private static readonly string[] SideNames = { "Left", "Right" };

        internal static List<MotionQualityWindow> Analyze(IReadOnlyList<MotionQualityPose> pre,
            IReadOnlyList<MotionQualityPose> final, IReadOnlyList<string> boneNames,
            IReadOnlyList<string> muscleNames)
        {
            if (pre == null || final == null || boneNames == null || muscleNames == null)
                throw new ArgumentNullException(nameof(pre), "보정 전·후 자세와 본·근육 이름이 모두 필요합니다.");
            if (pre.Count != final.Count)
                throw new ArgumentException("보정 전·후 프레임 수가 다릅니다.");
            var windows = new List<MotionQualityWindow>();
            if (final.Count < 3) return windows;
            for (int bone = 0; bone < boneNames.Count; bone++)
                AddBoneWindows(windows, pre, final, bone, boneNames[bone]);
            for (int muscle = 0; muscle < muscleNames.Count; muscle++)
                AddMuscleWindows(windows, pre, final, muscle, muscleNames[muscle]);
            for (int side = 0; side < SideNames.Length; side++)
                AddFootWindows(windows, pre, final, side);
            return windows;
        }

        private static void AddBoneWindows(List<MotionQualityWindow> windows,
            IReadOnlyList<MotionQualityPose> pre, IReadOnlyList<MotionQualityPose> final,
            int bone, string name)
        {
            float[] preStep = RotationSteps(pre, bone), finalStep = RotationSteps(final, bone);
            windows.AddRange(Group(MotionQualityIssueKind.RotationFlip, name, finalStep, preStep,
                frame => finalStep[frame] > FlipDegrees));
            float[] preAcceleration = Accelerations(pre, bone), finalAcceleration = Accelerations(final, bone);
            windows.AddRange(Group(MotionQualityIssueKind.AddedAcceleration, name, finalAcceleration,
                preAcceleration,
                frame => finalAcceleration[frame] - preAcceleration[frame] > AddedAccelerationDegrees));
        }

        private static void AddMuscleWindows(List<MotionQualityWindow> windows,
            IReadOnlyList<MotionQualityPose> pre, IReadOnlyList<MotionQualityPose> final,
            int muscle, string name)
        {
            float[] preValue = MuscleMagnitudes(pre, muscle), finalValue = MuscleMagnitudes(final, muscle);
            windows.AddRange(Group(MotionQualityIssueKind.MuscleOutOfRange, name, finalValue, preValue,
                frame => finalValue[frame] > MuscleLimit));
        }

        private static void AddFootWindows(List<MotionQualityWindow> windows,
            IReadOnlyList<MotionQualityPose> pre, IReadOnlyList<MotionQualityPose> final, int side)
        {
            string name = SideNames[side];
            float[] preJump = AnkleJumps(pre, side), finalJump = AnkleJumps(final, side);
            windows.AddRange(Group(MotionQualityIssueKind.AnkleJump, name + "Ankle", finalJump, preJump,
                frame => finalJump[frame] - preJump[frame] > AnkleJumpAddedMillimeters));
            bool[] contact = ContactFrames(final, side);
            float[] preSlide = ToeSlides(pre, side), finalSlide = ToeSlides(final, side);
            windows.AddRange(Group(MotionQualityIssueKind.FootSlide, name + "Toes", finalSlide, preSlide,
                frame => contact[frame] && finalSlide[frame] - preSlide[frame] > FootSlideAddedMillimeters));
        }

        // [f] = f-1→f 프레임 회전 변화(도). [0]은 0.
        internal static float[] RotationSteps(IReadOnlyList<MotionQualityPose> poses, int bone)
        {
            var steps = new float[poses.Count];
            for (int frame = 1; frame < poses.Count; frame++)
                steps[frame] = Quaternion.Angle(poses[frame - 1].Bones[bone], poses[frame].Bones[bone]);
            return steps;
        }

        // [f] = f-1→f 회전 변화와 f-2→f-1 회전 변화 사이 각(도). 앞 두 프레임은 0.
        internal static float[] Accelerations(IReadOnlyList<MotionQualityPose> poses, int bone)
        {
            var accelerations = new float[poses.Count];
            for (int frame = 2; frame < poses.Count; frame++)
            {
                Quaternion previousVelocity = poses[frame - 1].Bones[bone] * Quaternion.Inverse(poses[frame - 2].Bones[bone]);
                Quaternion velocity = poses[frame].Bones[bone] * Quaternion.Inverse(poses[frame - 1].Bones[bone]);
                accelerations[frame] = Quaternion.Angle(previousVelocity, velocity);
            }
            return accelerations;
        }

        private static float[] MuscleMagnitudes(IReadOnlyList<MotionQualityPose> poses, int muscle)
        {
            var values = new float[poses.Count];
            for (int frame = 0; frame < poses.Count; frame++)
                values[frame] = Mathf.Abs(poses[frame].Muscles[muscle]);
            return values;
        }

        private static float[] AnkleJumps(IReadOnlyList<MotionQualityPose> poses, int side)
        {
            var jumps = new float[poses.Count];
            for (int frame = 1; frame < poses.Count; frame++)
                jumps[frame] = Mathf.Abs(poses[frame].Ankles[side].y - poses[frame - 1].Ankles[side].y) * 1000f;
            return jumps;
        }

        private static float[] ToeSlides(IReadOnlyList<MotionQualityPose> poses, int side)
        {
            var slides = new float[poses.Count];
            for (int frame = 1; frame < poses.Count; frame++)
            {
                Vector3 delta = poses[frame].Toes[side] - poses[frame - 1].Toes[side];
                slides[frame] = new Vector2(delta.x, delta.z).magnitude * 1000f;
            }
            return slides;
        }

        // 앞뒤 두 프레임 모두 발가락이 클립 바닥 가까이 있는 프레임.
        private static bool[] ContactFrames(IReadOnlyList<MotionQualityPose> poses, int side)
        {
            var heights = new float[poses.Count];
            for (int frame = 0; frame < poses.Count; frame++) heights[frame] = poses[frame].Toes[side].y;
            var sorted = (float[])heights.Clone();
            Array.Sort(sorted);
            float limit = sorted[(int)(FloorPercentile * (sorted.Length - 1))] + ContactHeightMeters;
            var contact = new bool[poses.Count];
            for (int frame = 1; frame < poses.Count; frame++)
                contact[frame] = heights[frame] < limit && heights[frame - 1] < limit;
            return contact;
        }

        // 문제 프레임을 MergeGapFrames 이내 간격끼리 한 구간으로 묶고 최대값 프레임을 남김.
        internal static List<MotionQualityWindow> Group(MotionQualityIssueKind kind, string part,
            float[] finalValue, float[] preValue, Func<int, bool> isIssue)
        {
            var windows = new List<MotionQualityWindow>();
            int start = -1, end = -1, peak = -1, count = 0;
            for (int frame = StartSettleFrames; frame < finalValue.Length; frame++)
            {
                if (!isIssue(frame)) continue;
                bool continuesWindow = start >= 0 && frame - end <= MergeGapFrames + 1;
                if (!continuesWindow)
                {
                    if (start >= 0) windows.Add(Window(kind, part, start, end, peak, count, finalValue, preValue));
                    start = frame; peak = frame; count = 0;
                }
                end = frame;
                count++;
                if (finalValue[frame] > finalValue[peak]) peak = frame;
            }
            if (start >= 0) windows.Add(Window(kind, part, start, end, peak, count, finalValue, preValue));
            return windows;
        }

        private static MotionQualityWindow Window(MotionQualityIssueKind kind, string part, int start,
            int end, int peak, int count, float[] finalValue, float[] preValue) =>
            new MotionQualityWindow(kind, part, start, end, peak, finalValue[peak], preValue[peak], count);
    }
}
