using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 본이 향하는 방향만 보고 T자세에서 벗어난 마디를 세우고 발을 바닥에 맞춤.
    /// 본 이름이나 축 방향에 의존하지 않으며, 허용 각도 안의 마디와 비틀림은 원래 자세를 유지함.
    /// </summary>
    internal static class HumanoidTPose
    {
        private const float BodyToleranceDegrees = 15f;
        private const float SpineToleranceDegrees = 30f;
        private const float ShoulderToleranceDegrees = 20f;
        private const float ArmToleranceDegrees = 5f;
        private const float HandToleranceDegrees = 10f;
        private const float UpperLegToleranceDegrees = 15f;
        private const float LowerLegToleranceDegrees = 20f;

        // 골반에서 발목까지의 길이에 대한 발목 높이의 비율. 바닥에 선 사람은 0.1 안팎임.
        private const float StandingAnkleRatio = 0.1f;
        private const float HighestAnkleRatio = 0.3f;

        private static readonly string[] SpineRoles = { "Spine", "Chest", "UpperChest", "Neck", "Head" };
        private static readonly string[] Fingers = { "Thumb", "Index", "Middle", "Ring", "Little" };

        /// <summary>
        /// 세운 마디의 역할 이름을 반환함. 모든 마디가 허용 각도 안이면 회전을 바꾸지 않고 빈 목록을 반환함.
        /// </summary>
        internal static List<string> Straighten(Transform root, HumanBone[] human)
        {
            Dictionary<string, Transform> bones = FindBonesByRole(root, human);
            var straightened = new List<string>();
            if (TryFaceForward(bones))
                straightened.Add("Hips");

            foreach ((string role, string child, Vector3 direction, float toleranceDegrees) in ListSegments(bones))
            {
                if (TryAim(bones, role, child, direction, toleranceDegrees))
                    straightened.Add(role);
            }

            StandOnGround(bones);
            return straightened;
        }

        private static Dictionary<string, Transform> FindBonesByRole(Transform root, HumanBone[] human)
        {
            Transform[] candidates = root.GetComponentsInChildren<Transform>(true);
            var bones = new Dictionary<string, Transform>();
            foreach (HumanBone entry in human)
            {
                if (HumanoidAvatarBuilder.TryFindUniqueMappedTransform(candidates, entry.boneName, out Transform bone))
                    bones[entry.humanName] = bone;
            }

            return bones;
        }

        // 눕거나 옆을 보는 몸을 정면(+Z)으로 똑바로 세움.
        private static bool TryFaceForward(IReadOnlyDictionary<string, Transform> bones)
        {
            if (!bones.TryGetValue("Hips", out Transform hips) ||
                !bones.TryGetValue("LeftUpperLeg", out Transform leftLeg) ||
                !bones.TryGetValue("RightUpperLeg", out Transform rightLeg) ||
                !bones.TryGetValue("LeftUpperArm", out Transform leftArm) ||
                !bones.TryGetValue("RightUpperArm", out Transform rightArm))
                return false;

            // 척추 첫 마디는 골반보다 앞뒤로 떨어진 리그가 있어, 다리에서 팔까지의 긴 구간으로 몸의 위쪽을 구함.
            Vector3 right = (rightLeg.position - leftLeg.position).normalized;
            Vector3 legsToArms = leftArm.position + rightArm.position - leftLeg.position - rightLeg.position;
            Vector3 up = Vector3.ProjectOnPlane(legsToArms, right).normalized;
            Vector3 forward = Vector3.Cross(right, up);
            if (forward == Vector3.zero)
                return false;

            Quaternion body = Quaternion.LookRotation(forward, up);
            if (Quaternion.Angle(body, Quaternion.identity) <= BodyToleranceDegrees)
                return false;

            hips.rotation = Quaternion.Inverse(body) * hips.rotation;
            return true;
        }

        // 부모를 돌리면 자식도 함께 돌아가므로 몸쪽 마디부터 끝 마디 순서로 나열함.
        private static IEnumerable<(string Role, string Child, Vector3 Direction, float ToleranceDegrees)> ListSegments(
            IReadOnlyDictionary<string, Transform> bones)
        {
            // 가슴·목이 없는 리그도 있어 연결된 본끼리만 이음.
            string[] spine = SpineRoles.Where(bones.ContainsKey).ToArray();
            for (int i = 1; i < spine.Length; i++)
                yield return (spine[i - 1], spine[i], Vector3.up, SpineToleranceDegrees);

            foreach ((string side, Vector3 outward) in new[] { ("Left", Vector3.left), ("Right", Vector3.right) })
            {
                yield return ($"{side}Shoulder", $"{side}UpperArm", outward, ShoulderToleranceDegrees);
                yield return ($"{side}UpperArm", $"{side}LowerArm", outward, ArmToleranceDegrees);
                yield return ($"{side}LowerArm", $"{side}Hand", outward, ArmToleranceDegrees);
                yield return ($"{side}Hand", $"{side} Middle Proximal", outward, HandToleranceDegrees);
                foreach (string finger in Fingers)
                {
                    // 엄지는 T자세에서도 옆과 앞의 가운데를 향함.
                    Vector3 direction = finger == "Thumb" ? (outward + Vector3.forward).normalized : outward;
                    yield return ($"{side} {finger} Proximal", $"{side} {finger} Intermediate", direction, HandToleranceDegrees);
                    yield return ($"{side} {finger} Intermediate", $"{side} {finger} Distal", direction, HandToleranceDegrees);
                }

                yield return ($"{side}UpperLeg", $"{side}LowerLeg", Vector3.down, UpperLegToleranceDegrees);
                yield return ($"{side}LowerLeg", $"{side}Foot", Vector3.down, LowerLegToleranceDegrees);
            }
        }

        private static bool TryAim(
            IReadOnlyDictionary<string, Transform> bones,
            string role,
            string childRole,
            Vector3 direction,
            float toleranceDegrees)
        {
            if (!bones.TryGetValue(role, out Transform bone) || !bones.TryGetValue(childRole, out Transform child))
                return false;

            Vector3 current = child.position - bone.position;
            if (Vector3.Angle(current, direction) <= toleranceDegrees)
                return false;

            bone.rotation = Quaternion.FromToRotation(current, direction) * bone.rotation;
            return true;
        }

        // Unity는 기준 자세의 몸 높이를 사람 크기로 씀. 골반이 원점에 있거나 누운 채 저장된 파일은 그 크기가 0에 가까워짐.
        private static void StandOnGround(IReadOnlyDictionary<string, Transform> bones)
        {
            if (!bones.TryGetValue("Hips", out Transform hips) ||
                !bones.TryGetValue("LeftFoot", out Transform leftFoot) ||
                !bones.TryGetValue("RightFoot", out Transform rightFoot))
                return;

            float ankleHeight = Mathf.Min(leftFoot.position.y, rightFoot.position.y);
            float legLength = hips.position.y - ankleHeight;
            bool isStanding = ankleHeight >= 0f && ankleHeight <= legLength * HighestAnkleRatio;
            if (!isStanding)
                hips.position += Vector3.up * (legLength * StandingAnkleRatio - ankleHeight);
        }
    }
}
