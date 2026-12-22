using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>한 방식(보정 전·현재 제품·시제품)으로 재생한 전 프레임 측정값.</summary>
    internal sealed class ClipFootTrialTrack
    {
        internal readonly List<MotionQualityPose> Poses = new List<MotionQualityPose>();
        internal readonly List<Vector3> Hips = new List<Vector3>();
        // [0=왼쪽, 1=오른쪽] 가장 낮은 밑창 점의 바닥 기준 높이(m).
        internal readonly List<float>[] SoleHeights = { new List<float>(), new List<float>() };
    }

    /// <summary>
    /// 보정 전 자세 대비 한 방식의 하체 품질 지표를 계산함. 현재 제품과 시제품을 같은 식·같은 접지 구간으로 잼.
    /// </summary>
    internal static class ClipFootTrialMetrics
    {
        private static readonly string[] Sides = { "Left", "Right" };
        internal static readonly string[] Names =
        {
            "정강이 회전 변화 3도 넘게 추가된 프레임 수", "정강이 회전 변화 10도 넘게 추가된 프레임 수",
            "정강이 추가 회전 변화 최대(도)", "접지 중 발끝 미끄럼 평균(mm/프레임)",
            "접지 중 발끝 미끄럼 상위 5%(mm/프레임)", "접지 중 발끝 미끄럼 최대(mm/프레임)",
            "밑창 관통 최대(mm)", "밑창 관통 1mm 초과 프레임 수", "접지 중 밑창 높이 오차 평균(mm)",
            "접지 중 밑창 높이 오차 최대(mm)", "발 회전이 보정 전과 20도 넘게 다른 프레임 수",
            "발 회전 차이 최대(도)", "골반 높이 변화 최대(mm)", "발끝 수평 위치가 보정 전에서 벗어난 최대(mm)",
        };

        internal static double[] Compute(ClipFootTrialTrack source, ClipFootTrialTrack track, bool[][] contact,
            IReadOnlyList<string> boneNames)
        {
            int count = source.Poses.Count;
            if (track.Poses.Count != count) throw new ArgumentException("보정 전과 비교 대상의 프레임 수가 다릅니다.");
            var shin = new List<double>(); var slide = new List<double>(); var floorError = new List<double>();
            var depth = new List<double>(); var footAngle = new List<double>(); var toeShift = new List<double>();
            for (int side = 0; side < 2; side++)
            {
                shin.AddRange(ShinAddedSteps(source, track, side, boneNames));
                int foot = IndexOf(boneNames, Sides[side] + "Foot");
                for (int frame = 0; frame < count; frame++)
                {
                    float height = track.SoleHeights[side][frame];
                    depth.Add(Math.Max(0d, -height) * 1000d);
                    footAngle.Add(Quaternion.Angle(track.Poses[frame].Bones[foot], source.Poses[frame].Bones[foot]));
                    toeShift.Add(Horizontal(track.Poses[frame].Toes[side] - source.Poses[frame].Toes[side]) * 1000d);
                    if (!contact[side][frame]) continue;
                    floorError.Add(Math.Abs(height) * 1000d);
                    if (frame > 0 && contact[side][frame - 1])
                        slide.Add(Horizontal(track.Poses[frame].Toes[side] - track.Poses[frame - 1].Toes[side]) * 1000d);
                }
            }
            double pelvis = Enumerable.Range(0, count).Max(frame => Math.Abs(track.Hips[frame].y - source.Hips[frame].y)) * 1000d;
            return new[]
            {
                shin.Count(value => value > 3d), shin.Count(value => value > 10d), Max(shin),
                Mean(slide), Percentile(slide, 0.95), Max(slide),
                Max(depth), depth.Count(value => value > 1d), Mean(floorError), Max(floorError),
                footAngle.Count(value => value > 20d), Max(footAngle), pelvis, Max(toeShift),
            };
        }

        // 프레임 간 정강이 회전 변화가 보정 전보다 얼마나 커졌는지(도). 보정이 만든 떨림·튐의 크기임.
        internal static double[] ShinAddedSteps(ClipFootTrialTrack source, ClipFootTrialTrack track, int side,
            IReadOnlyList<string> boneNames)
        {
            int bone = IndexOf(boneNames, Sides[side] + "LowerLeg");
            float[] before = MotionQualityAnalyzer.RotationSteps(source.Poses, bone);
            float[] after = MotionQualityAnalyzer.RotationSteps(track.Poses, bone);
            return before.Select((step, frame) => (double)(after[frame] - step)).ToArray();
        }

        private static int IndexOf(IReadOnlyList<string> names, string name)
        {
            for (int index = 0; index < names.Count; index++)
                if (names[index] == name) return index;
            throw new ArgumentException($"{name} 본이 측정 목록에 없습니다.");
        }

        private static double Horizontal(Vector3 delta) => Math.Sqrt((double)delta.x * delta.x + (double)delta.z * delta.z);
        private static double Max(List<double> values) => values.Count == 0 ? 0d : values.Max();
        private static double Mean(List<double> values) => values.Count == 0 ? 0d : values.Average();

        private static double Percentile(List<double> values, double fraction)
        {
            if (values.Count == 0) return 0d;
            List<double> sorted = values.OrderBy(value => value).ToList();
            return sorted[(int)(fraction * (sorted.Count - 1))];
        }
    }
}
