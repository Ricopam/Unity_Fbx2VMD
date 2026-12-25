using System;
using System.Collections.Generic;
using System.Linq;
using MagicaCloth2;
using UnityEngine;

namespace FbxMotion.ClothPhysics
{
    /// <summary>
    /// 넥타이처럼 몸 앞에 늘어진 장식물이 옷 속으로 파묻히지 않게 막음.
    /// 가슴 구 하나로는 평평한 옷 앞면을 흉내 낼 수 없어, 키우면 장식물이 부풀고 줄이면 파묻힘.
    /// 그래서 옷 앞면을 따라 작은 구를 늘어놓고, 기본 자세보다 안쪽으로는 못 가게 함.
    /// 위치는 메시의 바인드 자세로 계산해 춤추는 도중에 다시 만들어도 거의 같음(크기만 현재 머리~골반 거리를 따름).
    /// </summary>
    public static class AccessorySurfaceGuard
    {
        /// <summary>옷 앞면 구 이름 접두사. 신체 콜라이더 정리 때 함께 제거됨.</summary>
        public const string ColliderPrefix = BodyColliderBuilder.AutoNamePrefix + "AccSurface_";

        // 아래 비율은 모두 머리~골반 길이에 곱함. YYB 미쿠(0.35m) 녹화 비교로 고른 값임.
        const float SphereRadius = 0.154f;
        const float SurfaceRise = 0.04f;      // 구가 옷 앞면보다 튀어나오는 높이
        const float RowSpacing = 0.129f;
        const float ColumnSpacing = 0.129f;
        const float SampleHalfWidth = 0.034f;
        const float SampleHalfHeight = 0.057f;
        const float PushBackStep = 0.0057f;
        const int MaxPushBackSteps = 60;
        const float NormalAnchorDistance = 9f;
        const float BackstopRadius = 28f;     // 크게 잡아 안쪽 제한면을 평면에 가깝게 함
        // 매듭 쪽 두 마디는 옷깃 속에 있어 구를 두지 않음.
        const int KnotBones = 2;

        static readonly HumanBodyBones[] TorsoBones =
            { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest };

        /// <summary>
        /// 모든 체인이 몸 앞면에 늘어져 있으면 옷 앞면 구를 만들고 안쪽 제한을 켬.
        /// 하나라도 아니면(등 리본 등) 아무것도 바꾸지 않고 빈 목록을 반환함.
        /// </summary>
        public static List<ColliderComponent> TryApply(ClothSerializeData cloth, Transform root,
            IReadOnlyList<Transform> chainRoots, Func<HumanBodyBones, Transform> resolver, float unit, int maxColliders)
        {
            var created = new List<ColliderComponent>();
            float rootUnit = unit / Mathf.Max(0.0001f, RestPoseColliderFit.MaxScale(root));
            var bind = CollectBindMatrices(root);
            var chains = chainRoots.Select(r => ChainPositions(r, bind)).ToList();
            // ponytail: 장식물은 천 하나로 묶이므로 짧거나 앞이 아닌 체인이 하나라도 섞이면 보호가 꺼짐. 그런 모델이 나오면 앞쪽 체인만 별도 천으로 나눌 것.
            if (chains.Count == 0 || chains.Any(c => c.Count <= KnotBones))
                return created;

            var surface = CollectTorsoVertices(root, chainRoots, resolver, bind);
            bool allInFront = chains.All(c => TryFindFront(surface, c[c.Count - 1], rootUnit, out var front) &&
                c[c.Count - 1].z > front.position.z);
            if (!allInFront)
                return created;

            foreach (var (bone, center) in PlaceSpheres(chains, surface, rootUnit).Take(maxColliders))
                created.Add(CreateSphere(bone, bind[bone].inverse.MultiplyPoint3x4(center), SphereRadius * unit / Mathf.Max(0.0001f, RestPoseColliderFit.MaxScale(bone)), created.Count));
            if (created.Count == 0)
                return created;

            // 법선이 몸 바깥을 향하도록 몸 뒤 먼 곳에 기준점을 둠. 맨 위 구의 자식이라 함께 정리됨.
            var anchor = new GameObject("NormalAnchor").transform;
            Transform topBone = created[0].transform.parent;
            anchor.SetParent(created[0].transform, false);
            anchor.position = topBone.TransformPoint(
                bind[topBone].inverse.MultiplyPoint3x4(chains[0][0] + Vector3.back * (NormalAnchorDistance * rootUnit)));
            cloth.normalAlignmentSetting.alignmentMode = NormalAlignmentSettings.AlignmentMode.Transform;
            cloth.normalAlignmentSetting.adjustmentTransform = anchor;
            cloth.normalAxis = ClothNormalAxis.Up;
            ApplyBackstop(cloth, unit);
            return created;
        }

