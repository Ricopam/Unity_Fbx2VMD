using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 손 주변의 천 삼각형(구운 메시, 월드 좌표)을 모아 선분이 천을 지나 얼마나 더 들어갔는지 잼.
    /// 최근접 정점 기준 깊이만으로는 손이 천을 뚫은 경우와 들린 치맛단 밑에 들어간 경우가 같은 값으로 나오고,
    /// 접힌 치맛단에서는 깊이가 부풀므로, 손목에서 손 표본까지 가는 길이 천 면을 지난 뒤의 길이로 둘을 가름.
    /// 길은 손뼈를 따라 꺾어 줌. 직선으로 재면 말아 쥔 손 안에 낀 천도 뚫은 것으로 세기 때문임.
    /// </summary>
    internal sealed class SimulatedClothTriangles
    {
        private const float ParallelEpsilon = 1e-12f;
        private readonly List<Vector3> _corners = new();

        internal void Clear() => _corners.Clear();

        internal void Add(Vector3 a, Vector3 b, Vector3 c)
        {
            _corners.Add(a);
            _corners.Add(b);
            _corners.Add(c);
        }

        /// <summary>
        /// 꺾은선 path를 처음부터 따라가다 처음 천을 지난 지점부터 끝까지의 길이(m). 천을 지나지 않으면 0.
        /// </summary>
        internal float LengthPastFirstCrossing(IReadOnlyList<Vector3> path)
        {
            float past = 0f;
            for (int i = 1; i < path.Count; i++)
                past += past > 0f ? Vector3.Distance(path[i - 1], path[i]) : LengthPastFirstCrossing(path[i - 1], path[i]);
            return past;
        }

        /// <summary>
        /// from에서 to로 가는 선분이 처음 천을 지난 지점부터 to까지의 길이(m). 천을 지나지 않으면 0.
        /// 면과 나란한 선분은 지나지 않은 것으로 봄.
        /// </summary>
        internal float LengthPastFirstCrossing(Vector3 from, Vector3 to)
        {
            Vector3 direction = to - from;
            float first = float.PositiveInfinity;
            for (int i = 0; i < _corners.Count; i += 3)
            {
                // 뫼러-트럼보어 교차 판정. 매개변수 t가 0~1이면 선분 안에서 만남.
                Vector3 edgeAB = _corners[i + 1] - _corners[i];
                Vector3 edgeAC = _corners[i + 2] - _corners[i];
                Vector3 p = Vector3.Cross(direction, edgeAC);
                float determinant = Vector3.Dot(edgeAB, p);
                if (Mathf.Abs(determinant) < ParallelEpsilon) continue;
                float inverse = 1f / determinant;
                Vector3 toStart = from - _corners[i];
                float u = Vector3.Dot(toStart, p) * inverse;
                if (u < 0f || u > 1f) continue;
                Vector3 q = Vector3.Cross(toStart, edgeAB);
                float v = Vector3.Dot(direction, q) * inverse;
                if (v < 0f || u + v > 1f) continue;
                float t = Vector3.Dot(edgeAC, q) * inverse;
                if (t >= 0f && t <= 1f && t < first) first = t;
            }
            return float.IsInfinity(first) ? 0f : (1f - first) * direction.magnitude;
        }
    }
}
