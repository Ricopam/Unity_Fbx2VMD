using System;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 프레임별 손가락 굽힘 변화량(도)을 시간 평활해 재생 중 손가락이 떨리지 않는 궤적을 만듦.
    /// 프레임마다 따로 푼 값은 접촉 경계에서 수십 도씩 튀므로 가우시안으로 편 뒤 프레임당 변화를 묶음.
    /// </summary>
    internal sealed class HumanoidFingerCurlTrack
    {
        // 가우시안 σ=2 프레임, 반경 3σ(손 밀어내기 궤적과 같은 폭).
        private const int GaussianRadius = 6;
        private const float GaussianDenominator = 8f;
        private const float NegligibleDegrees = 0.01f;
        // 평활 전에 이웃 프레임의 가장 작은 값으로 감싸는 반경. 짧은 접촉의 펴기가 평활로 깎여 손가락이 잠긴 채 남는 것을 막음.
        private const int EnvelopeRadius = 2;
        // 2026-12-10 구간 시험(f7060-7220)에서 사용자가 떨림 없다고 본 값이 프레임당 최대 8.6도였고 그보다 낮게 둠.
        private const float MaximumChangePerFrameDegrees = 6f;

        // 굽힘 탐색이 손 밀기 측정보다 비싸 한 프레임씩 건너 재고 사이는 보간함(평활 폭 σ=2 프레임보다 좁음).
        internal const int MeasureFrameStride = 2;

        private readonly float[] _curls;

        private HumanoidFingerCurlTrack(float[] curls) => _curls = curls;

        /// <summary>
        /// 측정 간격마다 잰 원시 변화량의 사이 프레임을 채우고 평활함. 굽힐 프레임이 하나도 없으면 null.
        /// <paramref name="extendLimits"/>(측정 프레임별 펴기 한계, 0 이하)를 주면 평활로 번진 펴기가 이웃 프레임의 한계를 넘지 않게 묶음.
        /// </summary>
        internal static HumanoidFingerCurlTrack Build(float[] raw, float[] extendLimits = null)
        {
            if (raw == null || Array.TrueForAll(raw, curl => Mathf.Abs(curl) <= NegligibleDegrees))
                return null;
            int last = raw.Length - 1;
            raw = (float[])raw.Clone();
            for (int frame = 0; frame <= last; frame++)
            {
                int previous = frame - frame % MeasureFrameStride;
                int next = Mathf.Min(previous + MeasureFrameStride, last - last % MeasureFrameStride);
                if (frame != previous)
                    raw[frame] = Mathf.Lerp(raw[previous], raw[next], (float)(frame - previous) / MeasureFrameStride);
            }
            float[] envelope = Envelope(raw);
            if (extendLimits != null) LimitExtension(envelope, extendLimits);
            var curls = new float[raw.Length];
            for (int frame = 0; frame < raw.Length; frame++)
            {
                float sum = 0f, weightSum = 0f;
                for (int k = -GaussianRadius; k <= GaussianRadius; k++)
                {
                    float weight = Mathf.Exp(-(k * k) / GaussianDenominator);
                    sum += weight * envelope[Mathf.Clamp(frame + k, 0, last)];
                    weightSum += weight;
                }
                curls[frame] = sum / weightSum;
            }
            for (int frame = 1; frame < curls.Length; frame++)
                curls[frame] = curls[frame - 1] +
                    Mathf.Clamp(curls[frame] - curls[frame - 1], -MaximumChangePerFrameDegrees, MaximumChangePerFrameDegrees);
            return new HumanoidFingerCurlTrack(curls);
        }

        // 이웃의 최소값을 씀. 펴기(음수)는 앞뒤로 넓어지고, 굽히기(양수)는 좁아져 더 가까운 이웃 프레임에서 표면을 넘지 않음.
        private static float[] Envelope(float[] raw)
        {
            var envelope = new float[raw.Length];
            for (int frame = 0; frame < raw.Length; frame++)
            {
                float minimum = float.PositiveInfinity;
                for (int k = -EnvelopeRadius; k <= EnvelopeRadius; k++)
                    minimum = Mathf.Min(minimum, raw[Mathf.Clamp(frame + k, 0, raw.Length - 1)]);
                envelope[frame] = minimum;
            }
            return envelope;
        }

        // 평활 반경 안 이웃 중 가장 엄격한 한계로 묶어, 가우시안 평균이 어느 프레임의 한계도 넘지 않게 함.
        private static void LimitExtension(float[] envelope, float[] extendLimits)
        {
            for (int frame = 0; frame < envelope.Length; frame++)
            {
                float limit = float.NegativeInfinity;
                for (int k = -GaussianRadius; k <= GaussianRadius; k++)
                    limit = Mathf.Max(limit, extendLimits[Mathf.Clamp(frame + k, 0, envelope.Length - 1)]);
                envelope[frame] = Mathf.Max(envelope[frame], Mathf.Min(limit, 0f));
            }
        }

        /// <summary>프레임 사이는 선형 보간, 범위 밖은 끝 프레임 값.</summary>
        internal float Sample(float frame)
        {
            if (float.IsNaN(frame))
                return 0f;
            frame = Mathf.Clamp(frame, 0f, _curls.Length - 1);
            int lower = Mathf.Min((int)frame, _curls.Length - 1);
            int upper = Mathf.Min(lower + 1, _curls.Length - 1);
            return Mathf.Lerp(_curls[lower], _curls[upper], frame - lower);
        }

        internal void WriteCacheIdentity(System.IO.BinaryWriter writer)
        {
            writer.Write(_curls.Length);
            foreach (float curl in _curls) writer.Write(curl);
        }
    }
}