        /// <summary>안쪽 제한을 켬. 부위 파라미터를 다시 적용하면 지워지므로 그 뒤에도 호출함.</summary>
        public static void ApplyBackstop(ClothSerializeData cloth, float unit)
        {
            if (cloth.normalAlignmentSetting.adjustmentTransform == null)
                return;
            var motion = cloth.motionConstraint;
            motion.useBackstop = true;
            motion.backstopRadius = BackstopRadius * unit;
            motion.backstopDistance.SetValue(0f);
            motion.stiffness = 1f;
        }

        // 체인을 따라 내려가며 가운데와 좌우에 구를 둠. 기본 자세의 체인이 구 안에 들면 뒤로 물림.
        // ponytail: 흔들림 본의 충돌 반경은 빼지 않아 그만큼 앞으로 밀림. 많이 뜨는 모델이 나오면 반경까지 넣어 물릴 것.
        static IEnumerable<(Transform bone, Vector3 center)> PlaceSpheres(
            List<List<Vector3>> chains, List<(Vector3 position, Transform bone)> surface, float unit)
        {
            foreach (var chain in chains)
            {
                float bottom = chain[chain.Count - 1].y - SampleHalfHeight * unit;
                for (float y = chain[KnotBones].y; y > bottom; y -= RowSpacing * unit)
                    for (int column = -1; column <= 1; column++)
                    {
                        float x = chain.OrderBy(p => Mathf.Abs(p.y - y)).First().x + column * ColumnSpacing * unit;
                        if (!TryFindFront(surface, new Vector3(x, y, 0f), unit, out var front))
                            continue;
                        var center = new Vector3(x, y, front.position.z + (SurfaceRise - SphereRadius) * unit);
                        for (int i = 0; i < MaxPushBackSteps && DistanceToChains(center, chains) < SphereRadius * unit; i++)
                            center.z -= PushBackStep * unit;
                        yield return (front.bone, center);
                    }
            }
        }

        static bool TryFindFront(List<(Vector3 position, Transform bone)> surface, Vector3 at, float unit,
            out (Vector3 position, Transform bone) front)
        {
            front = (Vector3.negativeInfinity, null);
            foreach (var vertex in surface)
                if (vertex.position.z > front.position.z &&
                    Mathf.Abs(vertex.position.x - at.x) < SampleHalfWidth * unit &&
                    Mathf.Abs(vertex.position.y - at.y) < SampleHalfHeight * unit)
                    front = vertex;
            return front.bone != null;
        }

        static float DistanceToChains(Vector3 point, List<List<Vector3>> chains)
        {
            float best = float.MaxValue;
            foreach (var chain in chains)
                for (int i = 1; i < chain.Count; i++)
                    best = Mathf.Min(best, ColliderMath.DistancePointToSegment(point, chain[i - 1], chain[i]));
            return best;
        }

