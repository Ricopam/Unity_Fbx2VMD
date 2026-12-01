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
            // Humanoid가 아닌 보조 본(상의 밑단·가슴 등)에 붙은 옷 층 여부.
            internal bool IsCloth;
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
        // 피부와 옷을 따로 재야 퍼진 옷 밑단과 몸통 사이 틈에 들어간 손을 잡음.
        // 한 층으로 합치면 틈 속 손은 몸통 피부가 더 가까워 바깥으로 판정됨(2026-12-01 f460-520 밑단 묻힘).
        private readonly HumanoidContactSurfaceGrid _skin = new(ProbeReachMeters);
        private readonly HumanoidContactSurfaceGrid _cloth = new(ProbeReachMeters);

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
                bodyBones.Add(CreateBodyBone(pair.Key, pair.Value.points, pair.Value.normals, !parts.ContainsKey(pair.Key)));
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
            if (_skin.Count == 0 && _cloth.Count == 0)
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

        private static BodyBone CreateBodyBone(Transform bone, List<Vector3> points, List<Vector3> normals, bool isCloth)
        {
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (Vector3 point in points) bounds.Encapsulate(point);
            return new BodyBone { Bone = bone, Points = points.ToArray(), Normals = normals.ToArray(), LocalBounds = bounds, IsCloth = isCloth };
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

        // 손 범위 + 탐색 거리 안의 몸 정점만 월드로 옮겨 층별 후보로 모음. 손이 몸에서 멀면 본 단위로 바로 건너뜀.
        private void GatherCandidates(Bounds handBounds)
        {
            _skin.Clear();
            _cloth.Clear();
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
                HumanoidContactSurfaceGrid grid = body.IsCloth ? _cloth : _skin;
                for (int i = 0; i < body.Points.Length; i++)
                    if ((body.Points[i] - localCenter).sqrMagnitude <= squaredRadius)
                        grid.Add(toWorld.MultiplyPoint3x4(body.Points[i]), toWorld.MultiplyVector(body.Normals[i]).normalized);
            }
        }

        private bool TryFindDepth(Vector3 point, out float depth, out Vector3 normal)
        {
            bool hasSkin = _skin.TryFindNearest(point, out HumanoidContactHit skin);
            bool hasCloth = _cloth.TryFindNearest(point, out HumanoidContactHit cloth);
            return TryResolveLayeredDepth(point, hasSkin, skin, hasCloth, cloth, out depth, out normal);
        }

        // 옷이 피부를 같은 방향으로 덮는다고 볼 법선 일치 하한(약 60도 이내).
        private const float CoveringNormalDot = 0.5f;

        /// <summary>
        /// 기본은 두 층을 합친 최근접 정점 기준 깊이(이전 판정). 손이 피부 바깥이면서 피부를 덮은 옷 표면 바로 아래(틈)에 있을 때만 옷 깊이를 씀.
        /// 덮임 판정: 최근접 옷 정점까지 옆 방향 거리가 옷 깊이 이하(표면 위로 수직 투영됨). 밑단 가장자리 아래처럼 비스듬히 벗어난 점은 제외.
        /// 피부가 없거나(밑단 아래 허벅지 등) 옷이 피부와 다른 방향(매듭 장식 등)이면 옷 깊이를 쓰지 않아 잘못 밀지 않음.
        /// </summary>
        internal static bool TryResolveLayeredDepth(Vector3 point, bool hasSkin, HumanoidContactHit skin,
            bool hasCloth, HumanoidContactHit cloth, out float depth, out Vector3 normal)
        {
            depth = 0f;
            normal = Vector3.zero;
            if (!hasSkin && !hasCloth) return false;
            // 옷이 더 가까워도 가장자리에서 비스듬히 벗어난 점이면 덮이지 않았으므로 피부 기준을 씀.
            bool useCloth = hasCloth && (!hasSkin || cloth.SquaredDistance < skin.SquaredDistance && IsCoveredBy(cloth, point));
            HumanoidContactHit nearest = useCloth ? cloth : skin;
            if (!useCloth && !hasSkin) nearest = cloth;
            depth = nearest.DepthOf(point);
            normal = nearest.Normal;
            if (depth > MinimumDepthMeters || !hasSkin || !hasCloth) return true;
            bool isUnderCoveringCloth = Vector3.Dot(point - skin.Point, skin.Normal) >= 0f &&
                Vector3.Dot(cloth.Normal, skin.Normal) > CoveringNormalDot &&
                cloth.DepthOf(point) > depth && IsCoveredBy(cloth, point);
            if (isUnderCoveringCloth)
            {
                depth = cloth.DepthOf(point);
                normal = cloth.Normal;
            }
            return true;
        }

        // 점이 표면 정점 바로 아래(수직 투영 안쪽)에 있는지. 옆 방향 거리가 깊이 이하일 때만 덮였다고 봄.
        private static bool IsCoveredBy(HumanoidContactHit hit, Vector3 point)
        {
            float depth = hit.DepthOf(point);
            return depth > 0f && Vector3.ProjectOnPlane(point - hit.Point, hit.Normal).magnitude <= depth;
        }
    }
}
