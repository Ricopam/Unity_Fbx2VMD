using System;
using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 한쪽 신발(발·발가락 뼈를 따라 움직이는 정점)의 바인드 자세 월드 위치와 발가락 비율을 모음.
    /// 신발 앞쪽 방향과 발·발가락 뼈의 바인드 자세도 이때 함께 정함.
    /// </summary>
    internal sealed class HumanoidShoeVertices
    {
        // 발 계열 가중치 합이 이 이상인 정점만 신발 정점으로 봄(밑창 표본기와 같은 기준).
        internal const float MinimumFootWeight = 0.5f;

        internal enum BoneKind { Other, Foot, Toes }

        internal readonly Transform Foot, Toes;
        internal readonly Vector3 Up;
        internal readonly List<Vector3> Worlds = new List<Vector3>();
        internal readonly List<float> ToeShares = new List<float>();
        internal Vector3 Forward { get; private set; }
        // 바인드 자세에서 뼈 로컬 좌표를 월드로 옮기는 행렬.
        internal Matrix4x4 FootBind { get; private set; }
        internal Matrix4x4 ToesBind { get; private set; }

        private HumanoidShoeVertices(Transform foot, Transform toes, Vector3 up)
        {
            Foot = foot;
            Toes = toes;
            Up = up;
        }

        /// <summary>발가락 뼈가 없거나 신발 정점을 읽지 못하면 null.</summary>
        internal static HumanoidShoeVertices Collect(Animator animator, SkinnedMeshRenderer[] renderers,
            HumanBodyBones footBone, HumanBodyBones toesBone)
        {
            Transform foot = animator.GetBoneTransform(footBone), toes = animator.GetBoneTransform(toesBone);
            if (foot == null || toes == null || !toes.IsChildOf(foot)) return null;
            var shoe = new HumanoidShoeVertices(foot, toes, animator.transform.up);
            foreach (SkinnedMeshRenderer renderer in renderers)
                shoe.Add(renderer);
            return shoe.Worlds.Count > 0 ? shoe : null;
        }

        private void Add(SkinnedMeshRenderer renderer)
        {
            Mesh mesh = renderer != null ? renderer.sharedMesh : null;
            if (!CanRead(mesh) || !TryResolveBinding(renderer, mesh, out Matrix4x4 meshToWorld)) return;
            Transform[] bones = renderer.bones;
            Vector3[] vertices = mesh.vertices;
            byte[] counts = mesh.GetBonesPerVertex().ToArray();
            BoneWeight1[] weights = mesh.GetAllBoneWeights().ToArray();
            int offset = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                SplitWeight(bones, weights, offset, counts[i], out float total, out float toe);
                offset += counts[i];
                if (total < MinimumFootWeight) continue;
                Worlds.Add(meshToWorld.MultiplyPoint3x4(vertices[i]));
                ToeShares.Add(toe / total);
            }
        }

        private bool TryResolveBinding(SkinnedMeshRenderer renderer, Mesh mesh, out Matrix4x4 meshToWorld)
        {
            meshToWorld = renderer.transform.localToWorldMatrix;
            Transform[] bones = renderer.bones;
            Matrix4x4[] bindposes = mesh.bindposes;
            int footIndex = Array.IndexOf(bones, Foot), toesIndex = Array.IndexOf(bones, Toes);
            if (footIndex < 0 || toesIndex < 0 || bindposes.Length != bones.Length) return false;
            if (Forward != Vector3.zero) return true;
            Matrix4x4 footBind = meshToWorld * bindposes[footIndex].inverse, toesBind = meshToWorld * bindposes[toesIndex].inverse;
            Vector3 forward = Vector3.ProjectOnPlane(toesBind.GetPosition() - footBind.GetPosition(), Up);
            if (forward.sqrMagnitude < 0.00000001f) return false;
            Forward = forward.normalized;
            FootBind = footBind;
            ToesBind = toesBind;
            return true;
        }

        /// <summary>정점 영향 중 이 발(발가락 포함)의 가중치 합과 그 가운데 발가락 이하 뼈의 몫을 구함.</summary>
        internal void SplitWeight(Transform[] bones, IReadOnlyList<BoneWeight1> weights, int offset, int count,
            out float total, out float toe)
        {
            total = toe = 0f;
            for (int k = offset; k < offset + count; k++)
            {
                BoneKind kind = Classify(bones, weights[k].boneIndex);
                if (kind == BoneKind.Other) continue;
                total += weights[k].weight;
                if (kind == BoneKind.Toes) toe += weights[k].weight;
            }
        }

        internal BoneKind Classify(Transform[] bones, int index)
        {
            Transform bone = index >= 0 && index < bones.Length ? bones[index] : null;
            if (bone == null) return BoneKind.Other;
            if (bone.IsChildOf(Toes)) return BoneKind.Toes;
            return bone.IsChildOf(Foot) ? BoneKind.Foot : BoneKind.Other;
        }

        // 빌드에서 Read/Write가 꺼진 메시는 읽을 수 없어 건너뜀(Editor는 읽기 가능).
        internal static bool CanRead(Mesh mesh) => mesh != null && (mesh.isReadable || Application.isEditor);
    }
}
