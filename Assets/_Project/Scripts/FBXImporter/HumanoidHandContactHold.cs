using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 손이 몸의 한 부위에 머무는 구간(접촉 유지 구간)을 찾아, 그 부위 기준으로 본 밀어낼 벡터를 길게 평활함.
    /// 프레임마다 다시 잰 깊이의 오르내림이 가만히 짚은 손을 밀었다 놓았다 하게 만드는 것을 막음.
    /// 손 위치가 아니라 밀어낼 양만 고르게 하므로 원본 손 움직임은 그대로 남음.
    /// </summary>
    internal sealed class HumanoidHandContactHold
    {
        // 손이 주로 머무는 몸 부위의 기준 본(정강이와 발은 넣지 않음). 구간마다 손이 가장 덜 움직여 보이는 본을 기준으로 고름.
        private static readonly HumanBodyBones[] AnchorBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
            HumanBodyBones.Head, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg,
        };
        // 기준 본에서 본 손 속도가 이보다 느리면 머무는 것으로 봄(체형 배율 1 기준, m/s).
        private const float MaximumHoldSpeedPerBodyScale = 0.3f;
        private const float MinimumHoldSeconds = 0.2f;
        // 관통 표본이 모자라 한두 프레임 0으로 잰 틈은 같은 접촉으로 이어 붙임.
        private const float MaximumGapSeconds = 0.1f;
        private const float SmoothingSigmaSeconds = 0.25f;
        private const float NegligibleSquaredLength = 1e-12f;
        // 구간을 대표할 굽힘 각의 위치(0 = 가장 많이 편 값, 1 = 가장 많이 굽힌 값). 대부분의 프레임에서 관통이 풀리되 한두 프레임의 튄 값은 따르지 않게 함.
        private const float HeldCurlQuantile = 0.2f;

        private readonly Transform[] _anchors;
        private readonly Vector3[][] _handInAnchor;
        private readonly Quaternion[][] _anchorRotations;
        private readonly Settings _settings;
        private List<Segment> _segments = new List<Segment>();

        internal readonly struct Settings
        {
            internal Settings(float maximumMovePerFrame, int minimumFrames, int maximumGapFrames, float sigmaFrames)
            {
                MaximumMovePerFrame = maximumMovePerFrame;
                MinimumFrames = minimumFrames;
                MaximumGapFrames = maximumGapFrames;
                SigmaFrames = sigmaFrames;
            }

            internal float MaximumMovePerFrame { get; }
            internal int MinimumFrames { get; }
            internal int MaximumGapFrames { get; }
            internal float SigmaFrames { get; }
        }

        internal readonly struct Segment
        {
            internal Segment(int start, int end, int anchor) { Start = start; End = end; Anchor = anchor; }
            internal int Start { get; }
            internal int End { get; }
            internal int Anchor { get; }
        }

        private HumanoidHandContactHold(Transform[] anchors, int frames, Settings settings)
        {
            _anchors = anchors;
            _settings = settings;
            _handInAnchor = new Vector3[anchors.Length][];
            _anchorRotations = new Quaternion[anchors.Length][];
            for (int anchor = 0; anchor < anchors.Length; anchor++)
            {
                _handInAnchor[anchor] = new Vector3[frames];
                _anchorRotations[anchor] = new Quaternion[frames];
                System.Array.Fill(_anchorRotations[anchor], Quaternion.identity);
            }
        }

        /// <summary>기준 본이 하나도 없거나 프레임 속도를 모르면 null로 기능이 꺼짐.</summary>
        internal static HumanoidHandContactHold TryCreate(Animator animator, int frames, float frameRate)
        {
            if (animator == null || frames <= 0 || frameRate <= 0f)
                return null;
            var anchors = new List<Transform>();
            foreach (HumanBodyBones bone in AnchorBones)
            {
                Transform anchor = animator.GetBoneTransform(bone);
                if (anchor != null) anchors.Add(anchor);
            }
            if (anchors.Count == 0)
                return null;
            var settings = new Settings(
                MaximumHoldSpeedPerBodyScale * animator.humanScale / frameRate,
                Mathf.Max(2, Mathf.RoundToInt(MinimumHoldSeconds * frameRate)),
                Mathf.RoundToInt(MaximumGapSeconds * frameRate),
                SmoothingSigmaSeconds * frameRate);
            return new HumanoidHandContactHold(anchors.ToArray(), frames, settings);
        }

        /// <summary>밀기 전 손 위치를 기준 본마다 기록함.</summary>
        internal void Record(int frame, Vector3 handPosition)
        {
            for (int anchor = 0; anchor < _anchors.Length; anchor++)
            {
                // 본 스케일이 1이 아닌 모델에서도 월드 길이로 재도록 회전만 되돌림.
                Quaternion rotation = _anchors[anchor].rotation;
                _handInAnchor[anchor][frame] = Quaternion.Inverse(rotation) * (handPosition - _anchors[anchor].position);
                _anchorRotations[anchor][frame] = rotation;
            }
        }

        /// <summary>
        /// 접촉 유지 구간을 찾아 그 안의 밀어낼 벡터를 고르게 함. isMissing은 상한 초과로 버려 0으로 남은 프레임으로, 구간을 끊지 않고 이웃 값으로 채움.
        /// </summary>
        internal void Stabilize(Vector3[] pushes, bool[] isMissing)
        {
            _segments = FindSegments(pushes, isMissing, _handInAnchor, _settings);
            Smooth(pushes, _segments, _anchorRotations, _settings.SigmaFrames, true);
        }

        /// <summary>앞서 찾은 구간 안에서 다른 궤적(손바닥 추가 밀기)도 같은 기준으로 고르게 함. 0도 잰 값으로 취급함.</summary>
        internal void SmoothHeld(Vector3[] values) =>
            Smooth(values, _segments, _anchorRotations, _settings.SigmaFrames, false);

        /// <summary>
        /// 앞서 찾은 구간마다 손가락 굽힘 각(stride 프레임마다 잰 값)을 값 하나로 고정한 사본을 돌려줌.
        /// 프레임마다 다시 푼 각도를 따라가면 가만히 짚은 손의 손가락이 꼼지락거림(2026-12-18 실측: 끝 속도가 원본의 2~9배).
        /// </summary>
        internal float[] HoldCurls(float[] curls, bool[] isMissing, int stride, float[] extendLimits) =>
            HoldConstant(curls, isMissing, _segments, stride, extendLimits);

        /// <summary>
        /// 구간 안 측정값 중 펴는 쪽(작은 값)에서 HeldCurlQuantile 위치의 값으로 구간 전체를 채움. isMissing(재지 못한 프레임)은 고를 때 뺌.
        /// extendLimits(프레임별 펴기 한계, 0 이하)를 주면 구간에서 가장 엄격한 한계보다 더 펴지 않음.
        /// 측정 프레임 사이는 건드리지 않음(궤적을 만들 때 보간됨).
        /// </summary>
        internal static float[] HoldConstant(float[] values, bool[] isMissing, List<Segment> segments, int stride, float[] extendLimits)
        {
            float[] held = (float[])values.Clone();
            var measured = new List<float>();
            foreach (Segment segment in segments)
            {
                measured.Clear();
                float strictestLimit = float.NegativeInfinity;
                int first = (segment.Start + stride - 1) / stride * stride;
                for (int frame = first; frame <= segment.End; frame += stride)
                {
                    if (isMissing != null && isMissing[frame]) continue;
                    measured.Add(values[frame]);
                    if (extendLimits != null) strictestLimit = Mathf.Max(strictestLimit, extendLimits[frame]);
                }
                if (measured.Count == 0) continue;
                measured.Sort();
                float value = measured[Mathf.FloorToInt((measured.Count - 1) * HeldCurlQuantile)];
                if (value < 0f) value = Mathf.Max(value, Mathf.Min(strictestLimit, 0f));
                for (int frame = first; frame <= segment.End; frame += stride)
                    held[frame] = value;
            }
            return held;
        }

        /// <summary>
        /// 밀기가 이어지는 구간 중, 기준 본 하나에서라도 손이 느리게 움직여 보이는 부분을 접촉 유지 구간으로 고름.
        /// 기준 본은 구간 안 평균 속도가 가장 낮은 것.
        /// </summary>
        internal static List<Segment> FindSegments(Vector3[] pushes, bool[] isMissing, Vector3[][] handInAnchor, Settings settings)
        {
            int frames = pushes.Length;
            var isHeld = new bool[frames];
            int lastActive = int.MinValue / 2;
            for (int frame = 0; frame < frames; frame++)
            {
                bool isActive = pushes[frame].sqrMagnitude > NegligibleSquaredLength || (isMissing != null && isMissing[frame]);
                if (!isActive)
                    continue;
                // 짧은 틈은 앞 접촉과 이어 붙임.
                int gapStart = frame - lastActive - 1 <= settings.MaximumGapFrames ? lastActive + 1 : frame;
                for (int i = Mathf.Max(0, gapStart); i <= frame; i++)
                    isHeld[i] = SlowestAnchorMove(handInAnchor, i) <= settings.MaximumMovePerFrame;
                lastActive = frame;
            }
            var segments = new List<Segment>();
            for (int start = 0; start < frames; start++)
            {
                if (!isHeld[start])
                    continue;
                int end = start;
                while (end + 1 < frames && isHeld[end + 1]) end++;
                if (end - start + 1 >= settings.MinimumFrames)
                    segments.Add(new Segment(start, end, SteadiestAnchor(handInAnchor, start, end)));
                start = end;
            }
            return segments;
        }

        private static float SlowestAnchorMove(Vector3[][] handInAnchor, int frame)
        {
            float slowest = float.PositiveInfinity;
            for (int anchor = 0; anchor < handInAnchor.Length; anchor++)
                slowest = Mathf.Min(slowest, MovePerFrame(handInAnchor[anchor], frame));
            return slowest;
        }

        // 앞뒤 프레임 사이 이동의 절반. 끝 프레임은 있는 쪽만 씀.
        private static float MovePerFrame(Vector3[] positions, int frame)
        {
            int previous = Mathf.Max(0, frame - 1), next = Mathf.Min(positions.Length - 1, frame + 1);
            return next > previous ? Vector3.Distance(positions[next], positions[previous]) / (next - previous) : 0f;
        }

        private static int SteadiestAnchor(Vector3[][] handInAnchor, int start, int end)
        {
            int steadiest = 0;
            float least = float.PositiveInfinity;
            for (int anchor = 0; anchor < handInAnchor.Length; anchor++)
            {
                float sum = 0f;
                for (int frame = start; frame <= end; frame++) sum += MovePerFrame(handInAnchor[anchor], frame);
                if (sum < least) { least = sum; steadiest = anchor; }
            }
            return steadiest;
        }

        /// <summary>
        /// 구간마다 값을 기준 본 좌표로 옮겨 가우시안 평균을 낸 뒤 월드로 되돌림. 기준 본이 돌아도 몸에서 본 밀어낼 방향이 유지됨.
        /// skipsZero면 0(잰 틈과 버린 프레임)은 평균에서 빼고 이웃 값으로 채움.
        /// </summary>
        internal static void Smooth(
            Vector3[] values, List<Segment> segments, Quaternion[][] anchorRotations, float sigmaFrames, bool skipsZero)
        {
            int radius = Mathf.CeilToInt(sigmaFrames * 3f);
            float denominator = 2f * sigmaFrames * sigmaFrames;
            foreach (Segment segment in segments)
            {
                Quaternion[] rotations = anchorRotations[segment.Anchor];
                int length = segment.End - segment.Start + 1;
                var local = new Vector3[length];
                var isValid = new bool[length];
                for (int i = 0; i < length; i++)
                {
                    int frame = segment.Start + i;
                    isValid[i] = !skipsZero || values[frame].sqrMagnitude > NegligibleSquaredLength;
                    local[i] = Quaternion.Inverse(rotations[frame]) * values[frame];
                }
                for (int i = 0; i < length; i++)
                {
                    Vector3 sum = Vector3.zero;
                    float weightSum = 0f;
                    for (int j = Mathf.Max(0, i - radius); j <= Mathf.Min(length - 1, i + radius); j++)
                    {
                        if (!isValid[j]) continue;
                        float weight = Mathf.Exp(-((j - i) * (j - i)) / denominator);
                        sum += weight * local[j];
                        weightSum += weight;
                    }
                    // 창 안에 잰 값이 없으면 원래 값을 둠.
                    if (weightSum > 0f)
                        values[segment.Start + i] = rotations[segment.Start + i] * (sum / weightSum);
                }
            }
        }
    }
}
