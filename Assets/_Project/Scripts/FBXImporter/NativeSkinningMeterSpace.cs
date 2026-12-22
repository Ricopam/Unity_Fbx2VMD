using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 표면 보정 솔버는 월드 미터 공간에서 푼다. 솔버의 거리 임계값·수치 하한·에너지 가중치가
    /// 미터 기준이므로, 렌더러 로컬(스케일 제외) 입출력은 이 경계에서만 균일 스케일로 환산한다.
    /// 스케일이 정확히 1이면 입력 배열을 그대로 돌려 기존 결과를 비트 단위로 유지한다.
    /// </summary>
    internal static class NativeSkinningMeterSpace
    {
        // 축별 스케일 차이가 0.1% 이하면 균일로 본다.
        private const float UniformScaleTolerance = 0.001f;

        // 렌더러 lossyScale의 균일 성분(로컬 1단위의 미터 길이). 비균일이면 기하 평균을 쓴다.
        internal static float ResolveMetersPerLocalUnit(Vector3 lossyScale, out bool isUniform)
        {
            float x = Mathf.Abs(lossyScale.x);
            float y = Mathf.Abs(lossyScale.y);
            float z = Mathf.Abs(lossyScale.z);
            float minimum = Mathf.Min(x, Mathf.Min(y, z));
            float maximum = Mathf.Max(x, Mathf.Max(y, z));
            bool isDegenerate = !(minimum > 0f) || float.IsInfinity(maximum);
            if (isDegenerate)
            {
                // 크기 0·비유한 스케일은 환산 근거가 없으므로 환산하지 않는다.
                isUniform = false;
                return 1f;
            }
            isUniform = maximum <= minimum * (1f + UniformScaleTolerance);
            bool isExactlyUniform = x == y && y == z;
            return isExactlyUniform ? x : Mathf.Pow(x * y * z, 1f / 3f);
        }

        internal static Vector3[] ToMeters(Vector3[] localVertices, float metersPerLocalUnit)
        {
            if (localVertices == null || metersPerLocalUnit == 1f)
            {
                return localVertices;
            }
            var meters = new Vector3[localVertices.Length];
            for (int index = 0; index < localVertices.Length; index++)
            {
                meters[index] = localVertices[index] * metersPerLocalUnit;
            }
            return meters;
        }

        // 균일 스케일은 회전을 바꾸지 않으므로 이동 성분(dual = 0.5·t·real)만 비례 환산한다.
        internal static NativeSkinningDualQuaternionTransform[] ToMeters(
            NativeSkinningDualQuaternionTransform[] localTransforms,
            float metersPerLocalUnit)
        {
            if (localTransforms == null || metersPerLocalUnit == 1f)
            {
                return localTransforms;
            }
            var meters = new NativeSkinningDualQuaternionTransform[localTransforms.Length];
            for (int index = 0; index < localTransforms.Length; index++)
            {
                NativeSkinningDualQuaternionTransform transform = localTransforms[index];
                meters[index] = new NativeSkinningDualQuaternionTransform(
                    transform.Real,
                    transform.Dual * metersPerLocalUnit);
            }
            return meters;
        }

        internal static Vector3 ToLocal(Vector3 meters, float metersPerLocalUnit)
        {
            return metersPerLocalUnit == 1f ? meters : meters / metersPerLocalUnit;
        }
    }
}
