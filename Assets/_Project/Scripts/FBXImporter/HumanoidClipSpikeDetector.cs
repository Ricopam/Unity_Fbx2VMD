using System;
using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 원본 클립의 몸 위치 궤적에서 모션캡처 글리치(한 프레임 튐, 멈췄다 따라잡기)를 찾아
    /// 앞뒤 경계 프레임 사이를 다시 이어 줄 창을 계산함. 빠른 실제 동작은 주변 속도 대비로 걸러냄.
    /// </summary>
    internal static class HumanoidClipSpikeDetector
    {
        // 주변 속도 중앙값을 재는 범위(프레임)와, 감지 프레임 자체 영향을 빼는 범위.
        private const int MedianRadius = 30;
        private const int ExcludeRadius = 3;
        // 주변이 거의 정지한 구간(정규화 위치/프레임)은 멈춤 판정에서 제외함.
        private const float MinimumMovingMedian = 0.003f;
        // 멈춤: 이동이 주변의 10% 미만인데 다음 프레임이 2.5배를 넘어 몰아서 따라잡음.
        private const float FreezeRatio = 0.1f;
        private const float CatchUpRatio = 2.5f;
        // 튐: 들어오고 나가는 이동이 모두 주변의 3배를 넘고 방향이 거의 반대.
        private const float SpikeRatio = 3f;
        private const float MinimumSpikeStep = 0.01f;
        private const float ReverseCosine = -0.5f;

        /// <summary>보간할 창 목록(양 끝 프레임은 유지, 내부만 교체). 겹치는 창은 합침.</summary>
        internal static List<Vector2Int> FindRepairWindows(IReadOnlyList<Vector3> positions)
        {
            var windows = new List<Vector2Int>();
            int count = positions?.Count ?? 0;
            if (count < 5) return windows;
            float[] steps = new float[count];
            for (int i = 1; i < count; i++) steps[i] = (positions[i] - positions[i - 1]).magnitude;
            for (int i = 2; i < count - 2; i++)
            {
                float median = LocalMedian(steps, i);
                if (IsFreeze(steps, i, median)) Add(windows, i - 1, i + 2);
                else if (IsSpike(positions, i, median)) Add(windows, i - 2, i + 2);
            }
            return Merge(windows, count - 1);
        }

        private static bool IsFreeze(float[] steps, int i, float median) =>
            median > MinimumMovingMedian && steps[i] < FreezeRatio * median && steps[i + 1] > CatchUpRatio * median;

        private static bool IsSpike(IReadOnlyList<Vector3> positions, int i, float median)
        {
            Vector3 incoming = positions[i] - positions[i - 1], outgoing = positions[i + 1] - positions[i];
            float limit = Mathf.Max(MinimumSpikeStep, SpikeRatio * median);
            return incoming.magnitude > limit && outgoing.magnitude > limit &&
                Vector3.Dot(incoming.normalized, outgoing.normalized) < ReverseCosine;
        }

        private static float LocalMedian(float[] steps, int center)
        {
            var window = new List<float>(MedianRadius * 2);
            int start = Math.Max(1, center - MedianRadius), end = Math.Min(steps.Length - 1, center + MedianRadius);
            for (int k = start; k <= end; k++)
                if (Math.Abs(k - center) > ExcludeRadius) window.Add(steps[k]);
            if (window.Count == 0) return 0f;
            window.Sort();
            return window[window.Count / 2];
        }

        private static void Add(List<Vector2Int> windows, int start, int end) => windows.Add(new Vector2Int(start, end));

        // 창을 클립 범위로 자르고 겹치거나 맞닿는 창을 합침. 손목 급전환 감지도 같이 씀.
        internal static List<Vector2Int> Merge(List<Vector2Int> windows, int lastFrame)
        {
            windows.Sort((a, b) => a.x.CompareTo(b.x));
            var merged = new List<Vector2Int>();
            foreach (Vector2Int w in windows)
            {
                var clamped = new Vector2Int(Math.Max(0, w.x), Math.Min(lastFrame, w.y));
                if (merged.Count > 0 && clamped.x <= merged[merged.Count - 1].y)
                    merged[merged.Count - 1] = new Vector2Int(merged[merged.Count - 1].x, Math.Max(merged[merged.Count - 1].y, clamped.y));
                else merged.Add(clamped);
            }
            return merged;
        }
    }
}