        // 천 에셋은 쓰던 렌더러를 돌려줄 때 본 목록 끝에 기준 본을 남기므로, 본이 바인드 행렬보다 많은 렌더러도 받음.
        static IEnumerable<SkinnedMeshRenderer> VisibleRenderers(Transform root)
        {
            return root.GetComponentsInChildren<SkinnedMeshRenderer>()
                .Where(r => r.enabled && r.sharedMesh != null && r.sharedMesh.bindposes.Length <= r.bones.Length);
        }

        // 본 로컬 → 캐릭터 루트 공간(바인드 자세) 행렬.
        static Dictionary<Transform, Matrix4x4> CollectBindMatrices(Transform root)
        {
            var map = new Dictionary<Transform, Matrix4x4>();
            foreach (var renderer in VisibleRenderers(root))
            {
                Matrix4x4 toRoot = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                var bones = renderer.bones;
                var bindposes = renderer.sharedMesh.bindposes;
                for (int i = 0; i < bindposes.Length; i++)
                    if (bones[i] != null && !map.ContainsKey(bones[i]))
                        map[bones[i]] = toRoot * bindposes[i].inverse;
            }
            return map;
        }

        // 외줄 체인의 바인드 자세 위치. 메시에 묶이지 않은 본은 부모에서 이어 구함.
        static List<Vector3> ChainPositions(Transform chainRoot, Dictionary<Transform, Matrix4x4> bind)
        {
            var positions = new List<Vector3>();
            if (chainRoot.parent == null || !bind.TryGetValue(chainRoot.parent, out var current))
                return positions;
            for (var bone = chainRoot; bone != null; bone = bone.childCount > 0 ? bone.GetChild(0) : null)
            {
                current = bind.TryGetValue(bone, out var matrix)
                    ? matrix
                    : current * Matrix4x4.TRS(bone.localPosition, bone.localRotation, bone.localScale);
                positions.Add(current.GetColumn(3));
            }
            return positions;
        }

        // 몸통(골반~가슴)을 따라 움직이는 정점만 모음. 팔·머리·다리와 장식물 자신은 뺌.
        static List<(Vector3 position, Transform bone)> CollectTorsoVertices(Transform root,
            IReadOnlyList<Transform> chainRoots, Func<HumanBodyBones, Transform> resolver, Dictionary<Transform, Matrix4x4> bind)
        {
            var body = new HashSet<Transform>();
            for (var b = HumanBodyBones.Hips; b < HumanBodyBones.LastBone; b++)
                body.Add(resolver(b));
            var torso = new HashSet<Transform>(TorsoBones.Select(resolver).Where(t => t != null && bind.ContainsKey(t)));
            var owners = new Dictionary<Transform, Transform>();
            foreach (var bone in bind.Keys)
            {
                var owner = bone;
                while (owner != null && !body.Contains(owner) && !chainRoots.Contains(owner))
                    owner = owner.parent;
                if (owner != null && torso.Contains(owner))
                    owners[bone] = owner;
            }

            var vertices = new List<(Vector3, Transform)>();
            foreach (var renderer in VisibleRenderers(root))
            {
                var positions = renderer.sharedMesh.vertices;
                var weights = renderer.sharedMesh.boneWeights;
                if (weights.Length != positions.Length)
                    continue;
                Matrix4x4 toRoot = root.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
                var bones = renderer.bones;
                for (int i = 0; i < positions.Length; i++)
                {
                    var bone = bones[BodyColliderBuilder.DominantBoneIndex(weights[i])];
                    if (bone != null && owners.TryGetValue(bone, out var owner))
                        vertices.Add((toRoot.MultiplyPoint3x4(positions[i]), owner));
                }
            }
            return vertices;
        }

        static ColliderComponent CreateSphere(Transform bone, Vector3 localCenter, float radius, int index)
        {
            var go = new GameObject(ColliderPrefix + index);
            go.transform.SetParent(bone, false);
            go.transform.localPosition = localCenter;
            var sphere = go.AddComponent<MagicaSphereCollider>();
            sphere.SetSize(radius);
            sphere.UpdateParameters();
            return sphere;
        }
    }
}
