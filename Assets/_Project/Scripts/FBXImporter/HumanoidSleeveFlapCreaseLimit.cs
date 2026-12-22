using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 한쪽 소매 날개 본을 돌렸을 때 소매 메시가 얼마나 더 꺾이는지 잼. 날개 본마다 각도가 달라 경계 혼합 정점의 면이 접히므로
    /// 날개가 영향을 주는 면 쌍만 현재 본 행렬로 선형 스키닝해, 날개가 쉬는 회전일 때보다 이웃 면 사이 각도가 늘어난 최대값을 구함.
    /// 늘어난 양으로 재는 이유: 날개 가중치가 조금 섞인 팔꿈치 정점은 팔을 굽히기만 해도 90° 넘게 꺾임(2026-12-02 tetoris f434).
    /// 2026-12-02 tetoris 계측: 날개 적용 시 표본 61%에서 120° 초과 접힘, 쉬는 회전 시 날개 지배 면 최대 23.7°.
    /// </summary>
    internal sealed class HumanoidSleeveFlapCreaseLimit
    {
        /// <summary>날개 회전이 이웃 면 사이 각도를 늘릴 수 있는 최대값. 표면 보정의 날카로운 접힘 기준(150°)보다 충분히 낮게 둠.</summary>
        internal const float MaximumCreaseIncreaseDegrees = 60f;
        // 쉬는 자세에서 이미 크게 꺾인 면(소매 끝단 테두리 등)은 원래 모양이라 판정에서 뺌. 표면 보정이 다루는 범위와 같게 둠.
        internal const float MaximumRestAngleDegrees = NativeSkinningSurfaceDefectDetector.MaximumCorrectableRestAngleDegrees;
        private const float MinimumNormalSquaredMagnitude = 1e-14f;
        private const float NeverExceededCosine = -2f;

        // 판정 정점이 실제로 쓰는 본만 남겨 매 평가의 행렬 계산을 줄임.
        private readonly Transform[] _bones;
        private readonly Matrix4x4[] _bindposes;
        private readonly Vector3[] _restPoints;
        private readonly BoneWeight[] _weights;
        // 면 쌍마다 두 삼각형의 지역 정점 번호 6개.
        private readonly int[] _pairTriangles;
        private readonly Matrix4x4[] _skin;
        private readonly Vector3[] _points;
        // 면 쌍마다 "기준 각도 + 상한"의 코사인. 판정을 각도 대신 코사인 비교로 해 매 평가의 acos를 없앰.
        private readonly float[] _limitCosines;

        private HumanoidSleeveFlapCreaseLimit(Transform[] bones, Matrix4x4[] bindposes, Vector3[] restPoints,
            BoneWeight[] weights, int[] pairTriangles)
        {
            _bones = bones;
            _bindposes = bindposes;
            _restPoints = restPoints;
            _weights = weights;
            _pairTriangles = pairTriangles;
            _skin = new Matrix4x4[bones.Length];
            _points = new Vector3[restPoints.Length];
            _limitCosines = new float[pairTriangles.Length / 6];
        }

        internal int PairCount => _limitCosines.Length;

        /// <summary>날개 본이 영향을 주는 면 쌍이 있을 때만 만듦. 날개 본 가중치가 없는 모델은 null.</summary>
        internal static HumanoidSleeveFlapCreaseLimit TryCreate(Animator animator, ICollection<Transform> flapBones)
        {
            if (animator == null || flapBones == null || flapBones.Count == 0)
                return null;
            var builder = new Builder();
            foreach (SkinnedMeshRenderer renderer in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                builder.AddRenderer(renderer, flapBones);
            return builder.Build();
        }

        /// <summary>현재 자세(날개는 쉬는 회전)의 면 쌍 각도를 기준으로 저장함. 같은 프레임의 늘어난 각도 측정 전에 부름.</summary>
        internal void CaptureBaseline()
        {
            SkinPoints();
            for (int pair = 0; pair < _limitCosines.Length; pair++)
            {
                // 기준 자세에서 퇴화한 쌍은 기준 각도가 없어 날개가 펴 주기만 해도 큰 각도로 잡히므로 판정하지 않음.
                if (IsDegenerate(_points, _pairTriangles, pair * 6))
                {
                    _limitCosines[pair] = NeverExceededCosine;
                    continue;
                }
                float limit = PairAngle(_points, _pairTriangles, pair * 6) + MaximumCreaseIncreaseDegrees;
                // 180°를 넘는 상한은 어떤 각도로도 넘을 수 없으므로 코사인 하한(-1)보다 작게 둠.
                _limitCosines[pair] = limit >= 180f ? NeverExceededCosine : Mathf.Cos(limit * Mathf.Deg2Rad);
            }
        }

        /// <summary>현재 자세에서 기준보다 상한 넘게 꺾인 면 쌍이 있는지. 이분 탐색이 여러 번 부르므로 처음 넘는 쌍에서 멈춤.</summary>
        internal bool ExceedsCreaseLimit()
        {
            SkinPoints();
            for (int pair = 0; pair < _limitCosines.Length; pair++)
            {
                Vector3 first = Normal(_points, _pairTriangles, pair * 6);
                Vector3 second = Normal(_points, _pairTriangles, pair * 6 + 3);
                // 퇴화 삼각형은 방향이 없어 접힘으로 보지 않음(표면 보정의 퇴화 판정 대상).
                if (first.sqrMagnitude < MinimumNormalSquaredMagnitude || second.sqrMagnitude < MinimumNormalSquaredMagnitude) continue;
                // 각도 > 상한 ⇔ cos(각도) < cos(상한). 법선 길이로 나누는 대신 곱해 비교함.
                if (Vector3.Dot(first, second) < _limitCosines[pair] * Mathf.Sqrt(first.sqrMagnitude * second.sqrMagnitude)) return true;
            }
            return false;
        }

        private void SkinPoints()
        {
            for (int i = 0; i < _bones.Length; i++)
                _skin[i] = _bones[i] != null ? _bones[i].localToWorldMatrix * _bindposes[i] : Matrix4x4.identity;
            for (int i = 0; i < _restPoints.Length; i++)
                _points[i] = Skin(_restPoints[i], _weights[i]);
        }

        private Vector3 Skin(Vector3 point, BoneWeight weight)
        {
            Vector3 result = _skin[weight.boneIndex0].MultiplyPoint3x4(point) * weight.weight0;
            if (weight.weight1 > 0f) result += _skin[weight.boneIndex1].MultiplyPoint3x4(point) * weight.weight1;
            if (weight.weight2 > 0f) result += _skin[weight.boneIndex2].MultiplyPoint3x4(point) * weight.weight2;
            if (weight.weight3 > 0f) result += _skin[weight.boneIndex3].MultiplyPoint3x4(point) * weight.weight3;
            return result;
        }

        // 퇴화 삼각형은 방향이 없어 0으로 봄(접힘이 아니라 표면 보정의 퇴화 판정 대상).
        private static float PairAngle(Vector3[] points, int[] triangles, int offset)
        {
            Vector3 first = Normal(points, triangles, offset);
            Vector3 second = Normal(points, triangles, offset + 3);
            if (first.sqrMagnitude < MinimumNormalSquaredMagnitude || second.sqrMagnitude < MinimumNormalSquaredMagnitude)
                return 0f;
            return Vector3.Angle(first, second);
        }

        private static bool IsDegenerate(Vector3[] points, int[] triangles, int offset) =>
            Normal(points, triangles, offset).sqrMagnitude < MinimumNormalSquaredMagnitude ||
            Normal(points, triangles, offset + 3).sqrMagnitude < MinimumNormalSquaredMagnitude;

        private static Vector3 Normal(Vector3[] points, int[] triangles, int offset)
        {
            Vector3 a = points[triangles[offset]];
            return Vector3.Cross(points[triangles[offset + 1]] - a, points[triangles[offset + 2]] - a);
        }

        // 렌더러마다 정점 번호를 지역 번호로 바꿔 한 묶음으로 모음. 본은 (본, 바인드포즈) 단위로 합침.
        private sealed class Builder
        {
            private readonly List<Transform> _bones = new();
            private readonly List<Matrix4x4> _bindposes = new();
            private readonly List<Vector3> _restPoints = new();
            private readonly List<BoneWeight> _weights = new();
            private readonly List<int> _pairTriangles = new();

            internal void AddRenderer(SkinnedMeshRenderer renderer, ICollection<Transform> flapBones)
            {
                Mesh mesh = renderer.sharedMesh;
                if (mesh == null || !mesh.isReadable) return;
                Transform[] bones = renderer.bones;
                Matrix4x4[] bindposes = mesh.bindposes;
                BoneWeight[] weights = mesh.boneWeights;
                Vector3[] vertices = mesh.vertices;
                if (weights.Length != vertices.Length || bindposes.Length != bones.Length) return;
                bool[] isFlapBone = new bool[bones.Length];
                bool hasFlapBone = false;
                for (int i = 0; i < bones.Length; i++)
                    hasFlapBone |= isFlapBone[i] = bones[i] != null && flapBones.Contains(bones[i]);
                if (!hasFlapBone) return;
                List<(int, int, int, int, int, int)> pairs = FindPairs(mesh.triangles, vertices, weights, isFlapBone);
                if (pairs.Count == 0) return;
                var localVertex = new Dictionary<int, int>();
                var localBone = new Dictionary<int, int>();
                foreach ((int a, int b, int c, int d, int e, int f) in pairs)
                    foreach (int vertex in new[] { a, b, c, d, e, f })
                        _pairTriangles.Add(LocalIndex(vertex, vertices, weights, bones, bindposes, localBone, localVertex));
            }

            private int LocalIndex(int vertex, Vector3[] vertices, BoneWeight[] weights, Transform[] bones, Matrix4x4[] bindposes,
                Dictionary<int, int> localBone, Dictionary<int, int> localVertex)
            {
                if (localVertex.TryGetValue(vertex, out int local)) return local;
                BoneWeight weight = weights[vertex];
                weight.boneIndex0 = LocalBone(weight.boneIndex0, bones, bindposes, localBone);
                weight.boneIndex1 = LocalBone(weight.boneIndex1, bones, bindposes, localBone);
                weight.boneIndex2 = LocalBone(weight.boneIndex2, bones, bindposes, localBone);
                weight.boneIndex3 = LocalBone(weight.boneIndex3, bones, bindposes, localBone);
                local = _restPoints.Count;
                _restPoints.Add(vertices[vertex]);
                _weights.Add(weight);
                localVertex[vertex] = local;
                return local;
            }

            // 가중치 0인 슬롯도 번호는 유효해야 하므로 같은 방식으로 옮김.
            private int LocalBone(int index, Transform[] bones, Matrix4x4[] bindposes, Dictionary<int, int> localBone)
            {
                if (localBone.TryGetValue(index, out int local)) return local;
                local = _bones.Count;
                _bones.Add(bones[index]);
                _bindposes.Add(bindposes[index]);
                localBone[index] = local;
                return local;
            }

            // 변을 공유하는 두 삼각형 중 한 정점이라도 날개 본 가중치를 받고, 쉬는 자세 각도가 판정 범위 안인 쌍.
            private static List<(int, int, int, int, int, int)> FindPairs(int[] triangles, Vector3[] vertices,
                BoneWeight[] weights, bool[] isFlapBone)
            {
                var pairs = new List<(int, int, int, int, int, int)>();
                var firstTriangleOfEdge = new Dictionary<long, int>();
                for (int triangle = 0; triangle < triangles.Length / 3; triangle++)
                {
                    for (int corner = 0; corner < 3; corner++)
                    {
                        int a = triangles[triangle * 3 + corner], b = triangles[triangle * 3 + (corner + 1) % 3];
                        // 두 번호를 32비트씩 이어 붙이면 long 해시가 a^b가 되어 번호가 이웃한 변끼리 충돌함
                        // (삼각형 19만 5천 개 메시에서 26.9초). 정점 수를 밑으로 한 번호로 두면 해시가 고르게 퍼짐.
                        long edge = (long)Mathf.Min(a, b) * vertices.Length + Mathf.Max(a, b);
                        if (!firstTriangleOfEdge.TryGetValue(edge, out int other))
                        {
                            firstTriangleOfEdge[edge] = triangle;
                            continue;
                        }
                        int t = triangle * 3, o = other * 3;
                        bool touchesFlap = false;
                        for (int k = 0; k < 3; k++)
                            touchesFlap |= HasFlapWeight(weights[triangles[t + k]], isFlapBone) || HasFlapWeight(weights[triangles[o + k]], isFlapBone);
                        if (!touchesFlap) continue;
                        var pair = (triangles[t], triangles[t + 1], triangles[t + 2], triangles[o], triangles[o + 1], triangles[o + 2]);
                        int[] indices = { pair.Item1, pair.Item2, pair.Item3, pair.Item4, pair.Item5, pair.Item6 };
                        if (PairAngle(vertices, indices, 0) <= MaximumRestAngleDegrees) pairs.Add(pair);
                    }
                }
                return pairs;
            }

            private static bool HasFlapWeight(BoneWeight weight, bool[] isFlapBone) =>
                weight.weight0 > 0f && isFlapBone[weight.boneIndex0] || weight.weight1 > 0f && isFlapBone[weight.boneIndex1] ||
                weight.weight2 > 0f && isFlapBone[weight.boneIndex2] || weight.weight3 > 0f && isFlapBone[weight.boneIndex3];

            internal HumanoidSleeveFlapCreaseLimit Build() => _pairTriangles.Count == 0
                ? null
                : new HumanoidSleeveFlapCreaseLimit(_bones.ToArray(), _bindposes.ToArray(), _restPoints.ToArray(),
                    _weights.ToArray(), _pairTriangles.ToArray());
        }
    }
}
