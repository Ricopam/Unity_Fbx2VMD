using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 본에 붙은 정점으로 이룬 접촉 표면(몸통·머리, 반대쪽 팔 등). 질의 범위 근처 정점만 월드로 옮겨
    /// 피부·옷 층별 격자에 담고, 점이 표면 안쪽으로 들어간 깊이와 법선을 돌려줌.
    /// </summary>
    internal sealed class HumanoidContactSurface
    {
        // 최근접 표면을 찾는 거리. 더 깊은 관통은 준비 단계에서 한 번 밀어 본 뒤 다시 재서 잡음.
        // 80mm는 격자 탐색 셀 수가 8배라 준비 시간이 커서 시제품과 같은 40mm로 둠.
        internal const float ProbeReachMeters = 0.04f;
        // 이보다 얕은 파고듦은 피부 접촉으로 보고 무시함.
        internal const float MinimumDepthMeters = 0.003f;
        // 옷이 피부를 같은 방향으로 덮는다고 볼 법선 일치 하한(약 60도 이내).
        private const float CoveringNormalDot = 0.5f;

        private readonly List<HumanoidContactVertices.BoneVertices> _bones;
        private readonly Bounds[] _localBounds;
        // 피부와 옷을 따로 재야 퍼진 옷 밑단과 몸통 사이 틈에 들어간 점을 잡음.
        // 한 층으로 합치면 틈 속 점은 몸통 피부가 더 가까워 바깥으로 판정됨(2026-12-01 f460-520 밑단 묻힘).
        private readonly HumanoidContactSurfaceGrid _skin = new(ProbeReachMeters);
        private readonly HumanoidContactSurfaceGrid _cloth = new(ProbeReachMeters);

        private HumanoidContactSurface(List<HumanoidContactVertices.BoneVertices> bones)
        {
            _bones = bones;
            _localBounds = new Bounds[bones.Count];
            for (int b = 0; b < bones.Count; b++)
            {
                var bounds = new Bounds(bones[b].Points[0], Vector3.zero);
                foreach (Vector3 point in bones[b].Points) bounds.Encapsulate(point);
                _localBounds[b] = bounds;
            }
        }

        /// <summary>조건에 맞는 본 정점으로 표면을 만듦. 정점이 없으면 null.</summary>
        internal static HumanoidContactSurface Create(HumanoidContactVertices vertices,
            System.Predicate<HumanoidContactVertices.BoneVertices> isIncluded)
        {
            List<HumanoidContactVertices.BoneVertices> bones = vertices.Bones.FindAll(bone => bone.Points.Count > 0 && isIncluded(bone));
            return bones.Count > 0 ? new HumanoidContactSurface(bones) : null;
        }

        /// <summary>질의 범위 + 탐색 거리 안 정점만 층별 후보로 모음. 범위가 표면에서 멀면 본 단위로 바로 건너뜀.</summary>
        internal void Gather(Bounds worldBounds)
        {
            _skin.Clear();
            _cloth.Clear();
            float worldRadius = worldBounds.extents.magnitude + ProbeReachMeters;
            for (int b = 0; b < _bones.Count; b++)
            {
                HumanoidContactVertices.BoneVertices bone = _bones[b];
                Matrix4x4 toWorld = bone.Bone.localToWorldMatrix;
                float scale = toWorld.MultiplyVector(Vector3.right).magnitude;
                if (scale <= 0f) continue;
                Vector3 localCenter = bone.Bone.worldToLocalMatrix.MultiplyPoint3x4(worldBounds.center);
                float localRadius = worldRadius / scale;
                float squaredRadius = localRadius * localRadius;
                if (_localBounds[b].SqrDistance(localCenter) > squaredRadius) continue;
                HumanoidContactSurfaceGrid grid = bone.IsHelper ? _cloth : _skin;
                for (int i = 0; i < bone.Points.Count; i++)
                    if ((bone.Points[i] - localCenter).sqrMagnitude <= squaredRadius)
                        grid.Add(toWorld.MultiplyPoint3x4(bone.Points[i]), toWorld.MultiplyVector(bone.Normals[i]).normalized);
            }
        }

        internal bool HasCandidates => _skin.Count > 0 || _cloth.Count > 0;

        /// <summary>마지막으로 모은 후보 기준 깊이. 후보가 없으면 false.</summary>
        internal bool TryFindDepth(Vector3 point, out float depth, out Vector3 normal)
        {
            bool hasSkin = _skin.TryFindNearest(point, out HumanoidContactHit skin);
            bool hasCloth = _cloth.TryFindNearest(point, out HumanoidContactHit cloth);
            return TryResolveLayeredDepth(point, hasSkin, skin, hasCloth, cloth, out depth, out normal);
        }

        /// <summary>
        /// 기본은 두 층을 합친 최근접 정점 기준 깊이(이전 판정). 점이 피부 바깥이면서 피부를 덮은 옷 표면 바로 아래(틈)에 있을 때만 옷 깊이를 씀.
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
