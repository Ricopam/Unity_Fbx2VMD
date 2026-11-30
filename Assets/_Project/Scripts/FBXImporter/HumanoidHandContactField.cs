using System.Collections.Generic;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// 손 표본점이 몸통·머리 표면 안쪽으로 들어간 깊이를 재고 밀어낼 벡터를 돌려줌.
    /// 정점을 지배 본의 쉬는 자세 로컬 좌표로 한 번만 저장하고 매 프레임 본 행렬로 옮겨, 프레임마다 메시를 굽지 않음.
    /// ponytail: 본 하나에 붙은 몸 정점을 강체로 근사함. 본 경계 혼합 부위 오차가 문제 되면 2개 본 혼합 정점으로 확장.
    /// </summary>
    internal sealed class HumanoidHandContactField
    {
        // 최근접 표면을 찾는 거리. 더 깊은 관통은 준비 단계에서 한 번 밀어 본 뒤 다시 재서 잡음.
        // 80mm는 격자 탐색 셀 수가 8배라 준비 시간이 커서 시제품과 같은 40mm로 둠.
        internal const float ProbeReachMeters = 0.04f;
        // 이보다 얕은 파고듦은 피부 접촉으로 보고 무시함.
        private const float MinimumDepthMeters = 0.003f;
        // 밀어낸 뒤 표면과 남길 간격. 접촉은 유지하고 관통만 뺌.
        internal const float SurfaceClearanceMeters = 0.003f;
        private const int MinimumPenetratingSamples = 3;
        // 손등·손가락 끝까지 고르게 남기면서 준비 시간을 줄이는 표본 수.
        private const int MaximumSamplesPerHand = 256;
        // 머리카락·치마는 손이 자연스럽게 겹칠 수 있는 천·머리 다발이라 몸 표면에서 뺌.
        private static readonly string[] ExcludedMaterialKeywords = { "hair", "skirt", "髪", "スカート" };

        private sealed class BodyBone
        {
            internal Transform Bone;
            internal Vector3[] Points;
            internal Vector3[] Normals;
            internal Bounds LocalBounds;
        }

        private sealed class HandSamples
        {
            internal Transform[] Bones;
            internal Vector3[] Points;
            internal Vector3[] WorldPoints;
        }

        private readonly List<BodyBone> _body;
        private readonly HandSamples _left;
        private readonly HandSamples _right;
        private readonly List<Vector3> _candidatePoints = new();
        private readonly List<Vector3> _candidateNormals = new();
        // 후보 정점 최근접 탐색 격자. 전수 탐색은 전 클립 준비가 545초 걸려 격자로 바꿈.
        private const float CellMeters = 0.02f;
        private static readonly int MaximumRing = Mathf.CeilToInt(ProbeReachMeters / CellMeters);
        private readonly Dictionary<Vector3Int, List<int>> _cells = new();
        private readonly Stack<List<int>> _freeCellLists = new();

        private HumanoidHandContactField(List<BodyBone> body, HandSamples left, HandSamples right)
        {
            _body = body;
            _left = left;
            _right = right;
        }

        /// <summary>몸통·머리 정점과 양손 표본이 모두 있을 때만 만듦. 본 구성이 다른 모델은 null로 기능이 꺼짐.</summary>
        internal static HumanoidHandContactField TryCreate(Animator animator)
        {
            if (animator == null || !animator.isHuman)
                return null;
            Dictionary<Transform, HumanoidContactPart> parts = HumanoidContactBodyParts.Map(animator);
            var body = new Dictionary<Transform, (List<Vector3> points, List<Vector3> normals)>();
            var hands = new[] { new List<(Transform, Vector3)>(), new List<(Transform, Vector3)>() };
            foreach (SkinnedMeshRenderer renderer in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                CollectRendererVertices(renderer, parts, body, hands);

            var bodyBones = new List<BodyBone>();
            foreach (var pair in body)
                bodyBones.Add(CreateBodyBone(pair.Key, pair.Value.points, pair.Value.normals));
            HandSamples left = CreateHandSamples(hands[0]), right = CreateHandSamples(hands[1]);
            return bodyBones.Count > 0 && left != null && right != null
                ? new HumanoidHandContactField(bodyBones, left, right) : null;
        }

        /// <summary>
        /// 현재 자세에서 한 손의 밀어낼 벡터를 잼. 관통 표본이 적으면 0.
        /// 벡터 = 깊이 가중 평균 법선 방향 × (최대 깊이 + 간격).
        /// </summary>
        internal Vector3 MeasurePush(bool isRight, out float maximumDepth)
        {
            maximumDepth = 0f;
            HandSamples hand = isRight ? _right : _left;
            Bounds handBounds = UpdateWorldPoints(hand);
            GatherCandidates(handBounds);
            if (_candidatePoints.Count == 0)
                return Vector3.zero;

            int penetrating = 0;
            Vector3 weightedNormal = Vector3.zero;
            foreach (Vector3 point in hand.WorldPoints)
            {
                if (!TryFindDepth(point, out float depth, out Vector3 normal) || depth <= MinimumDepthMeters)
                    continue;
                penetrating++;
                maximumDepth = Mathf.Max(maximumDepth, depth);
                weightedNormal += normal * depth;
            }
            bool hasPenetration = penetrating >= MinimumPenetratingSamples && weightedNormal.sqrMagnitude > 1e-12f;
            return hasPenetration ? weightedNormal.normalized * (maximumDepth + SurfaceClearanceMeters) : Vector3.zero;
        }


        private static void CollectRendererVertices(SkinnedMeshRenderer renderer, Dictionary<Transform, HumanoidContactPart> parts,
            Dictionary<Transform, (List<Vector3> points, List<Vector3> normals)> body, List<(Transform, Vector3)>[] hands)
        {
            Mesh mesh = renderer.sharedMesh;
            if (mesh == null || !mesh.isReadable) return;
            Vector3[] vertices = mesh.vertices, normals = mesh.normals;
            BoneWeight[] weights = mesh.boneWeights;
            Matrix4x4[] bindposes = mesh.bindposes;
            Transform[] bones = renderer.bones;
            if (weights.Length != vertices.Length || normals.Length != vertices.Length) return;
            bool[] excluded = FindExcludedVertices(renderer, mesh);
            HumanoidContactPart[] boneParts = HumanoidContactBodyParts.Resolve(bones, bindposes, parts);
            for (int i = 0; i < vertices.Length; i++)
            {
                int boneIndex = DominantBoneIndex(weights[i]);
                if (excluded[i] || boneIndex < 0 || boneIndex >= bones.Length || boneIndex >= bindposes.Length || bones[boneIndex] == null)
                    continue;
                Transform bone = bones[boneIndex];
                Vector3 local = bindposes[boneIndex].MultiplyPoint3x4(vertices[i]);
                switch (boneParts[boneIndex])
                {
                    case HumanoidContactPart.Body:
                        if (!body.TryGetValue(bone, out var lists)) body[bone] = lists = (new List<Vector3>(), new List<Vector3>());
                        lists.points.Add(local);
                        lists.normals.Add(bindposes[boneIndex].MultiplyVector(normals[i]).normalized);
                        break;
                    case HumanoidContactPart.LeftHand: hands[0].Add((bone, local)); break;
                    case HumanoidContactPart.RightHand: hands[1].Add((bone, local)); break;
                }
            }
        }

        private static bool[] FindExcludedVertices(SkinnedMeshRenderer renderer, Mesh mesh)
        {
            var excluded = new bool[mesh.vertexCount];
            Material[] materials = renderer.sharedMaterials;
            for (int sub = 0; sub < mesh.subMeshCount && sub < materials.Length; sub++)
            {
                if (!IsExcludedMaterial(materials[sub])) continue;
                foreach (int index in mesh.GetTriangles(sub)) excluded[index] = true;
            }
            return excluded;
        }

        private static bool IsExcludedMaterial(Material material)
        {
            string name = material != null ? material.name.ToLowerInvariant() : string.Empty;
            foreach (string keyword in ExcludedMaterialKeywords)
                if (name.Contains(keyword)) return true;
            return false;
        }

        private static int DominantBoneIndex(BoneWeight weight)
        {
            int index = weight.boneIndex0;
            float value = weight.weight0;
            if (weight.weight1 > value) { index = weight.boneIndex1; value = weight.weight1; }
            if (weight.weight2 > value) { index = weight.boneIndex2; value = weight.weight2; }
            if (weight.weight3 > value) { index = weight.boneIndex3; value = weight.weight3; }
            return value > 0f ? index : -1;
        }

        private static BodyBone CreateBodyBone(Transform bone, List<Vector3> points, List<Vector3> normals)
        {
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (Vector3 point in points) bounds.Encapsulate(point);
            return new BodyBone { Bone = bone, Points = points.ToArray(), Normals = normals.ToArray(), LocalBounds = bounds };
        }

        // 손 정점을 고르게 솎아 표본 수를 제한함. 손가락 끝까지 남도록 간격 추출.
        private static HandSamples CreateHandSamples(List<(Transform bone, Vector3 point)> vertices)
        {
            if (vertices.Count < MinimumPenetratingSamples) return null;
            int count = Mathf.Min(vertices.Count, MaximumSamplesPerHand);
            var samples = new HandSamples { Bones = new Transform[count], Points = new Vector3[count], WorldPoints = new Vector3[count] };
            for (int i = 0; i < count; i++)
            {
                var vertex = vertices[(int)((long)i * vertices.Count / count)];
                samples.Bones[i] = vertex.bone;
                samples.Points[i] = vertex.point;
            }
            return samples;
        }

        private static Bounds UpdateWorldPoints(HandSamples hand)
        {
            for (int i = 0; i < hand.Points.Length; i++)
                hand.WorldPoints[i] = hand.Bones[i].localToWorldMatrix.MultiplyPoint3x4(hand.Points[i]);
            var bounds = new Bounds(hand.WorldPoints[0], Vector3.zero);
            foreach (Vector3 point in hand.WorldPoints) bounds.Encapsulate(point);
            return bounds;
        }

        // 손 범위 + 탐색 거리 안의 몸 정점만 월드로 옮겨 후보로 모음. 손이 몸에서 멀면 본 단위로 바로 건너뜀.
        private void GatherCandidates(Bounds handBounds)
        {
            _candidatePoints.Clear();
            _candidateNormals.Clear();
            ClearCells();
            float worldRadius = handBounds.extents.magnitude + ProbeReachMeters;
            foreach (BodyBone body in _body)
            {
                Matrix4x4 toWorld = body.Bone.localToWorldMatrix;
                float scale = toWorld.MultiplyVector(Vector3.right).magnitude;
                if (scale <= 0f) continue;
                Vector3 localCenter = body.Bone.worldToLocalMatrix.MultiplyPoint3x4(handBounds.center);
                float localRadius = worldRadius / scale;
                float squaredRadius = localRadius * localRadius;
                if (body.LocalBounds.SqrDistance(localCenter) > squaredRadius) continue;
                for (int i = 0; i < body.Points.Length; i++)
                {
                    if ((body.Points[i] - localCenter).sqrMagnitude > squaredRadius) continue;
                    Vector3 world = toWorld.MultiplyPoint3x4(body.Points[i]);
                    AddToCell(CellOf(world), _candidatePoints.Count);
                    _candidatePoints.Add(world);
                    _candidateNormals.Add(toWorld.MultiplyVector(body.Normals[i]).normalized);
                }
            }
        }

        // 중심 셀에서 체비쇼프 거리가 ring인 껍질 셀만 훑음.
        private void ScanRing(Vector3 point, Vector3Int center, int ring, ref int best, ref float bestDistance)
        {
            for (int x = -ring; x <= ring; x++)
            for (int y = -ring; y <= ring; y++)
            for (int z = -ring; z <= ring; z++)
            {
                bool isShell = Mathf.Max(Mathf.Abs(x), Mathf.Max(Mathf.Abs(y), Mathf.Abs(z))) == ring;
                if (!isShell || !_cells.TryGetValue(new Vector3Int(center.x + x, center.y + y, center.z + z), out List<int> list))
                    continue;
                foreach (int i in list)
                {
                    float distance = (_candidatePoints[i] - point).sqrMagnitude;
                    if (distance < bestDistance) { bestDistance = distance; best = i; }
                }
            }
        }

        private static Vector3Int CellOf(Vector3 point) => Vector3Int.FloorToInt(point / CellMeters);

        private void AddToCell(Vector3Int cell, int index)
        {
            if (!_cells.TryGetValue(cell, out List<int> list))
            {
                list = _freeCellLists.Count > 0 ? _freeCellLists.Pop() : new List<int>();
                _cells[cell] = list;
            }
            list.Add(index);
        }

        private void ClearCells()
        {
            foreach (List<int> list in _cells.Values)
            {
                list.Clear();
                _freeCellLists.Push(list);
            }
            _cells.Clear();
        }

        // 최근접 몸 정점의 법선 반대쪽으로 들어간 거리를 깊이로 씀.
        // 격자를 안쪽 껍질부터 넓혀 가며, 찾은 거리보다 다음 껍질이 멀면 멈춤.
        private bool TryFindDepth(Vector3 point, out float depth, out Vector3 normal)
        {
            depth = 0f;
            normal = Vector3.zero;
            int best = -1;
            float bestDistance = ProbeReachMeters * ProbeReachMeters;
            Vector3Int center = CellOf(point);
            for (int ring = 0; ring <= MaximumRing; ring++)
            {
                float ringDistance = (ring - 1) * CellMeters;
                if (best >= 0 && ring > 0 && ringDistance * ringDistance > bestDistance) break;
                ScanRing(point, center, ring, ref best, ref bestDistance);
            }
            if (best < 0) return false;
            normal = _candidateNormals[best];
            depth = -Vector3.Dot(point - _candidatePoints[best], normal);
            return true;
        }
    }
}
