using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    public partial class HumanoidThumbDeformationGuard
    {
        private readonly Dictionary<Transform, Quaternion> _initialLocalRotations = new Dictionary<Transform, Quaternion>();
        private readonly Dictionary<Transform, Vector3> _initialLocalPositions = new Dictionary<Transform, Vector3>();
        private readonly Dictionary<Transform, Quaternion> _lastRawLocalRotations = new Dictionary<Transform, Quaternion>();
        private readonly Dictionary<Transform, Quaternion> _lastCorrectedLocalRotations = new Dictionary<Transform, Quaternion>();
        private readonly Dictionary<Transform, bool> _cachedThumbSides = new Dictionary<Transform, bool>();
        private bool _warningLogged;
        private int _lastFrameCorrectionCount;
        private int _correctionsAppliedTotal;
        private int _framesWithCorrections;

        private static readonly HumanBodyBones[] ThumbBones =
        {
            HumanBodyBones.LeftThumbProximal,
            HumanBodyBones.LeftThumbIntermediate,
            HumanBodyBones.LeftThumbDistal,
            HumanBodyBones.RightThumbProximal,
            HumanBodyBones.RightThumbIntermediate,
            HumanBodyBones.RightThumbDistal
        };

        // 재생기가 쓴 자세에서 매번 다시 계산하도록 모든 본을 보정 전으로 되돌림.
        // 장치의 지난 결과나 지난 자세가 입력에 섞이면 엄지가 튀고, 멈춘 화면에서 모양이 바뀜.
        private void RestoreRawPose()
        {
            foreach (KeyValuePair<Transform, Quaternion> pair in _initialLocalRotations)
            {
                Transform bone = pair.Key;
                if (bone == null)
                {
                    continue;
                }
                Quaternion rawRotation = bone.localRotation;
                bool isLastResult =
                    _lastCorrectedLocalRotations.TryGetValue(bone, out Quaternion lastCorrectedRotation) &&
                    IsSameRotation(rawRotation, lastCorrectedRotation);
                if (isLastResult)
                {
                    rawRotation = _lastRawLocalRotations[bone];
                }
                else if (!IsFinite(rawRotation))
                {
                    rawRotation = pair.Value;
                }
                _lastRawLocalRotations[bone] = rawRotation;
                bone.localRotation = rawRotation;
                if (syncDetachedThumbBaseHelperPositions && _detachedThumbBaseHelperSources.ContainsKey(bone))
                {
                    // 보조 본의 위치는 이 장치만 옮기므로 기준 위치가 보정 전 위치임.
                    bone.localPosition = _initialLocalPositions[bone];
                }
            }
        }

        // 쓴 값과 저장된 값이 다를 수 있어, 보정을 모두 마친 뒤 본에서 다시 읽어 기억함.
        private void RememberCorrectedRotations()
        {
            foreach (Transform bone in _initialLocalRotations.Keys)
            {
                if (bone != null)
                {
                    _lastCorrectedLocalRotations[bone] = bone.localRotation;
                }
            }
        }
    }
}
