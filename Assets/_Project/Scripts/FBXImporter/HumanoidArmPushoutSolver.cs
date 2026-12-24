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
        // 뻗는 한계는 이만큼 밀 때까지 서서히 적용함. 처음부터 다 적용하면 살짝만 밀어도 편 팔의 팔꿈치가 한 프레임에 20mm쯤 나옴.
        private const float FullReachLimitPushMeters = 0.01f;
        // 지금 자세의 굽힘이 30도일 때 기준과 비중이 같아짐(sin 30도의 2배가 1).
        private const float CurrentBendWeight = 2f;
        // 반대로 굽어 있던 팔꿈치는 이만큼 밀 때까지 나눠 돌림.
        private const float FullTurnPushMeters = 0.001f;

        /// <param name="bendReference">모델의 팔꿈치가 굽는 방향(위팔 로컬 굽힘 법선). 0이면 지금 자세에서 구한 방향만 씀.</param>
        internal static bool TryApply(Transform upperArm, Transform lowerArm, Transform hand, Vector3 push, Vector3 bendReference)
        {
            if (upperArm == null || lowerArm == null || hand == null || push.sqrMagnitude < MinimumPushMeters * MinimumPushMeters)
                return false;
            Vector3 target = ClampToReach(upperArm, lowerArm, hand, push);
            Vector3 bendNormal = CalculateBendNormal(lowerArm.position - upperArm.position, hand.position - lowerArm.position,
                target - upperArm.position, upperArm.rotation * bendReference, CalculateTurnRatio(push.magnitude));
            if (bendNormal.sqrMagnitude < 1e-10f)
                return false;

            Quaternion upperRotation = upperArm.rotation, lowerRotation = lowerArm.rotation, handRotation = hand.rotation;
            bool solved = HumanoidLegPoseSolver.TrySolve(upperArm, lowerArm, hand, target,
                bendNormal.normalized, out float targetError);
            hand.rotation = handRotation;
            // 정한 굽힘 방향과 반대로 꺾였는지만 확인함.
            Vector3 bendAfter = Vector3.Cross(lowerArm.position - upperArm.position, hand.position - lowerArm.position);
            bool isAcceptable = solved && targetError <= MaximumTargetErrorMeters && Vector3.Dot(bendAfter, bendNormal) > 0f;
            if (isAcceptable)
                return true;
            upperArm.rotation = upperRotation;
            lowerArm.rotation = lowerRotation;
            hand.rotation = handRotation;
            return false;
        }

        // 거의 편 팔은 작은 흔들림에도 자세에서 구한 굽힘 방향이 뒤집혀, 그 방향으로 풀면 팔꿈치가 반대쪽으로 튐.
        // 그래서 편 팔은 모델 기준을, 잘 굽은 팔은 지금 자세를 따름. 위팔 비틀림을 나누는 방식에 따라 기준이 실제와 크게 어긋나는 모델도 있음.
        private static Vector3 CalculateBendNormal(Vector3 upper, Vector3 lower, Vector3 toTarget, Vector3 reference, float turnRatio)
        {
            Vector3 axis = toTarget.normalized;
            Vector3 trustedNormal = reference + Vector3.Cross(upper.normalized, lower.normalized) * CurrentBendWeight;
            Vector3 trustedSide = Vector3.Cross(axis, trustedNormal).normalized;
            // 옮긴 손 거리에서 팔꿈치가 어깨와 손을 잇는 선에서 떨어지는 거리.
            float distance = toTarget.magnitude;
            float along = (distance * distance + upper.sqrMagnitude - lower.sqrMagnitude) / (2f * distance);
            float radius = Mathf.Sqrt(Mathf.Max(0f, upper.sqrMagnitude - along * along));
            // 지금 팔꿈치의 옆 치우침은 남기고 나머지만 믿을 수 있는 쪽으로 보냄. 이미 그쪽에 있던 팔꿈치는 조금만 밀면 조금만 움직임.
            // FromToRotation은 0.08도보다 작은 차이를 돌리지 않으므로 팔 길이 방향 성분을 먼저 빼야 팔꿈치 방향이 어긋나지 않음.
            Vector3 current = Quaternion.FromToRotation(upper + lower, toTarget) * Vector3.ProjectOnPlane(upper, upper + lower);
            Vector3 sideways = Vector3.ProjectOnPlane(Vector3.ClampMagnitude(current, radius), trustedSide);
            Vector3 trusted = sideways + trustedSide * Mathf.Sqrt(Mathf.Max(0f, radius * radius - sideways.sqrMagnitude));
            // 반대로 굽어 있던 팔꿈치는 한 번에 넘기면 밀기가 켜지고 꺼지는 순간 튀므로 정해진 비율만큼만 돌림.
            float remainingDegrees = Vector3.SignedAngle(trusted, current, axis) * (1f - turnRatio);
            return Vector3.Cross(Quaternion.AngleAxis(remainingDegrees, axis) * trusted, axis);
        }

        // 밀기는 시작할 때 몇 프레임 만에 수십 배로 커지므로 로그로 나눠야 프레임마다 고르게 돎.
        private static float CalculateTurnRatio(float push) =>
            Mathf.InverseLerp(Mathf.Log(MinimumPushMeters), Mathf.Log(FullTurnPushMeters), Mathf.Log(push));

        private static Vector3 ClampToReach(Transform upperArm, Transform lowerArm, Transform hand, Vector3 push)
        {
            float reachRatio = Mathf.Lerp(1f, MaximumReachRatio, push.magnitude / FullReachLimitPushMeters);
            float reach = (Vector3.Distance(upperArm.position, lowerArm.position) +
                Vector3.Distance(lowerArm.position, hand.position)) * reachRatio;
            Vector3 fromShoulder = hand.position + push - upperArm.position;
            return fromShoulder.magnitude <= reach ? hand.position + push : upperArm.position + fromShoulder.normalized * reach;
        }
    }
}
