using System;
using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 원본 클립의 손·팔뚝 근육 곡선에서 사람이 낼 수 없는 급전환(모션캡처 팔뚝 비틀림 뒤집힘 등)을 찾아
    /// 앞뒤로 넓힌 창을 돌려줌. 창 안을 경계 사이 보간하면 동작은 남기고 전환만 여러 프레임에 나눔.
    /// 2026-12-01 satisfaction_2 f2442: 손이 4프레임에 약 209도 회전(원본 FBX 자체), 근육 변화 0.99/프레임.
    /// </summary>
    internal static class HumanoidFastTransitionDetector
    {
        // 클립마다 빠르기가 달라 그 클립 자체 분포의 상위 0.1% 값을 기준으로 삼음.
        private const float ReferencePercentile = 0.999f;
        // 상위 0.1% 값의 이 배수를 넘어야 이상 급전환으로 봄. 원래 빠른 클립(상위 0.1%가 1.3~1.9)은 거의 건드리지 않음.
        private const float OutlierRatio = 1.5f;
        // 이보다 작은 근육 변화(프레임당)는 급전환으로 보지 않음.
        private const float MinimumTransitionStep = 0.5f;
        // 전환을 앞뒤로 나눌 프레임 수. 209도 전환이 약 13프레임(60fps 0.22초)에 걸치게 함.
        internal const int SpreadRadius = 6;
        // 클립 첫 프레임들의 시작 자세 정착 변화는 급전환으로 보지 않음(여러 클립 0-3프레임에서 확인).
        private const int StartSettleFrames = 4;
        // 기준값 계산에서 항상 빼는 최상위 변화 수(급전환 자체가 기준이 되는 것 방지).
        private const int ExcludedTopSteps = 10;

        /// <summary>steps[i] = i-1→i 프레임 사이 곡선 묶음의 최대 변화. 보간할 창(양 끝 유지) 목록.</summary>
        internal static List<Vector2Int> FindRetimeWindows(IReadOnlyList<float> steps)
        {
            var windows = new List<Vector2Int>();
            int count = steps?.Count ?? 0;
            if (count < 3) return windows;
            if (count <= StartSettleFrames + 1 + ExcludedTopSteps) return windows;
            float threshold = Mathf.Max(MinimumTransitionStep, OutlierRatio * ReferenceStep(steps));
            for (int i = StartSettleFrames + 1; i < count; i++)
                if (steps[i] > threshold)
                    windows.Add(new Vector2Int(i - 1 - SpreadRadius, i + SpreadRadius));
            return HumanoidClipSpikeDetector.Merge(windows, count - 1);
        }

        // 시작 정착 프레임을 뺀 변화 분포의 상위 0.1% 값. 짧은 클립·여러 프레임 급전환이 기준을 끌어올리지 않게 상위 몇 개는 항상 뺌.
        private static float ReferenceStep(IReadOnlyList<float> steps)
        {
            var sorted = new List<float>();
            for (int i = StartSettleFrames + 1; i < steps.Count; i++) sorted.Add(steps[i]);
            sorted.Sort();
            int rank = Math.Min((int)(sorted.Count * ReferencePercentile), sorted.Count - 1 - ExcludedTopSteps);
            return sorted[Math.Max(0, rank)];
        }
    }
}
