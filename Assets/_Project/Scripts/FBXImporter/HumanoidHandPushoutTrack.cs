using System;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 프레임별 손 밀어낼 벡터를 시간 평활해 재생 중 튀지 않는 밀어내기 궤적을 만듦.
    /// 크기는 이웃 최대값으로 감싼 뒤 가우시안으로 펴서 관통 프레임 앞뒤로 서서히 들어가고 빠지게 함.
    /// </summary>
    internal sealed class HumanoidHandPushoutTrack
    {
        // 크기 포락 반경(프레임). 관통 시작 전에 미리 밀기 시작해 순간 이동을 막음.
        private const int EnvelopeRadius = 3;
        // 가우시안 σ=2 프레임, 반경 3σ.
        private const int GaussianRadius = 6;
        private const float GaussianDenominator = 8f;
        // 이웃 평균과 반대 방향인 원시 벡터는 반대편 면을 최근접으로 잡은 오측정으로 보고 방향 평균에서 뺌.
        private const float MinimumDirectionAgreement = 0f;
        private const float NegligibleSquaredLength = 1e-12f;
        // 밀어내기의 프레임당 변화 상한. 2026-11-30 전 클립 계측에서 방향 급회전·급상승 구간이 손목 15mm 초과 튐 3건을 만든 값보다 낮게 둠.
        private const float MaximumChangePerFrameMeters = 0.008f;

        private readonly Vector3[] _pushes;

        private HumanoidHandPushoutTrack(Vector3[] pushes) => _pushes = pushes;

        internal int FrameCount => _pushes.Length;

        /// <summary>
        /// 원시 벡터를 평활함. 밀어낼 프레임이 하나도 없으면 null.
        /// ceilings가 있으면 프레임별 크기 상한으로 씀(소매 날개 접힘 상한). 상한도 프레임당 변화 상한 이내로 깎아 크기가 튀지 않게 함.
        /// </summary>
        internal static HumanoidHandPushoutTrack Build(Vector3[] raw, float[] ceilings = null)
        {
            if (raw == null || Array.TrueForAll(raw, push => push.sqrMagnitude <= NegligibleSquaredLength))
                return null;
            float[] envelope = SmoothMagnitudes(raw);
            DilateMagnitudes(envelope);
            if (ceilings != null) ApplyCeilings(envelope, ceilings);
            Vector3[] firstDirections = SmoothDirections(raw, null);
            Vector3[] directions = SmoothDirections(raw, firstDirections);
            FillMissingDirections(directions);
            var pushes = new Vector3[raw.Length];
            for (int i = 0; i < raw.Length; i++)
                pushes[i] = directions[i] * envelope[i];
            LimitChangePerFrame(pushes);
            return new HumanoidHandPushoutTrack(pushes);
        }

        /// <summary>
        /// 두 궤적을 프레임별로 더함(손 밀기 + 손바닥 추가 밀기). 한쪽이 없으면 다른 쪽 그대로.
        /// 따로 평활한 두 궤적의 합은 크기 상한과 프레임당 변화 상한을 넘을 수 있어 다시 묶음.
        /// </summary>
        internal static HumanoidHandPushoutTrack Sum(HumanoidHandPushoutTrack first, HumanoidHandPushoutTrack second, float maximumMeters)
        {
            if (first == null || second == null)
                return first ?? second;
            var pushes = new Vector3[Mathf.Max(first._pushes.Length, second._pushes.Length)];
            for (int i = 0; i < pushes.Length; i++)
                pushes[i] = Vector3.ClampMagnitude(first.Sample(i) + second.Sample(i), maximumMeters);
            LimitChangePerFrame(pushes);
            return new HumanoidHandPushoutTrack(pushes);
        }

        // 크기를 앞뒤로 부풀려 프레임당 증감을 상한 이내로 만듦. 줄이지 않고 키우기만 해서 큰 관통 앞에서 미리 밀기 시작하고 늦게 놓음.
        private static void DilateMagnitudes(float[] magnitudes)
        {
            for (int i = 1; i < magnitudes.Length; i++)
                magnitudes[i] = Mathf.Max(magnitudes[i], magnitudes[i - 1] - MaximumChangePerFrameMeters);
            for (int i = magnitudes.Length - 2; i >= 0; i--)
                magnitudes[i] = Mathf.Max(magnitudes[i], magnitudes[i + 1] - MaximumChangePerFrameMeters);
        }

        // 상한을 앞뒤로 변화 상한만큼만 풀리게 깎은 뒤 크기를 그 아래로 묶음. 두 값 모두 프레임당 변화가 상한 이내라 결과도 그러함.
        private static void ApplyCeilings(float[] magnitudes, float[] ceilings)
        {
            var eroded = (float[])ceilings.Clone();
            for (int i = 1; i < eroded.Length; i++)
                eroded[i] = Mathf.Min(eroded[i], eroded[i - 1] + MaximumChangePerFrameMeters);
            for (int i = eroded.Length - 2; i >= 0; i--)
                eroded[i] = Mathf.Min(eroded[i], eroded[i + 1] + MaximumChangePerFrameMeters);
            for (int i = 0; i < magnitudes.Length && i < eroded.Length; i++)
                magnitudes[i] = Mathf.Min(magnitudes[i], eroded[i]);
        }

        // 팽창으로 크기가 생긴 앞뒤 프레임은 방향 평균 창 밖이라 방향이 0이므로 가장 가까운 방향을 이어 씀.
        private static void FillMissingDirections(Vector3[] directions)
        {
            for (int i = 1; i < directions.Length; i++)
                if (directions[i] == Vector3.zero) directions[i] = directions[i - 1];
            for (int i = directions.Length - 2; i >= 0; i--)
                if (directions[i] == Vector3.zero) directions[i] = directions[i + 1];
        }

        // 크기 변화는 이미 상한 이내이므로 남은 방향 급회전만 앞 프레임 기준으로 깎음.
        private static void LimitChangePerFrame(Vector3[] pushes)
        {
            for (int i = 1; i < pushes.Length; i++)
                pushes[i] = pushes[i - 1] + Vector3.ClampMagnitude(pushes[i] - pushes[i - 1], MaximumChangePerFrameMeters);
        }

        /// <summary>프레임 사이는 선형 보간, 범위 밖은 끝 프레임 값(클립 끝 반올림 오차에서 손이 다시 파묻히지 않게 함).</summary>
        internal Vector3 Sample(float frame)
        {
            if (float.IsNaN(frame))
                return Vector3.zero;
            frame = Mathf.Clamp(frame, 0f, _pushes.Length - 1);
            int lower = Mathf.Min((int)frame, _pushes.Length - 1);
            int upper = Mathf.Min(lower + 1, _pushes.Length - 1);
            return Vector3.Lerp(_pushes[lower], _pushes[upper], frame - lower);
        }

        internal void WriteCacheIdentity(System.IO.BinaryWriter writer)
        {
            writer.Write(_pushes.Length);
            foreach (Vector3 push in _pushes)
            {
                writer.Write(push.x);
                writer.Write(push.y);
                writer.Write(push.z);
            }
        }

        private static float[] SmoothMagnitudes(Vector3[] raw)
        {
            int last = raw.Length - 1;
            var envelope = new float[raw.Length];
            for (int frame = 0; frame < raw.Length; frame++)
            {
                float sum = 0f, weightSum = 0f;
                for (int k = -GaussianRadius; k <= GaussianRadius; k++)
                {
                    int center = Mathf.Clamp(frame + k, 0, last);
                    float peak = 0f;
                    for (int j = -EnvelopeRadius; j <= EnvelopeRadius; j++)
                        peak = Mathf.Max(peak, raw[Mathf.Clamp(center + j, 0, last)].magnitude);
                    float weight = Mathf.Exp(-(k * k) / GaussianDenominator);
                    sum += weight * peak;
                    weightSum += weight;
                }
                envelope[frame] = sum / weightSum;
            }
            return envelope;
        }

        private static Vector3[] SmoothDirections(Vector3[] raw, Vector3[] agreement)
        {
            int last = raw.Length - 1;
            var directions = new Vector3[raw.Length];
            for (int frame = 0; frame < raw.Length; frame++)
            {
                Vector3 sum = Vector3.zero;
                for (int k = -GaussianRadius; k <= GaussianRadius; k++)
                {
                    Vector3 push = raw[Mathf.Clamp(frame + k, 0, last)];
                    bool opposesNeighbours = agreement != null &&
                        Vector3.Dot(push, agreement[frame]) < MinimumDirectionAgreement;
                    if (!opposesNeighbours)
                        sum += Mathf.Exp(-(k * k) / GaussianDenominator) * push;
                }
                directions[frame] = sum.sqrMagnitude > NegligibleSquaredLength ? sum.normalized : Vector3.zero;
            }
            return directions;
        }
    }
}
