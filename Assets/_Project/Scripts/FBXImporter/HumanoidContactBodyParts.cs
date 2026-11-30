using System.Collections.Generic;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>손 접촉 판정에 쓰는 몸 부위. Body는 몸통·머리, Limb는 팔·다리.</summary>
    internal enum HumanoidContactPart { None, Body, LeftHand, RightHand, Limb }

    /// <summary>스키닝 본을 손 접촉 판정 부위로 나눔. 보조 본은 쉬는 자세에서 가장 가까운 Humanoid 본을 따름.</summary>
    internal static class HumanoidContactBodyParts
    {
        // 모든 Humanoid 본을 부위로 나눔. 몸통·머리 외 팔·다리는 Limb, 손가락은 해당 손.
        internal static Dictionary<Transform, HumanoidContactPart> Map(Animator animator)
        {
            var parts = new Dictionary<Transform, HumanoidContactPart>();
            for (var bone = HumanBodyBones.Hips; bone < HumanBodyBones.LastBone; bone++)
            {
                Transform transform = animator.GetBoneTransform(bone);
                if (transform != null) parts[transform] = PartOf(bone);
            }
            return parts;
        }

        private static HumanoidContactPart PartOf(HumanBodyBones bone)
        {
            switch (bone)
            {
                case HumanBodyBones.Hips: case HumanBodyBones.Spine: case HumanBodyBones.Chest: case HumanBodyBones.UpperChest:
                case HumanBodyBones.Neck: case HumanBodyBones.LeftShoulder: case HumanBodyBones.RightShoulder:
                case HumanBodyBones.Head: case HumanBodyBones.Jaw: case HumanBodyBones.LeftEye: case HumanBodyBones.RightEye:
                    return HumanoidContactPart.Body;
                case HumanBodyBones.LeftHand: return HumanoidContactPart.LeftHand;
                case HumanBodyBones.RightHand: return HumanoidContactPart.RightHand;
            }
            if (bone >= HumanBodyBones.LeftThumbProximal && bone <= HumanBodyBones.LeftLittleDistal) return HumanoidContactPart.LeftHand;
            if (bone >= HumanBodyBones.RightThumbProximal && bone <= HumanBodyBones.RightLittleDistal) return HumanoidContactPart.RightHand;
            return HumanoidContactPart.Limb;
        }

        // Humanoid가 아닌 보조 본은 쉬는 자세(bindpose)에서 가장 가까운 Humanoid 본의 부위를 따름.
        // 부모 기준이면 어깨 아래 위팔 보조 본·골반 아래 다리 변형 본의 팔·허벅지 피부가 몸통으로 잘못 분류되고,
        // 현재 자세 기준이면 준비 시점 손 위치에 따라 머리카락·가슴 보조 본이 손으로 분류될 수 있음.
        internal static HumanoidContactPart[] Resolve(Transform[] bones, Matrix4x4[] bindposes, Dictionary<Transform, HumanoidContactPart> parts)
        {
            var result = new HumanoidContactPart[bones.Length];
            var rest = new Vector3[bones.Length];
            var isHuman = new bool[bones.Length];
            for (int b = 0; b < bones.Length && b < bindposes.Length; b++)
            {
                rest[b] = bindposes[b].inverse.GetColumn(3);
                isHuman[b] = bones[b] != null && parts.TryGetValue(bones[b], out result[b]);
            }
            for (int b = 0; b < bones.Length && b < bindposes.Length; b++)
            {
                if (isHuman[b] || bones[b] == null) continue;
                int nearest = -1;
                for (int h = 0; h < bones.Length && h < bindposes.Length; h++)
                    if (isHuman[h] && (nearest < 0 || (rest[h] - rest[b]).sqrMagnitude < (rest[nearest] - rest[b]).sqrMagnitude))
                        nearest = h;
                result[b] = nearest < 0 ? HumanoidContactPart.None : RestrictHand(bones[b], result[nearest], parts);
            }
            return result;
        }

        // 손목 근처 팔뚝 비틀림 본처럼 손 본 아래가 아닌 보조 본은 손 표본으로 쓰지 않음.
        private static HumanoidContactPart RestrictHand(Transform bone, HumanoidContactPart part, Dictionary<Transform, HumanoidContactPart> parts)
        {
            if (part != HumanoidContactPart.LeftHand && part != HumanoidContactPart.RightHand) return part;
            for (Transform current = bone.parent; current != null; current = current.parent)
                if (parts.TryGetValue(current, out HumanoidContactPart ancestor) && ancestor == part) return part;
            return HumanoidContactPart.Limb;
        }
    }
}
