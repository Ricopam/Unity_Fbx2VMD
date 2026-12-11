using System.IO;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    internal sealed partial class HumanoidMotionPlaybackController
    {
        private HumanoidFingerConform _leftFingerConform;
        private HumanoidFingerConform _rightFingerConform;
        private HumanoidFingerCurlTrack[] _leftFingerCurls;
        private HumanoidFingerCurlTrack[] _rightFingerCurls;
        private readonly float[] _fingerCurlRow = new float[HumanoidFingerConform.DigitCount];
        private const int MaximumPalmPushAttempts = 2;
        private const float NegligiblePalmPushMeters = 0.0001f;

        /// <summary>
        /// 몸에 닿은 손의 손가락 자세 보정(손바닥 추가 밀기 포함) 사용 여부.
        /// 손 밀어내기가 꺼져 있으면 함께 꺼짐. 끄면 다음 준비부터 기록·적용하지 않음.
        /// </summary>
        internal bool UseFingerContactConform { get; set; } = true;

        private static float[][] NewFingerCurlRecording(int frames)
        {
            var curls = new float[HumanoidFingerConform.DigitCount][];
            for (int finger = 0; finger < curls.Length; finger++) curls[finger] = new float[frames];
            return curls;
        }

        private static float[] NewThumbLimitRecording(int frames)
        {
            var limits = new float[frames];
            System.Array.Fill(limits, float.NegativeInfinity);
            return limits;
        }

        // 손 밀기 궤적을 만든 뒤 다시 순회해, 재생과 같은 손 위치에서 손바닥 추가 밀기와 손가락 굽힘을 잼.
        // 첫 순회의 평활 전 자세에서 재면 재생 때 손 위치가 달라 손가락이 표면에 남음(2026-12-11 실측).
        // ponytail: 손바닥 추가 밀기는 평활 전 값을 적용한 자세에서 손가락을 잼. 평활로 생기는 차이가 화면에 보이면 순회를 한 번 더 돎.
        private void RecordFingerPass(ContactRecording recording)
        {
            if (recording.LeftFingers == null && recording.RightFingers == null)
                return;
            int stride = HumanoidFingerCurlTrack.MeasureFrameStride;
            var leftPalm = new Vector3[LastFrameIndex + 1];
            var rightPalm = new Vector3[LastFrameIndex + 1];
            for (int frame = 0; frame <= LastFrameIndex; frame += stride)
            {
                if (!SeekFrame(frame))
                    continue;
                ApplyHandPushoutTracks(frame);
                // 손 밀기가 오측정으로 버린 프레임은 표면 기준을 믿을 수 없어 손바닥·손가락도 재지 않음.
                if (!recording.IsLeftRejected[frame])
                    RecordFingerFrame(recording.LeftFingers, _leftArm, _leftHandPushout, frame, leftPalm, recording.LeftCurls, recording.LeftThumbLimits);
                if (!recording.IsRightRejected[frame])
                    RecordFingerFrame(recording.RightFingers, _rightArm, _rightHandPushout, frame, rightPalm, recording.RightCurls, recording.RightThumbLimits);
            }
            _leftHandPushout = HumanoidHandPushoutTrack.Sum(_leftHandPushout, HumanoidHandPushoutTrack.Build(FillSkippedFrames(leftPalm, stride)), MaximumHandPushMeters);
            _rightHandPushout = HumanoidHandPushoutTrack.Sum(_rightHandPushout, HumanoidHandPushoutTrack.Build(FillSkippedFrames(rightPalm, stride)), MaximumHandPushMeters);
            _leftFingerCurls = BuildFingerCurlTracks(recording.LeftCurls, recording.LeftThumbLimits);
            _rightFingerCurls = BuildFingerCurlTracks(recording.RightCurls, recording.RightThumbLimits);
            _leftFingerConform = _leftFingerCurls != null ? recording.LeftFingers : null;
            _rightFingerConform = _rightFingerCurls != null ? recording.RightFingers : null;
        }

        private void RecordFingerFrame(
            HumanoidFingerConform fingers, Transform[] arm, HumanoidHandPushoutTrack handPushout, int frame, Vector3[] palmPushes, float[][] curls, float[] thumbLimits)
        {
            if (fingers == null)
                return;
            // 손바닥을 목표 거리까지 더 뺀 자세에서 재야 뿌리가 잠긴 손가락을 한계까지 펴려 들지 않음. 굽은 면에서는 한 번에 다 안 빠져 한 번 더 잼.
            Vector3 handPush = handPushout?.Sample(frame) ?? Vector3.zero;
            Vector3 palmPush = Vector3.zero;
            for (int attempt = 0; attempt < MaximumPalmPushAttempts; attempt++)
            {
                Vector3 step = LimitPalmPushStep(handPush, palmPush, fingers.MeasurePalmPush());
                if (step == Vector3.zero || !HumanoidArmPushoutSolver.TryApply(arm[0], arm[1], arm[2], step))
                    break;
                _armSupportPoseApplier.Apply();
                palmPush += step;
            }
            palmPushes[frame] = palmPush;
            thumbLimits[frame] = fingers.Measure(_fingerCurlRow);
            for (int finger = 0; finger < _fingerCurlRow.Length; finger++)
                curls[finger][frame] = _fingerCurlRow[finger];
        }

        // 손바닥 밀기 합(15mm)과 전체 손 밀기(80mm) 상한에 남은 만큼만 밀게 자름. 상한에 걸린 걸음을 통째로 버리면 뿌리가 잠긴 채 손가락을 재게 됨.
        internal static Vector3 LimitPalmPushStep(Vector3 handPush, Vector3 palmPush, Vector3 step)
        {
            Vector3 palmTotal = Vector3.ClampMagnitude(palmPush + step, HumanoidFingerConform.MaximumPalmPushMeters);
            Vector3 total = Vector3.ClampMagnitude(handPush + palmTotal, MaximumHandPushMeters);
            Vector3 limited = total - handPush - palmPush;
            return limited.magnitude > NegligiblePalmPushMeters ? limited : Vector3.zero;
        }

        // 건너뛴 프레임을 앞뒤 측정 프레임의 선형 보간으로 채움. 끝에 남는 프레임은 마지막 측정값.
        internal static Vector3[] FillSkippedFrames(Vector3[] measured, int stride)
        {
            int lastMeasured = (measured.Length - 1) / stride * stride;
            for (int frame = 0; frame < measured.Length; frame++)
            {
                int previous = frame / stride * stride;
                if (frame != previous)
                    measured[frame] = Vector3.Lerp(measured[previous], measured[Mathf.Min(previous + stride, lastMeasured)], (float)(frame - previous) / stride);
            }
            return measured;
        }

        private static HumanoidFingerCurlTrack[] BuildFingerCurlTracks(float[][] curls, float[] thumbLimits)
        {
            if (curls == null)
                return null;
            var tracks = new HumanoidFingerCurlTrack[curls.Length];
            bool hasTrack = false;
            for (int finger = 0; finger < curls.Length; finger++)
            {
                tracks[finger] = HumanoidFingerCurlTrack.Build(curls[finger], finger == HumanoidFingerConform.ThumbIndex ? thumbLimits : null);
                hasTrack |= tracks[finger] != null;
            }
            return hasTrack ? tracks : null;
        }

        // 손 밀기로 정해진 손 위치 위에서 손가락만 다시 굽힘.
        private void ApplyFingerContactConform(float frame)
        {
            if (!CanUseHandPushout)
                return;
            ApplyFingerCurls(_leftFingerConform, _leftFingerCurls, frame);
            ApplyFingerCurls(_rightFingerConform, _rightFingerCurls, frame);
        }

        private void ApplyFingerCurls(HumanoidFingerConform fingers, HumanoidFingerCurlTrack[] tracks, float frame)
        {
            if (fingers == null || tracks == null)
                return;
            for (int finger = 0; finger < tracks.Length; finger++)
                _fingerCurlRow[finger] = tracks[finger]?.Sample(frame) ?? 0f;
            fingers.Apply(_fingerCurlRow);
        }

        private void WriteFingerConformCacheIdentity(BinaryWriter writer)
        {
            // 손가락 궤적이 없으면 아무것도 쓰지 않아 스위치를 끈 준비의 식별자가 기능 추가 전과 같게 함.
            if (_leftFingerCurls == null && _rightFingerCurls == null)
                return;
            writer.Write(HumanoidFingerConform.CacheVersion);
            WriteFingerCurlTracks(writer, _leftFingerCurls);
            WriteFingerCurlTracks(writer, _rightFingerCurls);
        }

        private static void WriteFingerCurlTracks(BinaryWriter writer, HumanoidFingerCurlTrack[] tracks)
        {
            writer.Write(tracks != null);
            if (tracks == null)
                return;
            foreach (HumanoidFingerCurlTrack track in tracks)
            {
                writer.Write(track != null);
                track?.WriteCacheIdentity(writer);
            }
        }

        private void ClearFingerContactConform()
        {
            _leftFingerConform?.RestoreApplied();
            _rightFingerConform?.RestoreApplied();
            _leftFingerConform = _rightFingerConform = null;
            _leftFingerCurls = _rightFingerCurls = null;
        }
    }
}
