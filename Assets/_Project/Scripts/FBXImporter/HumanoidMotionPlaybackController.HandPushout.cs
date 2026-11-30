using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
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
        private bool _isPreparingHandPushout;
        // 골반 포락선 기록 순회가 프레임마다 부르는 손 측정. 공유 준비 중에만 설정됨.
        private Action<int> _recordHandFrame;

        /// <summary>손 밀어내기 사용 여부. 끄면 다음 준비부터 기록·적용하지 않음.</summary>
        internal bool UseHandContactPushout { get; set; } = true;

        // 기록은 프레임 편집 없는 자세 기준이라 편집이 생기면 적용하지 않음.
        private bool CanUseHandPushout => !_isPreparingHandPushout && _handContactField != null &&
            (_poseCorrectionDocument == null || _poseCorrectionDocument.FrameCount == 0);

        /// <summary>
        /// 골반 낮춤 포락선과 손 밀어내기를 준비함. 포락선 기록 순회에서 손도 함께 재서 전 프레임 순회를 한 번 줄임.
        /// 포락선의 골반 이동은 상체를 통째로 옮겨 손·몸통 상대 위치를 바꾸지 않으므로 포락선 적용 전 자세에서 재도 같음.
        /// 포락선을 준비하지 않는 설정이면 손만 따로 순회함.
        /// </summary>
        internal void PreparePelvisEnvelopeAndHandPushout(Animator animator)
        {
            HumanoidHandContactField field = BeginHandContactPushout(animator);
            if (field == null)
            {
                PreparePelvisLoweringEnvelope(animator);
                return;
            }
            var left = new Vector3[LastFrameIndex + 1];
            var right = new Vector3[left.Length];
            bool isRecorded = false;
            _recordHandFrame = frame => { RecordHandFrame(field, frame, left, right); isRecorded = true; };
            try
            {
                PreparePelvisLoweringEnvelope(animator);
            }
            finally
            {
                _recordHandFrame = null;
            }
            FinishHandContactPushout(field, left, right, isRecorded);
        }

        /// <summary>클립 전 프레임의 최종 자세에서 손이 몸통·머리에 파묻힌 만큼 밀어낼 벡터를 기록하고 시간 평활함.</summary>
        internal void PrepareHandContactPushout(Animator animator)
        {
            HumanoidHandContactField field = BeginHandContactPushout(animator);
            if (field != null)
                FinishHandContactPushout(field, new Vector3[LastFrameIndex + 1], new Vector3[LastFrameIndex + 1], false);
        }

        private HumanoidHandContactField BeginHandContactPushout(Animator animator)
        {
            ClearHandContactPushout();
            bool canPrepare = UseHandContactPushout && State == HumanoidMotionPlaybackState.Ready && animator != null &&
                (_poseCorrectionDocument == null || _poseCorrectionDocument.FrameCount == 0);
            HumanoidHandContactField field = canPrepare ? HumanoidHandContactField.TryCreate(animator) : null;
            if (field == null)
                return null;
            _leftArm = ArmBones(animator, false);
            _rightArm = ArmBones(animator, true);
            return field;
        }

        // 공유 순회에서 기록하지 못했으면 손만 따로 순회한 뒤 궤적을 만들고 되감아 현재 프레임에도 적용함.
        private void FinishHandContactPushout(HumanoidHandContactField field, Vector3[] left, Vector3[] right, bool isRecorded)
        {
            float savedTime = CurrentTimeSeconds;
            _isPreparingHandPushout = true;
            try
            {
                for (int frame = 0; !isRecorded && frame < left.Length; frame++)
                    if (SeekFrame(frame)) RecordHandFrame(field, frame, left, right);
                _leftHandPushout = HumanoidHandPushoutTrack.Build(left);
                _rightHandPushout = HumanoidHandPushoutTrack.Build(right);
                _handContactField = _leftHandPushout != null || _rightHandPushout != null ? field : null;
            }
            finally
            {
                _isPreparingHandPushout = false;
                Seek(savedTime);
            }
        }

        private void RecordHandFrame(HumanoidHandContactField field, int frame, Vector3[] left, Vector3[] right)
        {
            left[frame] = MeasureHandPush(field, false);
            right[frame] = MeasureHandPush(field, true);
        }

        // 한 번 밀어 본 뒤 남은 깊이를 더 재서 깊은 관통도 표면까지 빼냄. 팔 자세는 다음 평가가 덮어씀.
        private Vector3 MeasureHandPush(HumanoidHandContactField field, bool isRight)
        {
            Vector3 push = field.MeasurePush(isRight, out _);
            Transform[] arm = isRight ? _rightArm : _leftArm;
            if (push != Vector3.zero && HumanoidArmPushoutSolver.TryApply(arm[0], arm[1], arm[2], push))
            {
                _armSupportPoseApplier.Apply();
                push += field.MeasurePush(isRight, out _);
            }
            return push.magnitude <= MaximumHandPushMeters ? push : Vector3.zero;
        }

        // 기록한 하체 설정을 준비 뒤 바꾸면 궤적이 맞지 않으므로 설정 변경 시 다시 준비해야 함(세션 경로는 준비 뒤 바꾸지 않음).
        private void ApplyHandContactPushout(float frame)
        {
            if (!CanUseHandPushout)
                return;
            bool movedLeft = _leftHandPushout != null &&
                HumanoidArmPushoutSolver.TryApply(_leftArm[0], _leftArm[1], _leftArm[2], _leftHandPushout.Sample(frame));
            bool movedRight = _rightHandPushout != null &&
                HumanoidArmPushoutSolver.TryApply(_rightArm[0], _rightArm[1], _rightArm[2], _rightHandPushout.Sample(frame));
            // 위팔 보조 본은 위팔 회전을 복사해 두므로 팔을 다시 풀었으면 따라 맞춰 소매 피부가 옛 회전에 남지 않게 함.
            if (movedLeft || movedRight)
                _armSupportPoseApplier.Apply();
        }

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
        }

        // 클립 단위로 준비한 보정을 모두 비움. 골반 보정은 자세를 되돌려야 하므로 기존 순서를 유지함.
        private void ClearPreparedClipCorrections()
        {
            ClearHandContactPushout();
            ClearPelvisLoweringEnvelope();
            ClearSupportCurves();
        }
    }
}
