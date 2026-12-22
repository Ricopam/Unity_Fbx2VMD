using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 스키닝 정점을 지배 본별로 그 본의 쉬는 자세 로컬 좌표·법선으로 한 번만 모음. 손·소매 접촉 판정이 같은 수집 결과를 씀.
    /// 매 프레임 본 행렬로 옮겨 쓰므로 프레임마다 메시를 굽지 않음.
    /// ponytail: 본 하나에 붙은 정점을 강체로 근사함. 본 경계 혼합 부위 오차가 문제 되면 2개 본 혼합 정점으로 확장.
    /// </summary>
    internal sealed class HumanoidContactVertices
    {
        // 머리카락은 다른 부위가 자연스럽게 겹칠 수 있는 머리 다발이라 늘 뺌.
        private static readonly string[] HairMaterialKeywords = { "hair", "髪" };
        // 치마는 몸통 본(골반)을 따르는 허리띠·끈만 몸 표면으로 두고, 물리 보조 본·다리 본에 붙은 천은 뺌
        // (2026-12-01 f486-500 손가락이 skirt01·skirt-L 재질 중 골반 지배 정점 뒤로 지나감).
        private static readonly string[] SkirtMaterialKeywords = { "skirt", "スカート" };

        internal enum MaterialExclusion : byte { None, Always, UnlessBodyBone }

        internal sealed class BoneVertices
        {
            internal Transform Bone;
            internal HumanoidContactPart Part;
            // Humanoid가 아닌 보조 본(상의 밑단·소매 날개 등)에 붙은 옷 층 여부.
            internal bool IsHelper;
            internal readonly List<Vector3> Points = new();
            internal readonly List<Vector3> Normals = new();
        }

        // (본, 부위)가 처음 나온 순서를 유지함. 같은 보조 본도 렌더러마다 부위 판정이 다를 수 있어 부위별로 나눔.
        internal readonly List<BoneVertices> Bones = new();
        // 손 정점은 메시 정점 순서 그대로 둠(손 표본 간격 추출이 이 순서를 따름).
        internal readonly List<(Transform bone, Vector3 point)> LeftHand = new();
        internal readonly List<(Transform bone, Vector3 point)> RightHand = new();

        internal static HumanoidContactVertices Collect(Animator animator)
        {
            var result = new HumanoidContactVertices();
            if (animator == null || !animator.isHuman)
                return result;
            Dictionary<Transform, HumanoidContactPart> parts = HumanoidContactBodyParts.Map(animator);
            var byBone = new Dictionary<(Transform, HumanoidContactPart), BoneVertices>();
            HashSet<Renderer> clothSources = HumanoidClothRendererFinder.FindSimulatedRenderers();
            foreach (SkinnedMeshRenderer renderer in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                result.CollectRenderer(renderer, parts, byBone, clothSources.Contains(renderer));
            return result;
        }

        private void CollectRenderer(SkinnedMeshRenderer renderer, Dictionary<Transform, HumanoidContactPart> parts,
            Dictionary<(Transform, HumanoidContactPart), BoneVertices> byBone, bool isClothSource)
        {
            Mesh mesh = renderer.sharedMesh;
            if (mesh == null || !mesh.isReadable) return;
            Vector3[] vertices = mesh.vertices, normals = mesh.normals;
            BoneWeight[] weights = mesh.boneWeights;
            Matrix4x4[] bindposes = mesh.bindposes;
            Transform[] bones = renderer.bones;
            if (weights.Length != vertices.Length || normals.Length != vertices.Length) return;
            MaterialExclusion[] exclusions = FindMaterialExclusions(renderer, mesh);
            HumanoidContactPart[] boneParts = HumanoidContactBodyParts.Resolve(bones, bindposes, parts);
            for (int i = 0; i < vertices.Length; i++)
            {
                int boneIndex = DominantBoneIndex(weights[i]);
                if (boneIndex < 0 || boneIndex >= bones.Length || boneIndex >= bindposes.Length ||
                    bones[boneIndex] == null || boneParts[boneIndex] == HumanoidContactPart.None)
                    continue;
                if (isClothSource && IsSimulatedBone(bones[boneIndex], renderer)) continue;
                bool isHelper = !parts.ContainsKey(bones[boneIndex]);
                // 치마는 몸통 Humanoid 본(골반 등) 지배 정점만 남김. 허벅지에 직접 스키닝된 치마는 다리를 들 때 늘어나 손을 잘못 밀어냄.
                bool keepsSkirt = !isHelper && boneParts[boneIndex] == HumanoidContactPart.Body;
                bool isExcluded = exclusions[i] == MaterialExclusion.Always || exclusions[i] == MaterialExclusion.UnlessBodyBone && !keepsSkirt;
                if (isExcluded) continue;
                Add(bones[boneIndex], boneParts[boneIndex], isHelper, byBone,
                    bindposes[boneIndex].MultiplyPoint3x4(vertices[i]), bindposes[boneIndex].MultiplyVector(normals[i]).normalized);
            }
        }

        // 천 물리 원본 렌더러에서 물리가 넘겨받은 정점은 렌더러 자신을 본으로 삼고 위치를 매 프레임 직접 씀.
        // 본 행렬로는 따라갈 수 없어 굳은 사본이 손을 잘못 밀어내므로 접촉 표면에서 뺌.
        internal static bool IsSimulatedBone(Transform bone, SkinnedMeshRenderer renderer)
        {
            return bone == renderer.transform;
        }

        private void Add(Transform bone, HumanoidContactPart part, bool isHelper,
            Dictionary<(Transform, HumanoidContactPart), BoneVertices> byBone, Vector3 local, Vector3 normal)
        {
            if (!byBone.TryGetValue((bone, part), out BoneVertices list))
            {
                list = new BoneVertices { Bone = bone, Part = part, IsHelper = isHelper };
                byBone[(bone, part)] = list;
                Bones.Add(list);
            }
            list.Points.Add(local);
            list.Normals.Add(normal);
            if (part == HumanoidContactPart.LeftHand) LeftHand.Add((bone, local));
            else if (part == HumanoidContactPart.RightHand) RightHand.Add((bone, local));
        }

        // 정점별 재질 제외 규칙. 머리카락이 우선함(한 정점이 여러 부분 메시에 걸치면 더 강한 제외).
        // 어떤 면에도 쓰이지 않는 정점은 화면에 없으므로 늘 뺌(치마 면을 천 물리용 메시로 떼어 낸 뒤 원본에 남는 정점 등).
        internal static MaterialExclusion[] FindMaterialExclusions(SkinnedMeshRenderer renderer, Mesh mesh)
        {
            var exclusions = new MaterialExclusion[mesh.vertexCount];
            var isDrawn = new bool[mesh.vertexCount];
            Material[] materials = renderer.sharedMaterials;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                Material material = sub < materials.Length ? materials[sub] : null;
                MaterialExclusion exclusion = ExclusionOf(material != null ? material.name : string.Empty);
                foreach (int index in mesh.GetIndices(sub))
                {
                    isDrawn[index] = true;
                    if (exclusion != MaterialExclusion.None && exclusions[index] != MaterialExclusion.Always) exclusions[index] = exclusion;
                }
            }
            for (int index = 0; index < isDrawn.Length; index++)
                if (!isDrawn[index]) exclusions[index] = MaterialExclusion.Always;
            return exclusions;
        }

        /// <summary>재질 이름별 제외 규칙: 머리카락은 늘, 치마는 몸통 Humanoid 본 지배 정점이 아니면.</summary>
        internal static MaterialExclusion ExclusionOf(string materialName)
        {
            string name = materialName.ToLowerInvariant();
            if (ContainsAny(name, HairMaterialKeywords)) return MaterialExclusion.Always;
            return ContainsAny(name, SkirtMaterialKeywords) ? MaterialExclusion.UnlessBodyBone : MaterialExclusion.None;
        }

        private static bool ContainsAny(string name, string[] keywords)
        {
            foreach (string keyword in keywords)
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
    }
}
