using System.IO;
using UnityEngine;

namespace FbxMotion.FBXImporter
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
        // 막은 프레임 주변의 궤적이 바뀌면 다른 프레임이 새로 깊어질 수 있어 몇 번 되풀이함.
        private const int MaximumThumbVerifyPasses = 3;
        private const float NegligibleThumbCurlDegrees = 0.1f;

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
            FillSkippedFrames(leftPalm, stride);
            FillSkippedFrames(rightPalm, stride);
            // 손 밀기와 같은 접촉 유지 구간에서 손바닥 추가 밀기도 고르게 해, 가만히 짚은 손이 프레임마다 들썩이지 않게 함.
            recording.LeftHold?.SmoothHeld(leftPalm);
            recording.RightHold?.SmoothHeld(rightPalm);
            _leftHandPushout = HumanoidHandPushoutTrack.Sum(_leftHandPushout, HumanoidHandPushoutTrack.Build(leftPalm), MaximumHandPushMeters);
            _rightHandPushout = HumanoidHandPushoutTrack.Sum(_rightHandPushout, HumanoidHandPushoutTrack.Build(rightPalm), MaximumHandPushMeters);
            _leftFingerCurls = BuildFingerCurlTracks(recording.LeftCurls, recording.LeftThumbLimits, FingerHold(recording, false));
            _rightFingerCurls = BuildFingerCurlTracks(recording.RightCurls, recording.RightThumbLimits, FingerHold(recording, true));
            VerifyThumbTracks(recording, stride);
            _leftFingerConform = _leftFingerCurls != null ? recording.LeftFingers : null;
            _rightFingerConform = _rightFingerCurls != null ? recording.RightFingers : null;
        }

        // 손가락 한 개의 굽힘 각을 접촉 유지 구간마다 값 하나로 고정함. 구간 정보와 버린 프레임 표시를 함께 들고 다님.
        private readonly struct FingerCurlHold
        {
            internal FingerCurlHold(HumanoidHandContactHold hold, bool[] isRejected)
            {
                _hold = hold;
                _isRejected = isRejected;
            }

            private readonly HumanoidHandContactHold _hold;
            private readonly bool[] _isRejected;

            internal float[] Apply(float[] curls, float[] extendLimits) => _hold == null
                ? curls
                : _hold.HoldCurls(curls, _isRejected, HumanoidFingerCurlTrack.MeasureFrameStride, extendLimits);
        }

        private static FingerCurlHold FingerHold(ContactRecording recording, bool isRight) => isRight
            ? new FingerCurlHold(recording.RightHold, recording.IsRightRejected)
            : new FingerCurlHold(recording.LeftHold, recording.IsLeftRejected);

        // 평활된 엄지 궤적을 재생과 같은 손 위치에 적용해 보고, 펴지 않았을 때보다 깊어지는 프레임은 펴기를 막은 뒤 궤적을 다시 만듦.
        // 모델·모션마다 깊이가 각도에 따라 들쭉날쭉한 자세가 달라, 탐색 규칙이 아니라 만든 결과로 확인함.
        private void VerifyThumbTracks(ContactRecording recording, int stride)
        {
            for (int pass = 0; pass < MaximumThumbVerifyPasses; pass++)
            {
                bool hasBlocked = false;
                for (int frame = 0; frame <= LastFrameIndex; frame += stride)
                {
                    float left = recording.IsLeftRejected[frame] ? 0f : ThumbCurlAt(_leftFingerCurls, frame);
                    float right = recording.IsRightRejected[frame] ? 0f : ThumbCurlAt(_rightFingerCurls, frame);
                    bool hasThumbCurl = left < -NegligibleThumbCurlDegrees || right < -NegligibleThumbCurlDegrees;
                    if (!hasThumbCurl || !SeekFrame(frame))
                        continue;
                    ApplyHandPushoutTracks(frame);
                    hasBlocked |= BlockDeepeningThumb(recording.LeftFingers, left, recording.LeftThumbLimits, frame);
                    hasBlocked |= BlockDeepeningThumb(recording.RightFingers, right, recording.RightThumbLimits, frame);
                }
                if (!hasBlocked)
                    return;
                RebuildThumbTrack(_leftFingerCurls, recording.LeftCurls, recording.LeftThumbLimits, FingerHold(recording, false));
                RebuildThumbTrack(_rightFingerCurls, recording.RightCurls, recording.RightThumbLimits, FingerHold(recording, true));
            }
            // 마지막에 다시 만든 궤적은 확인하지 못했으므로 남겨 둠.
            Debug.LogWarning($"[FingerConform] 엄지 궤적 검증이 {MaximumThumbVerifyPasses}회 안에 끝나지 않아 마지막 궤적은 확인하지 못했습니다.");
        }

        private static float ThumbCurlAt(HumanoidFingerCurlTrack[] tracks, int frame) =>
            tracks?[HumanoidFingerConform.ThumbIndex]?.Sample(frame) ?? 0f;

        // 이미 막은 프레임은 다시 막아도 달라지지 않으므로 바뀐 것으로 세지 않음.
        private static bool BlockDeepeningThumb(HumanoidFingerConform fingers, float curl, float[] thumbLimits, int frame)
        {
            bool isBlockable = fingers != null && curl < -NegligibleThumbCurlDegrees && thumbLimits[frame] < 0f;
            if (!isBlockable || !fingers.DoesThumbCurlDeepen(curl))
                return false;
            thumbLimits[frame] = 0f;
            return true;
        }

        // 막힌 프레임이 생기면 그 구간의 엄지 고정값도 새 한계로 다시 정해져, 구간 중간에 엄지가 켜졌다 꺼지지 않음.
        private static void RebuildThumbTrack(HumanoidFingerCurlTrack[] tracks, float[][] curls, float[] thumbLimits, FingerCurlHold hold)
        {
            if (tracks != null)
                tracks[HumanoidFingerConform.ThumbIndex] = HumanoidFingerCurlTrack.Build(hold.Apply(curls[HumanoidFingerConform.ThumbIndex], thumbLimits), thumbLimits);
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
                if (step == Vector3.zero || !TryPushArm(arm, step))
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

        private static HumanoidFingerCurlTrack[] BuildFingerCurlTracks(float[][] curls, float[] thumbLimits, FingerCurlHold hold)
        {
            if (curls == null)
                return null;
            var tracks = new HumanoidFingerCurlTrack[curls.Length];
            bool hasTrack = false;
            for (int finger = 0; finger < curls.Length; finger++)
            {
                float[] limits = finger == HumanoidFingerConform.ThumbIndex ? thumbLimits : null;
                tracks[finger] = HumanoidFingerCurlTrack.Build(hold.Apply(curls[finger], limits), limits);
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
