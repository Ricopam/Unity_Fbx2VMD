using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// FBX를 불러와 재생 세션으로 잇는 흐름을 조정함.
    /// ConvertAsync는 요청을 검증하고 RunSessionAsync는 변환 use case 순서를 소유함.
    /// B-6d 리팩터링으로 분리함.
    /// </summary>
    public partial class FBXConversionCoordinator
    {
        internal static void RecaptureTargetGuardBaselines(
            GameObject targetObject,
            bool shouldRecapture)
        {
            if (!shouldRecapture || targetObject == null)
            {
                return;
            }

            HumanoidArmDeformationGuard armGuard =
                targetObject.GetComponent<HumanoidArmDeformationGuard>();
            if (armGuard != null && armGuard.enabled)
            {
                armGuard.RecaptureBaseline();
            }

            HumanoidThumbDeformationGuard thumbGuard =
                targetObject.GetComponent<HumanoidThumbDeformationGuard>();
            if (thumbGuard != null && thumbGuard.enabled)
            {
                thumbGuard.RecaptureBaseline();
            }
        }

        internal static bool TryResolveTargetAnimator(
            GameObject targetObject,
            out Animator targetAnimator,
            out string errorMessage)
        {
            targetAnimator = null;
            if (targetObject == null)
            {
                errorMessage = "Target Character가 지정되어 있지 않습니다.";
                return false;
            }

            targetAnimator = targetObject.GetComponent<Animator>();
            if (targetAnimator == null ||
                targetAnimator.avatar == null ||
                !targetAnimator.avatar.isValid ||
                !targetAnimator.avatar.isHuman)
            {
                targetAnimator = null;
                errorMessage = "Target Character에 유효한 Humanoid Avatar가 없습니다.";
                return false;
            }

            errorMessage = string.Empty;
            return true;
        }
    }
}
