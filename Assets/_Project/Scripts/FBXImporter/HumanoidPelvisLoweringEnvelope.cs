using System;
using System.Collections.Generic;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// 프레임별 골반 낮춤(m, 아래쪽 음수)에 프레임당 변화 상한을 건 하한 포락선을 만듦.
    /// 접지가 요구한 낮춤보다 덜 내리지 않으면서, 낮춤이 한 프레임에 풀리거나 걸리는 튐을
    /// 앞뒤 프레임으로 나눔. 클립 전체로 미리 계산하므로 임의 프레임 평가에도 같은 값을 냄.
    /// </summary>
    internal static class HumanoidPelvisLoweringEnvelope
    {
        /// <summary>
        /// s[i] = min_j(offsets[j] + maximumChangePerFrame * |i - j|).
        /// 1차원 거리 변환(Felzenszwalb·Huttenlocher 2012)의 L1 형태라 앞뒤 2회 순회로 구함.
        /// 유한하지 않은 값과 위쪽 이동(양수)은 낮춤 없음(0)으로 봄.
        /// </summary>
        internal static float[] Build(IReadOnlyList<float> offsets, float maximumChangePerFrame)
        {
            if (offsets == null)
                throw new ArgumentNullException(nameof(offsets));
            if (!(maximumChangePerFrame > 0f) || float.IsInfinity(maximumChangePerFrame))
                throw new ArgumentOutOfRangeException(nameof(maximumChangePerFrame));

            var envelope = new float[offsets.Count];
            for (int i = 0; i < envelope.Length; i++)
            {
                float offset = offsets[i];
                envelope[i] = float.IsNaN(offset) || float.IsInfinity(offset) ? 0f : Math.Min(0f, offset);
            }
            for (int i = 1; i < envelope.Length; i++)
                envelope[i] = Math.Min(envelope[i], envelope[i - 1] + maximumChangePerFrame);
            for (int i = envelope.Length - 2; i >= 0; i--)
                envelope[i] = Math.Min(envelope[i], envelope[i + 1] + maximumChangePerFrame);
            return envelope;
        }

        /// <summary>
        /// 서브프레임 평가를 위해 이웃 프레임 값을 선형 보간함. 빈 포락선이나 NaN은 0.
        /// 범위 밖은 끝값을 유지함 — 클립 끝 시간이 마지막 정수 프레임을 조금 넘어도 낮춤이 한 번에 풀리지 않게 함.
        /// </summary>
        internal static float Sample(IReadOnlyList<float> envelope, float frame)
        {
            if (envelope == null || envelope.Count == 0 || float.IsNaN(frame))
                return 0f;
            if (frame <= 0f)
                return envelope[0];
            int lower = (int)frame;
            if (lower >= envelope.Count - 1)
                return envelope[envelope.Count - 1];
            float t = frame - lower;
            return envelope[lower] + (envelope[lower + 1] - envelope[lower]) * t;
        }
    }
}
