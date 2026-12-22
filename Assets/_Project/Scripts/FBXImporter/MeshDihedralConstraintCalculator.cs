using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 서로 이웃한 두 삼각형의 급접힘을 제한하는 위치 보정값을 계산함.
    /// </summary>
    internal static class MeshDihedralConstraintCalculator
    {
        private const float MinimumEdgeLength = 0.000001f;
        private const float MinimumNormalSquaredMagnitude = 0.0000000000000001f;

        internal static bool TryCalculateAngleDegrees(
            Vector3 opposite0,
            Vector3 opposite1,
            Vector3 edge0,
            Vector3 edge1,
            out float angleDegrees)
        {
            angleDegrees = 0f;
            if (!TryCalculateUnitNormals(
                    opposite0,
                    opposite1,
                    edge0,
                    edge1,
                    out Vector3 normal0,
                    out Vector3 normal1))
            {
                return false;
            }

            angleDegrees = Mathf.Acos(Mathf.Clamp(
                Vector3.Dot(normal0, normal1),
                -1f,
                1f)) * Mathf.Rad2Deg;
            return IsFinite(angleDegrees);
        }

        internal static bool TryCalculateCorrections( Vector3 opposite0, Vector3 opposite1, Vector3 edge0, Vector3 edge1, float maximumAngleDegrees, float stiffness, out Vector3 opposite0Correction, out Vector3 opposite1Correction, out Vector3 edge0Correction, out Vector3 edge1Correction)
        {
            opposite0Correction = Vector3.zero;
            opposite1Correction = Vector3.zero;
            edge0Correction = Vector3.zero;
            edge1Correction = Vector3.zero;
            if (!AreFinite(opposite0, opposite1, edge0, edge1) || !IsFinite(maximumAngleDegrees) || !IsFinite(stiffness) || maximumAngleDegrees < 0f || maximumAngleDegrees > 180f || stiffness <= 0f)
            {
                return false; }
            if (!TryBuildGeometry( opposite0, opposite1, edge0, edge1, out DihedralGeometry geometry))
            {
                return false; }
            float currentAngleRadians = Mathf.Acos(Mathf.Clamp( Vector3.Dot(geometry.unitNormal0, geometry.unitNormal1), -1f, 1f));
            float maximumAngleRadians = maximumAngleDegrees * Mathf.Deg2Rad;
            if (!IsFinite(currentAngleRadians) || currentAngleRadians <= maximumAngleRadians)
            {
                return false; }
            return TryBuildCorrections(
                geometry, currentAngleRadians, maximumAngleRadians, stiffness,
                out opposite0Correction, out opposite1Correction,
                out edge0Correction, out edge1Correction);
        }

        // 람다를 풀어 네 정점의 보정 벡터를 만들고 유한성을 검증함.
        static bool TryBuildCorrections(
            DihedralGeometry geometry, float currentAngleRadians,
            float maximumAngleRadians, float stiffness,
            out Vector3 opposite0Correction, out Vector3 opposite1Correction,
            out Vector3 edge0Correction, out Vector3 edge1Correction)
        {
            opposite0Correction = Vector3.zero;
            opposite1Correction = Vector3.zero;
            edge0Correction = Vector3.zero;
            edge1Correction = Vector3.zero;
            if (!TrySolveLambda( geometry, currentAngleRadians, maximumAngleRadians, stiffness, out float lambda))
            {
                return false; }
            opposite0Correction = -lambda * geometry.gradient0;
            opposite1Correction = -lambda * geometry.gradient1;
            edge0Correction = -lambda * geometry.gradient2;
            edge1Correction = -lambda * geometry.gradient3;
            if (AreFinite( opposite0Correction, opposite1Correction, edge0Correction, edge1Correction))
            {
                return true; }
            opposite0Correction = Vector3.zero;
            opposite1Correction = Vector3.zero;
            edge0Correction = Vector3.zero;
            edge1Correction = Vector3.zero;
            return false; }

        static bool TrySolveLambda(
            DihedralGeometry geometry, float currentAngleRadians,
            float maximumAngleRadians, float stiffness, out float lambda)
        {
            lambda = 0f;
            float gradientSquaredSum =
                geometry.gradient0.sqrMagnitude +
                geometry.gradient1.sqrMagnitude +
                geometry.gradient2.sqrMagnitude +
                geometry.gradient3.sqrMagnitude;
            if (!IsFinite(gradientSquaredSum) ||
                gradientSquaredSum < MinimumNormalSquaredMagnitude)
            {
                return false;
            }

            lambda =
                (currentAngleRadians - maximumAngleRadians) /
                gradientSquaredSum * Mathf.Clamp01(stiffness);
            if (Vector3.Dot(
                    Vector3.Cross(geometry.unitNormal0, geometry.unitNormal1),
                    geometry.sharedEdge) > 0f)
            {
                lambda = -lambda;
            }
            return true;
        }

        // 두 면의 법선·그라디언트를 한 번에 계산하는 중간 기하 묶음.
        struct DihedralGeometry
        {
            public Vector3 sharedEdge;
            public Vector3 unitNormal0;
            public Vector3 unitNormal1;
            public Vector3 gradient0;
            public Vector3 gradient1;
            public Vector3 gradient2;
            public Vector3 gradient3;
        }

        static bool TryBuildGeometry(
            Vector3 opposite0, Vector3 opposite1, Vector3 edge0, Vector3 edge1,
            out DihedralGeometry geometry)
        {
            geometry = default;
            Vector3 sharedEdge = edge1 - edge0;
            float sharedEdgeLength = sharedEdge.magnitude;
            if (sharedEdgeLength < MinimumEdgeLength)
            {
                return false;
            }
            Vector3 unscaledNormal0 = Vector3.Cross( edge0 - opposite0, edge1 - opposite0);
            Vector3 unscaledNormal1 = Vector3.Cross( edge1 - opposite1, edge0 - opposite1);
            float normal0SquaredMagnitude = unscaledNormal0.sqrMagnitude;
            float normal1SquaredMagnitude = unscaledNormal1.sqrMagnitude;
            if (normal0SquaredMagnitude < MinimumNormalSquaredMagnitude || normal1SquaredMagnitude < MinimumNormalSquaredMagnitude)
            {
                return false;
            }
            geometry.sharedEdge = sharedEdge;
            geometry.gradient0 = sharedEdgeLength * (unscaledNormal0 / normal0SquaredMagnitude);
            geometry.gradient1 = sharedEdgeLength * (unscaledNormal1 / normal1SquaredMagnitude);
            float inverseEdgeLength = 1f / sharedEdgeLength;
            geometry.gradient2 = Vector3.Dot(opposite0 - edge1, sharedEdge) * inverseEdgeLength * (unscaledNormal0 / normal0SquaredMagnitude) + Vector3.Dot(opposite1 - edge1, sharedEdge) * inverseEdgeLength * (unscaledNormal1 / normal1SquaredMagnitude);
            geometry.gradient3 = Vector3.Dot(edge0 - opposite0, sharedEdge) * inverseEdgeLength * (unscaledNormal0 / normal0SquaredMagnitude) + Vector3.Dot(edge0 - opposite1, sharedEdge) * inverseEdgeLength * (unscaledNormal1 / normal1SquaredMagnitude);
            geometry.unitNormal0 = unscaledNormal0 / Mathf.Sqrt(normal0SquaredMagnitude);
            geometry.unitNormal1 = unscaledNormal1 / Mathf.Sqrt(normal1SquaredMagnitude);
            return true; }

        private static bool TryCalculateUnitNormals(
            Vector3 opposite0,
            Vector3 opposite1,
            Vector3 edge0,
            Vector3 edge1,
            out Vector3 normal0,
            out Vector3 normal1)
        {
            normal0 = Vector3.zero;
            normal1 = Vector3.zero;
            if (!AreFinite(opposite0, opposite1, edge0, edge1))
            {
                return false;
            }
            Vector3 candidate0 = Vector3.Cross(
                edge0 - opposite0,
                edge1 - opposite0);
            Vector3 candidate1 = Vector3.Cross(
                edge1 - opposite1,
                edge0 - opposite1);
            if (candidate0.sqrMagnitude < MinimumNormalSquaredMagnitude ||
                candidate1.sqrMagnitude < MinimumNormalSquaredMagnitude)
            {
                return false;
            }
            normal0 = candidate0 / Mathf.Sqrt(candidate0.sqrMagnitude);
            normal1 = candidate1 / Mathf.Sqrt(candidate1.sqrMagnitude);
            return true; }

        private static bool AreFinite(
            Vector3 value0,
            Vector3 value1,
            Vector3 value2,
            Vector3 value3)
        {
            return IsFinite(value0) &&
                   IsFinite(value1) &&
                   IsFinite(value2) &&
                   IsFinite(value3);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) &&
                   IsFinite(value.y) &&
                   IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
