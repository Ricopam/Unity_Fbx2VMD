using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    internal sealed partial class HumanoidMotionPlaybackController
    {
        // 골반 낮춤의 초당 변화 상한(사람 크기 대비). 60fps에서 프레임당 12mm × humanScale.
        // 2026-11-26 YYB·satisfaction_2(60fps) 실측에서 30mm 초과 급변 21→7건, 신규 급변 0건인 값.
        internal const float MaximumPelvisLoweringChangePerSecondPerHumanScale = 0.72f;
        // 이보다 작은 추가 낮춤(m)은 적용하지 않아 접지 결과를 그대로 둠.
        private const float MinimumPelvisLoweringMeters = 0.0001f;
        private float[] _pelvisLoweringEnvelope = Array.Empty<float>();
        private HumanoidSupportCurvePose _pelvisEnvelopePose;

        // 포락선은 기록한 설정 조합에서만 유효하므로 지지 커브와 같은 조건(전체 하체 보정 켬, 프레임 편집 없음)에서만 기록·적용함.
        private bool CanUsePelvisLoweringEnvelope => _pelvisEnvelopePose != null && CanUseSupportCurves;

        /// <summary>
        /// 클립 전 프레임을 순서대로 평가해 접지가 요구한 골반 낮춤을 기록하고 기울기 제한 포락선을 만듦.
        /// 포락선을 비운 상태에서 기록하므로 기록값은 포락선 적용 전 결과임. 더 내릴 프레임이 없으면 포락선을 두지 않음.
        /// </summary>
        internal void PreparePelvisLoweringEnvelope(Animator animator)
        {
            ClearPelvisLoweringEnvelope();
            bool canPrepare = State == HumanoidMotionPlaybackState.Ready && animator != null &&
                CanUseSupportCurves && _footGrounding != null && _footGrounding.IsPrepared;
            if (!canPrepare)
                return;

            float savedTime = CurrentTimeSeconds;
            try
            {
                float[] offsets = RecordPelvisOffsets();
                float maximumChangePerFrame = MaximumPelvisLoweringChangePerSecondPerHumanScale *
                    animator.humanScale / ClipFrameRate;
                float[] envelope = HumanoidPelvisLoweringEnvelope.Build(offsets, maximumChangePerFrame);
                if (HasExtraLowering(offsets, envelope))
                {
                    _pelvisLoweringEnvelope = envelope;
                    _pelvisEnvelopePose = new HumanoidSupportCurvePose(animator);
                }
            }
            finally
            {
                Seek(savedTime);
            }
        }

        // 접지가 적용되지 않은 프레임은 낮춤 없음(0)으로 기록해 이웃 프레임을 끌어내리지 않게 함.
        // 손·소매 밀어내기 공유 준비 중이면 같은 자세에서 손·소매도 잼(골반 값을 먼저 읽은 뒤 팔을 움직임).
        private float[] RecordPelvisOffsets()
        {
            var offsets = new float[LastFrameIndex + 1];
            for (int frame = 0; frame < offsets.Length; frame++)
            {
                bool isEvaluated = SeekFrame(frame);
                bool isGrounded = isEvaluated && LastGroundingStatus == HumanoidFootGroundingStatus.Applied;
                offsets[frame] = isGrounded ? LastGroundingGate.pelvis_offset_m : 0f;
                if (isEvaluated) _recordContactFrame?.Invoke(frame);
            }
            return offsets;
        }

        private static bool HasExtraLowering(float[] offsets, float[] envelope)
        {
            for (int i = 0; i < envelope.Length; i++)
                if (envelope[i] - offsets[i] <= -MinimumPelvisLoweringMeters)
                    return true;
            return false;
        }

        // 접지 결과보다 포락선이 더 낮으면 그 차이만큼 골반을 내리고 발목 위치·발 회전은 그대로 둠.
        // 발 표면 접촉이 바뀌거나 다리를 다시 풀지 못하면 이 프레임은 접지 결과를 유지함.
        private void ApplyPelvisLoweringEnvelope(float frame)
        {
            if (!CanUsePelvisLoweringEnvelope || LastGroundingStatus != HumanoidFootGroundingStatus.Applied)
                return;
            float extra = HumanoidPelvisLoweringEnvelope.Sample(_pelvisLoweringEnvelope, frame) -
                LastGroundingGate.pelvis_offset_m;
            if (extra > -MinimumPelvisLoweringMeters)
                return;
            if (TryShiftPelvisPreservingSupport(_pelvisEnvelopePose, Vector3.up * extra))
                LastGroundingGate.pelvis_offset_m += extra;
        }

        // 포락선이 바뀌면 같은 클립이라도 재생 자세가 달라지므로 자세 캐시 키에 포함함.
        private string GetPelvisLoweringEnvelopeCacheIdentity()
        {
            if (!CanUsePelvisLoweringEnvelope)
                return string.Empty;
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(_pelvisLoweringEnvelope.Length);
            foreach (float value in _pelvisLoweringEnvelope)
                writer.Write(value);
            writer.Flush();
            stream.Position = 0;
            using var hash = SHA256.Create();
            return "\npelvis-envelope:" + BitConverter.ToString(hash.ComputeHash(stream));
        }

        // 포락선은 지지 커브 뒤에 적용되므로 되돌릴 때는 포락선부터 되돌림.
        private void RestorePelvisCorrectionPoses()
        {
            RestoreClipFootPlanPose();
            _pelvisEnvelopePose?.Restore();
            _supportCurvePose?.Restore();
        }

        private void ClearPelvisLoweringEnvelope()
        {
            _pelvisEnvelopePose?.Restore();
            _pelvisEnvelopePose = null;
            _pelvisLoweringEnvelope = Array.Empty<float>();
        }
    }
}
