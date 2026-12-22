using System.Collections.Generic;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 한 부위(다리·팔·몸통) 근육 곡선이 움직이던 중 한 프레임만 앞 프레임과 같았다가 다음 프레임에 따라잡는 중복 프레임을 찾음.
    /// 몸 위치 기준 감지는 골반이 거의 안 움직이고 다리만 움직일 때 놓침(2026-12-01 satisfaction_2 f10990 다리 변화 0.03,
    /// 앞뒤 1.02·1.17 → 보정이 이 끊김을 늦게 따라가며 정강이 각가속도 18.3도).
    /// </summary>
    internal static class HumanoidFrozenFrameDetector
    {
        // 앞뒤 변화 중 작은 쪽의 이 비율보다 작으면 멈춘 프레임으로 봄.
        private const float FrozenRatio = 0.25f;
        // 멈춤 다음 변화가 멈춤 앞 변화의 이 배수 이상이어야 따라잡기로 봄(중복 프레임이면 약 2배, 감속 중 멈춤과 구분).
        private const float CatchUpRatio = 1.1f;
        // 앞 프레임 변화가 이보다 작으면 거의 정지 구간이라 멈춤으로 보지 않음(근육 단위/프레임, 측정 잡음 배제).
        private const float MinimumMovingStep = 0.05f;
        // 클립 시작 정착 프레임은 보지 않음.
        private const int StartSettleFrames = 5;

        /// <summary>
        /// steps[i] = i-1→i 프레임 사이 부위 곡선 중 가장 크게 바뀐 값. 멈춘 프레임 f(steps[f]≈0, 앞 steps[f-1]은 평소 이상으로 움직임,
        /// 다음 steps[f+1]이 따라잡음) 목록. f는 앞뒤 프레임 사이 보간 대상.
        /// </summary>
        internal static List<int> FindFrozenFrames(IReadOnlyList<float> steps)
        {
            var frozen = new List<int>();
            int count = steps?.Count ?? 0;
            if (count < StartSettleFrames + 3) return frozen;
            float typical = Median(steps);
            for (int f = StartSettleFrames + 1; f < count - 1; f++)
            {
                float before = steps[f - 1], still = steps[f], after = steps[f + 1];
                bool wasMoving = before > typical && before >= MinimumMovingStep;
                bool stopped = still < FrozenRatio * System.Math.Min(before, after);
                bool caughtUp = after >= CatchUpRatio * before;
                if (wasMoving && stopped && caughtUp) frozen.Add(f);
            }
            return frozen;
        }

        private static float Median(IReadOnlyList<float> values)
        {
            var sorted = new List<float>(values);
            sorted.Sort();
            return sorted[sorted.Count / 2];
        }
    }
}
