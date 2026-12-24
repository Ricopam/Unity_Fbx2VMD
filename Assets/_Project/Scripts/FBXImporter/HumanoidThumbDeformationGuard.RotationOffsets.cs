using System.Text;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    public partial class HumanoidThumbDeformationGuard
    {

        private Quaternion GetThumbRotationOffset(HumanBodyBones thumbBone)
        {
            switch (thumbBone)
            {
                case HumanBodyBones.LeftThumbProximal:
                    return GetProximalRotationOffsetRotation(false);
                case HumanBodyBones.RightThumbProximal:
                    return GetProximalRotationOffsetRotation(true);
                default:
                    return Quaternion.identity;
            }
        }

        private Quaternion GetProximalRotationOffsetRotation(Transform thumbTransform)
        {
            return GetProximalRotationOffsetRotation(TryResolveThumbSide(thumbTransform, out bool isRightThumb) && isRightThumb);
        }

        private Quaternion GetProximalRotationOffsetRotation(bool isRightThumb)
        {
            Vector3 offset = GetProximalRotationOffset(isRightThumb);
            if (offset.sqrMagnitude <= 0.000001f)
            {
                return Quaternion.identity;
            }

            return Quaternion.Euler(offset);
        }

        private Vector3 GetProximalRotationOffset(bool isRightThumb)
        {
            Vector3 offset = proximalLocalRotationOffset;
            if (isRightThumb && mirrorRightProximalLocalRotationOffset)
            {
                offset = new Vector3(offset.x, -offset.y, -offset.z);
            }

            return offset + (isRightThumb ? rightProximalLocalRotationOffset : leftProximalLocalRotationOffset);
        }

        private static bool IsRightHumanThumbBone(HumanBodyBones thumbBone)
        {
            switch (thumbBone)
            {
                case HumanBodyBones.RightThumbProximal:
                case HumanBodyBones.RightThumbIntermediate:
                case HumanBodyBones.RightThumbDistal:
                    return true;
                default:
                    return false;
            }
        }

        // Quaternion.Angle과 ==는 약 0.16도까지 같다고 판정해 천천히 바뀐 새 자세를 놓치므로 성분을 비교함.
        // 같은 회전을 되써도 성분이 0.0000002쯤 달라질 수 있어, 여유를 두고 0.000001까지 같다고 봄.
        private static bool IsSameRotation(Quaternion a, Quaternion b)
        {
            const float allowedError = 0.000001f;
            return Mathf.Abs(a.x - b.x) <= allowedError && Mathf.Abs(a.y - b.y) <= allowedError &&
                Mathf.Abs(a.z - b.z) <= allowedError && Mathf.Abs(a.w - b.w) <= allowedError;
        }

        private static bool TryNormalize(Vector3 value, out Vector3 normalized)
        {
            normalized = Vector3.zero;
            if (!IsFinite(value) || value.sqrMagnitude <= 0.00000001f)
            {
                return false;
            }

            normalized = value.normalized;
            return IsFinite(normalized);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(Quaternion rotation)
        {
            return IsFinite(rotation.x) &&
                IsFinite(rotation.y) &&
                IsFinite(rotation.z) &&
                IsFinite(rotation.w);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
