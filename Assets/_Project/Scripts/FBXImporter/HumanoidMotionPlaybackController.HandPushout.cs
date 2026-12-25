using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    internal sealed partial class HumanoidMotionPlaybackController
    {
        // 이보다 큰 밀어내기는 반대편 면을 잡은 오측정이거나 팔 자세 자체가 다른 경우라 보정하지 않음.
        private const float MaximumHandPushMeters = 0.08f;
        private HumanoidHandContactField _handContactField;
        private HumanoidHandPushoutTrack _leftHandPushout;
        private HumanoidHandPushoutTrack _rightHandPushout;
        private Transform[] _leftArm;
        private Transform[] _rightArm;
        // 위팔 로컬의 팔꿈치 기준 굽힘 방향.
        private Vector3 _leftArmBend;
        private Vector3 _rightArmBend;
        private bool _isPreparingHandPushout;

        /// <summary>손 밀어내기 사용 여부. 끄면 다음 준비부터 기록·적용하지 않음.</summary>
        internal bool UseHandContactPushout { get; set; } = true;

        // 기록은 프레임 편집 없는 자세 기준이라 편집이 생기면 적용하지 않음.
        private bool CanUseHandPushout => !_isPreparingHandPushout && _handContactField != null &&
            (_poseCorrectionDocument == null || _poseCorrectionDocument.FrameCount == 0);

        private void RecordHandFrame(ContactRecording recording, int frame)
        {
            // 밀기 전 손 위치여야 원본 손이 몸에 머무는지 볼 수 있음.
            recording.LeftHold?.Record(frame, _leftArm[2].position);
            recording.RightHold?.Record(frame, _rightArm[2].position);
            recording.Left[frame] = MeasureHandPush(recording.Hands, false, out recording.IsLeftRejected[frame]);
            recording.Right[frame] = MeasureHandPush(recording.Hands, true, out recording.IsRightRejected[frame]);
        }

        // 한 번 밀어 본 뒤 남은 깊이를 더 재서 깊은 관통도 표면까지 빼냄. 팔 자세는 다음 평가가 덮어씀.
        // isRejected: 상한을 넘어 버린 프레임. 값 0만으로는 관통 없음과 구분되지 않아 손가락 순회가 건너뛸 수 있게 따로 알림.
        private Vector3 MeasureHandPush(HumanoidHandContactField field, bool isRight, out bool isRejected)
        {
            Vector3 push = field.MeasurePush(isRight, out _);
            Transform[] arm = isRight ? _rightArm : _leftArm;
            if (push != Vector3.zero && TryPushArm(arm, push))
            {
                _armSupportPoseApplier.Apply();
                push += field.MeasurePush(isRight, out _);
            }
            isRejected = push.magnitude > MaximumHandPushMeters;
            return isRejected ? Vector3.zero : push;
        }

        // 기록한 하체 설정을 준비 뒤 바꾸면 궤적이 맞지 않으므로 설정 변경 시 다시 준비해야 함(세션 경로는 준비 뒤 바꾸지 않음).
        private void ApplyHandContactPushout(float frame)
        {
            if (CanUseHandPushout)
                ApplyHandPushoutTracks(frame);
        }

        private void ApplyHandPushoutTracks(float frame)
        {
            bool movedLeft = _leftHandPushout != null && TryPushArm(_leftArm, _leftHandPushout.Sample(frame));
            bool movedRight = _rightHandPushout != null && TryPushArm(_rightArm, _rightHandPushout.Sample(frame));
            // 위팔 보조 본은 위팔 회전을 복사해 두므로 팔을 다시 풀었으면 따라 맞춰 소매 피부가 옛 회전에 남지 않게 함.
            if (movedLeft || movedRight)
                _armSupportPoseApplier.Apply();
        }

        private void ResolveArms(Animator animator)
        {
            _leftArm = ArmBones(animator, false);
            _rightArm = ArmBones(animator, true);
            if (!HumanoidLegBendCalibration.TryCaptureArms(animator, out _leftArmBend, out _rightArmBend))
                Debug.LogWarning("팔꿈치 기준 굽힘 방향을 구하지 못해 손 밀어내기가 자세에서 구한 방향만 씁니다(거의 편 팔의 팔꿈치가 튈 수 있음).");
        }

        private bool TryPushArm(Transform[] arm, Vector3 push) =>
            HumanoidArmPushoutSolver.TryApply(arm[0], arm[1], arm[2], push, arm == _leftArm ? _leftArmBend : _rightArmBend);

        private static Transform[] ArmBones(Animator animator, bool isRight) => new[]
        {
            animator.GetBoneTransform(isRight ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm),
            animator.GetBoneTransform(isRight ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm),
            animator.GetBoneTransform(isRight ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand),
        };

        // 밀어내기 궤적이 바뀌면 같은 클립이라도 재생 자세가 달라지므로 자세 캐시 키에 포함함.
        private string GetHandPushoutCacheIdentity()
        {
            if (!CanUseHandPushout)
                return string.Empty;
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(_leftHandPushout != null);
            _leftHandPushout?.WriteCacheIdentity(writer);
            writer.Write(_rightHandPushout != null);
            _rightHandPushout?.WriteCacheIdentity(writer);
            WriteFingerConformCacheIdentity(writer);
            writer.Flush();
            stream.Position = 0;
            using var hash = SHA256.Create();
            return "\nhand-pushout:" + BitConverter.ToString(hash.ComputeHash(stream));
        }

        private void ClearHandContactPushout()
        {
            _handContactField = null;
            _leftHandPushout = _rightHandPushout = null;
            _leftArm = _rightArm = null;
            ClearFingerContactConform();
        }

        // 클립 단위로 준비한 보정을 모두 비움.
        private void ClearPreparedClipCorrections()
        {
            ClearHandContactPushout();
            ClearSleeveFlapPushout();
            ClearClipFootPlan();
        }
    }
}
