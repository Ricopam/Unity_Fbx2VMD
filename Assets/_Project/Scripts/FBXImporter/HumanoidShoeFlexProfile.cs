using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 신발의 발·발가락 가중치 혼합 띠를 재고, 사람 신발처럼 발볼에서 접히도록 새 발가락 비율을 계산함(순수 계산).
    /// 진행 위치는 발 뒤(0)~앞(1), 높이는 밑창(0)~발등(1)로 정규화한 값을 받음.
    /// </summary>
    internal static class HumanoidShoeFlexProfile
    {
        // 사람 신발이 접히는 영역 폭(발 길이 대비). 이보다 넓게 섞인 모델만 다시 나눔.
        internal const float ReferenceBandWidth = 0.14f;
        // 밑창은 좁게 접고 발등은 넓게 둬 접히는 안쪽 면이 눌려 뒤집히지 않게 함(시뮬레이션 뒤집힘 0 확인값).
        // 밑창을 0.10으로 더 좁히면 한 줄에서 날카롭게 꺾여 발이 부러진 것처럼 보임(30도 꺾을 때 밑창 늘어남 2.18배, 0.22는 1.52배).
        internal const float SoleBandWidth = 0.22f;
        internal const float TopBandWidth = 0.40f;
        // 발볼은 바깥쪽이 안쪽보다 뒤에 있어 신발도 비스듬한 선으로 접힘. 모델이 섞던 중심에서 뒤로 옮기는 거리(발 길이 대비).
        // YYB에서 접히는 선이 발 길이의 66~72%가 돼, 사람 신발이 접히는 자리(62~76%, 가운데 69%)와 맞음.
        internal const float InnerCenterShift = 0.024f;
        internal const float OuterCenterShift = 0.084f;
        private const int BandBinCount = 20;
        private const int CenterBinCount = 40;
        private const int MinimumSampleCount = 50;
        private const float BandStartWeight = 0.1f;
        private const float BandEndWeight = 0.9f;

        internal readonly struct Band
        {
            internal readonly bool IsValid;
            internal readonly float Start;
            internal readonly float End;
            internal float Width => End - Start;

            internal Band(float start, float end)
            {
                IsValid = true;
                Start = start;
                End = end;
            }
        }

        // 완전한 발가락 구간이 없거나 뒤꿈치 쪽 1/4에 발가락 가중치가 있으면 판정 불가로 둠.
        internal static Band MeasureBand(IReadOnlyList<float> progress, IReadOnlyList<float> toeShares)
        {
            if (!HasEnoughSamples(progress, toeShares)) return default;
            float[] means = AverageByBin(progress, toeShares, BandBinCount);
            int start = -1, end = -1;
            for (int bin = 0; bin < BandBinCount && end < 0; bin++)
            {
                float mean = means[bin];
                if (float.IsNaN(mean)) continue;
                bool isHeelQuarter = bin < BandBinCount / 4;
                if (isHeelQuarter && mean >= BandStartWeight) return default;
                if (start < 0 && mean >= BandStartWeight) start = bin;
                if (mean >= BandEndWeight) end = bin;
            }
            if (start < 0 || end < 0) return default;
            return new Band((start + 0.5f) / BandBinCount, (end + 0.5f) / BandBinCount);
        }

        // 발가락 비율 평균이 처음 0.5를 넘는 진행 위치(구간 중심 사이 선형 보간). 원래 접히는 중심을 유지하기 위함.
        internal static float MeasureCenter(IReadOnlyList<float> progress, IReadOnlyList<float> toeShares)
        {
            if (!HasEnoughSamples(progress, toeShares)) return float.NaN;
            float[] means = AverageByBin(progress, toeShares, CenterBinCount);
            int previous = -1;
            for (int bin = 0; bin < CenterBinCount; bin++)
            {
                if (float.IsNaN(means[bin])) continue;
                if (means[bin] >= 0.5f && previous >= 0)
                {
                    float t = Mathf.InverseLerp(means[previous], means[bin], 0.5f);
                    return Mathf.Lerp((previous + 0.5f) / CenterBinCount, (bin + 0.5f) / CenterBinCount, t);
                }
                if (means[bin] >= 0.5f) return (bin + 0.5f) / CenterBinCount;
                previous = bin;
            }
            return float.NaN;
        }

        internal static bool NeedsRewrite(Band band) => band.IsValid && band.Width > ReferenceBandWidth;

        // 발 안쪽(0)에서 바깥쪽(1)으로 갈수록 뒤에서 접히는 중심. 회전축인 발가락 뼈보다 뒤에서 접으면 밑창이 아래로 튀어나오므로 뼈 앞에 둠.
        internal static float ResolveCenter(float measuredCenter, float outward, float toeBoneProgress)
        {
            float shifted = measuredCenter - Mathf.Lerp(InnerCenterShift, OuterCenterShift, outward);
            return Mathf.Max(shifted, Mathf.Min(toeBoneProgress, measuredCenter));
        }

        // 밑창(높이 0)은 좁은 띠, 발등(높이 1)은 넓은 띠로 발가락 비율을 부드럽게 올림.
        internal static float ResolveToeShare(float progress, float height, float center)
        {
            float width = Mathf.Lerp(SoleBandWidth, TopBandWidth, Mathf.Clamp01(height));
            return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(center - width * 0.5f, center + width * 0.5f, progress));
        }

        // 원래 섞이던 정점이나 가장 넓은 새 띠 안의 정점만 다시 나누고, 순수한 발·발가락 정점은 그대로 둠.
        internal static bool ShouldRewrite(float originalShare, float progress, float center)
        {
            bool isBlended = originalShare > 0.001f && originalShare < 0.999f;
            bool isInsideNewBand = Mathf.Abs(progress - center) < TopBandWidth * 0.5f;
            return isBlended || isInsideNewBand;
        }

        private static bool HasEnoughSamples(IReadOnlyList<float> progress, IReadOnlyList<float> toeShares) =>
            progress != null && toeShares != null && progress.Count == toeShares.Count && progress.Count >= MinimumSampleCount;

        // 진행 위치 구간별 발가락 비율 평균. 정점이 없는 구간은 NaN.
        private static float[] AverageByBin(IReadOnlyList<float> progress, IReadOnlyList<float> toeShares, int binCount)
        {
            var sums = new float[binCount];
            var counts = new int[binCount];
            for (int i = 0; i < progress.Count; i++)
            {
                int bin = Mathf.Clamp((int)(progress[i] * binCount), 0, binCount - 1);
                sums[bin] += toeShares[i];
                counts[bin]++;
            }
            for (int bin = 0; bin < binCount; bin++)
                sums[bin] = counts[bin] > 0 ? sums[bin] / counts[bin] : float.NaN;
            return sums;
        }
    }
}
