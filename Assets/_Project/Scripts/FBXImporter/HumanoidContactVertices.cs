using System.Collections.Generic;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// 스키닝 정점을 지배 본별로 그 본의 쉬는 자세 로컬 좌표·법선으로 한 번만 모음. 손·소매 접촉 판정이 같은 수집 결과를 씀.
    /// 매 프레임 본 행렬로 옮겨 쓰므로 프레임마다 메시를 굽지 않음.
    /// ponytail: 본 하나에 붙은 정점을 강체로 근사함. 본 경계 혼합 부위 오차가 문제 되면 2개 본 혼합 정점으로 확장.
    /// </summary>
    internal sealed class HumanoidContactVertices
    {
        // 머리카락·치마는 다른 부위가 자연스럽게 겹칠 수 있는 천·머리 다발이라 뺌.
        private static readonly string[] ExcludedMaterialKeywords = { "hair", "skirt", "髪", "スカート" };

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
            foreach (SkinnedMeshRenderer renderer in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                result.CollectRenderer(renderer, parts, byBone);
            return result;
        }

        private void CollectRenderer(SkinnedMeshRenderer renderer, Dictionary<Transform, HumanoidContactPart> parts,
            Dictionary<(Transform, HumanoidContactPart), BoneVertices> byBone)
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
                if (excluded[i] || boneIndex < 0 || boneIndex >= bones.Length || boneIndex >= bindposes.Length ||
                    bones[boneIndex] == null || boneParts[boneIndex] == HumanoidContactPart.None)
                    continue;
                Add(bones[boneIndex], boneParts[boneIndex], !parts.ContainsKey(bones[boneIndex]), byBone,
                    bindposes[boneIndex].MultiplyPoint3x4(vertices[i]), bindposes[boneIndex].MultiplyVector(normals[i]).normalized);
            }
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
    }
}
