using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>손 접촉 판정에 쓰는 몸 부위. Body는 몸통·머리, Arm은 위팔·팔뚝, Leg는 허벅지부터 발가락.</summary>
    internal enum HumanoidContactPart { None, Body, LeftHand, RightHand, Arm, Leg }

    /// <summary>스키닝 본을 손 접촉 판정 부위로 나눔. 보조 본은 부모 쪽 Humanoid 본을 따르고, 다른 Humanoid 본과 겹치면 그 본을 따름.</summary>
    internal static class HumanoidContactBodyParts
    {
        // 모든 Humanoid 본을 부위로 나눔. 몸통·머리 외 팔은 Arm, 다리는 Leg, 손가락은 해당 손.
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
            return IsLeg(bone) ? HumanoidContactPart.Leg : HumanoidContactPart.Arm;
        }

        // 보조 본이 부모 Humanoid 본보다 이 비율 이상 다른 Humanoid 본에 가까우면 그 본과 겹친 변형 본으로 봄.
        private const float CoincidentDistanceRatio = 0.25f;

        // Humanoid가 아닌 보조 본은 부모 쪽 Humanoid 본의 부위를 따르되, 쉬는 자세(bindpose)에서 다른 Humanoid 본과 거의 겹치면 그 본을 따름.
        // 겹침 판정: 골반 아래 다리 변형 본·어깨 아래 위팔 보조 본은 허벅지·위팔과 같은 자리라 다리·팔로 분류.
        // 부모 기준 유지: 골반 아래 치마·상의 밑단 본은 몸통 표면으로 남겨 손이 옷 밑단 안으로 들어가지 않게 함.
        internal static HumanoidContactPart[] Resolve(Transform[] bones, Matrix4x4[] bindposes, Dictionary<Transform, HumanoidContactPart> parts)
        {
            int count = Mathf.Min(bones.Length, bindposes.Length);
            var result = new HumanoidContactPart[bones.Length];
            var rest = new Vector3[count];
            var humanIndex = new Dictionary<Transform, int>();
            for (int b = 0; b < count; b++)
            {
                rest[b] = bindposes[b].inverse.GetColumn(3);
                if (bones[b] != null && parts.TryGetValue(bones[b], out result[b])) humanIndex[bones[b]] = b;
            }
            for (int b = 0; b < count; b++)
                if (bones[b] != null && !humanIndex.ContainsKey(bones[b]))
                    result[b] = RestrictHand(bones[b], ResolveHelperPart(b, bones, rest, humanIndex, parts), parts);
            return result;
        }

        private static HumanoidContactPart ResolveHelperPart(int bone, Transform[] bones, Vector3[] rest,
            Dictionary<Transform, int> humanIndex, Dictionary<Transform, HumanoidContactPart> parts)
        {
            // Humanoid 본이 하나도 없는 별도 메시(머리카락·코트 등)는 이전처럼 판정에서 뺌.
            if (humanIndex.Count == 0)
                return HumanoidContactPart.None;
            Transform anchor = bones[bone].parent;
            while (anchor != null && !parts.ContainsKey(anchor)) anchor = anchor.parent;
            int nearest = -1;
            foreach (int h in humanIndex.Values)
                if (nearest < 0 || (rest[h] - rest[bone]).sqrMagnitude < (rest[nearest] - rest[bone]).sqrMagnitude)
                    nearest = h;
            if (anchor == null)
                return parts[bones[nearest]];
            // 기준 본이 이 메시에 없으면 쉬는 자세 거리를 알 수 없어 준비 시점 계층 위치로 비교함.
            bool hasAnchorRest = humanIndex.TryGetValue(anchor, out int anchorIndex);
            float anchorDistance = hasAnchorRest ? (rest[anchorIndex] - rest[bone]).magnitude
                : Vector3.Distance(anchor.position, bones[bone].position);
            float nearestDistance = hasAnchorRest ? (rest[nearest] - rest[bone]).magnitude
                : Vector3.Distance(bones[nearest].position, bones[bone].position);
            bool isCoincident = nearestDistance < anchorDistance * CoincidentDistanceRatio;
            return isCoincident ? parts[bones[nearest]] : parts[anchor];
        }

        // 손목 근처 팔뚝 비틀림 본처럼 손 본 아래가 아닌 보조 본은 손 표본으로 쓰지 않음.
        private static HumanoidContactPart RestrictHand(Transform bone, HumanoidContactPart part, Dictionary<Transform, HumanoidContactPart> parts)
        {
            if (part != HumanoidContactPart.LeftHand && part != HumanoidContactPart.RightHand) return part;
            for (Transform current = bone.parent; current != null; current = current.parent)
                if (parts.TryGetValue(current, out HumanoidContactPart ancestor) && ancestor == part) return part;
            return HumanoidContactPart.Arm;
        }

        private static bool IsLeg(HumanBodyBones bone) => bone switch
        {
            HumanBodyBones.LeftUpperLeg or HumanBodyBones.RightUpperLeg or HumanBodyBones.LeftLowerLeg or HumanBodyBones.RightLowerLeg or
                HumanBodyBones.LeftFoot or HumanBodyBones.RightFoot or HumanBodyBones.LeftToes or HumanBodyBones.RightToes => true,
            _ => false,
        };
    }
}
