using System;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 모델 복제본을 근육 중립 자세로 만든 뒤 허벅지·위팔 로컬 굽힘 평면을 취득함. 결과는 호출 시점의 자세와 무관함.
    /// 모델·Avatar가 바뀔 때 다시 취득하고 같은 재생 세션에서는 결과를 보관함.
    /// </summary>
    internal static class HumanoidLegBendCalibration
    {
        internal static bool TryCapture(Animator source, out Vector3 leftNormal, out Vector3 rightNormal) => TryCaptureLimbs(source,
            new[] { HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot },
            new[] { HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot }, out leftNormal, out rightNormal);

        internal static bool TryCaptureArms(Animator source, out Vector3 leftNormal, out Vector3 rightNormal) => TryCaptureLimbs(source,
            new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand },
            new[] { HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand }, out leftNormal, out rightNormal);

        private static bool TryCaptureLimbs(Animator source, HumanBodyBones[] leftBones, HumanBodyBones[] rightBones,
            out Vector3 leftNormal, out Vector3 rightNormal)
        {
            leftNormal = Vector3.zero;
            rightNormal = Vector3.zero;
            if (source == null || source.avatar == null || !source.avatar.isValid || !source.avatar.isHuman) return false;
            GameObject temporaryRoot = null;
            try
            {
                // 비활성 부모 아래 복제하여 원본 변경과 복제된 동작 스크립트 실행을 피함.
                temporaryRoot = new GameObject("무릎 굽힘 교정") { hideFlags = HideFlags.HideAndDontSave };
                temporaryRoot.SetActive(false);
                GameObject clone = UnityEngine.Object.Instantiate(source.gameObject, temporaryRoot.transform, false);
                Animator animator = clone.GetComponent<Animator>();
                using (var handler = new HumanPoseHandler(animator.avatar, animator.transform))
                {
                    HumanPose pose = new HumanPose();
                    handler.GetHumanPose(ref pose);
                    // 근육값을 모두 0(중립 자세)으로 두어 재는 순간의 자세가 기준에 섞이지 않게 함.
                    // 현재 자세를 남기면 클립 첫 프레임 자세에 따라 같은 모델의 무릎 기준이 달라짐. 종아리 굽힘 0은 무릎이 굽은 자세임.
                    Array.Clear(pose.muscles, 0, pose.muscles.Length);
                    handler.SetHumanPose(ref pose);
                    if (!TryReadNormal(animator, leftBones, out Vector3 left) || !TryReadNormal(animator, rightBones, out Vector3 right)) return false;
                    leftNormal = left;
                    rightNormal = right;
                    return true; } } catch (UnityException)
            {
                return false; } finally
            {
                if (temporaryRoot != null) UnityEngine.Object.DestroyImmediate(temporaryRoot); } }

        private static bool TryReadNormal(Animator animator, HumanBodyBones[] bones, out Vector3 normal)
        {
            normal = Vector3.zero;
            Transform upper = animator.GetBoneTransform(bones[0]);
            Transform lower = animator.GetBoneTransform(bones[1]);
            Transform end = animator.GetBoneTransform(bones[2]);
            if (upper == null || lower == null || end == null ||
                !lower.IsChildOf(upper) || !end.IsChildOf(lower))
                return false;

            Vector3 cross = Vector3.Cross((lower.position - upper.position).normalized,
                (end.position - lower.position).normalized);
            float squared = cross.sqrMagnitude;
            // 사용자 Avatar의 좁은 근육 범위가 교정 뒤에도 거의 직선인 자세를 만들면 채택하지 않음.
            if (float.IsNaN(squared) || float.IsInfinity(squared) || squared < 0.25f)
                return false;

            normal = Quaternion.Inverse(upper.rotation) * (cross / Mathf.Sqrt(squared));
            return true;
        }
    }
}
