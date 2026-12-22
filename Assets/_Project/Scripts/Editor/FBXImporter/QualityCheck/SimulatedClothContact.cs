using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 물리로 움직인 천(구운 메시 정점)에 점이 파고든 깊이를 재는 순수 계산.
    /// 본을 따라가는 접촉 표면(HumanoidContactSurface)은 치마 재질을 빼고 재므로, 화면에 보이는 치마는 이쪽으로 잼.
    /// </summary>
    internal static class SimulatedClothContact
    {
        /// <summary>
        /// 몸 세로축에서 멀어지는 쪽을 바깥으로 맞춘 법선. 안감처럼 안쪽을 보는 면도 바깥 기준 깊이로 재게 함.
        /// </summary>
        internal static Vector3 OutwardNormal(Vector3 vertex, Vector3 normal, Vector3 axisPoint)
        {
            Vector3 radial = vertex - axisPoint;
            radial.y = 0f;
            return Vector3.Dot(normal, radial) < 0f ? -normal : normal;
        }

        /// <summary>
        /// 점이 최근접 천 정점 바로 아래(수직 투영 안쪽)에 있을 때의 깊이(m). 가장자리 밖으로 비스듬히 벗어난 점은 0.
        /// 덮임 기준은 HumanoidContactSurface와 같게 둬 두 측정을 견줄 수 있게 함.
        /// </summary>
        internal static float CoveredDepth(HumanoidContactHit hit, Vector3 point)
        {
            float depth = hit.DepthOf(point);
            if (depth <= 0f) return 0f;
            float lateral = Vector3.ProjectOnPlane(point - hit.Point, hit.Normal).magnitude;
            return lateral <= depth ? depth : 0f;
        }
    }
}
