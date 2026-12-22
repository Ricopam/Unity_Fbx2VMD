using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 손목을 밀어낼 벡터만큼 옮기도록 위팔·팔뚝을 두 마디 IK로 다시 풀고 손 월드 회전은 유지함.
    /// 팔 길이 밖 목표는 닿는 거리까지만 옮겨 프레임마다 적용·미적용이 갈려 손이 튀지 않게 함.
    /// </summary>
    internal static class HumanoidArmPushoutSolver
    {
        private const float MinimumPushMeters = 0.00001f;
        private const float MaximumTargetErrorMeters = 0.001f;
        // 완전히 편 팔은 굽힘 평면이 정해지지 않으므로 팔 길이의 이 비율까지만 뻗음.
        private const float MaximumReachRatio = 0.995f;

        internal static bool TryApply(Transform upperArm, Transform lowerArm, Transform hand, Vector3 push)
        {
            if (upperArm == null || lowerArm == null || hand == null || push.sqrMagnitude < MinimumPushMeters * MinimumPushMeters)
                return false;
            Vector3 bendNormal = Vector3.Cross(lowerArm.position - upperArm.position, hand.position - lowerArm.position);
            if (bendNormal.sqrMagnitude < 1e-10f)
                return false;

            Quaternion upperRotation = upperArm.rotation, lowerRotation = lowerArm.rotation, handRotation = hand.rotation;
            Vector3 target = ClampToReach(upperArm, lowerArm, hand, hand.position + push);
            bool solved = HumanoidLegPoseSolver.TrySolve(upperArm, lowerArm, hand, target,
                bendNormal.normalized, out float targetError);
            hand.rotation = handRotation;
            // 굽힘 평면은 유지하므로 팔꿈치가 반대로 꺾였는지만 확인함.
            Vector3 bendAfter = Vector3.Cross(lowerArm.position - upperArm.position, hand.position - lowerArm.position);
            bool isAcceptable = solved && targetError <= MaximumTargetErrorMeters && Vector3.Dot(bendAfter, bendNormal) > 0f;
            if (isAcceptable)
                return true;
            upperArm.rotation = upperRotation;
            lowerArm.rotation = lowerRotation;
            hand.rotation = handRotation;
            return false;
        }

        private static Vector3 ClampToReach(Transform upperArm, Transform lowerArm, Transform hand, Vector3 target)
        {
            float reach = (Vector3.Distance(upperArm.position, lowerArm.position) +
                Vector3.Distance(lowerArm.position, hand.position)) * MaximumReachRatio;
            Vector3 fromShoulder = target - upperArm.position;
            return fromShoulder.magnitude <= reach ? target : upperArm.position + fromShoulder.normalized * reach;
        }
    }
}
