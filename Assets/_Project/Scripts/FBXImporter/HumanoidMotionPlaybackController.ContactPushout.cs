using System;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    internal sealed partial class HumanoidMotionPlaybackController
    {
        /// <summary>
        /// 손·소매 날개 밀어내기를 준비함. 하체 보정까지 끝난 자세를 전 프레임 순회하며 잼.
        /// </summary>
        internal void PrepareContactPushout(Animator animator)
        {
            ContactRecording recording = BeginContactPushout(animator);
            if (recording != null)
                FinishContactPushout(recording);
        }

        // 한 순회에서 함께 기록하는 손·소매 측정값.
        private sealed class ContactRecording
        {
            internal HumanoidHandContactField Hands;
            internal Vector3[] Left;
            internal Vector3[] Right;
            internal bool[] IsLeftRejected;
            internal bool[] IsRightRejected;
            internal HumanoidHandContactHold LeftHold;
            internal HumanoidHandContactHold RightHold;
            internal HumanoidFingerConform LeftFingers;
            internal HumanoidFingerConform RightFingers;
            internal float[][] LeftCurls;
            internal float[][] RightCurls;
            // 프레임별 엄지 펴기 한계(도). 재지 않은 프레임은 제한 없음(음의 무한대).
            internal float[] LeftThumbLimits;
            internal float[] RightThumbLimits;
            internal HumanoidSleeveFlapField Sleeves;
            internal Vector3[][] Flaps;
            internal Vector3[] FlapRow;
            internal float[][] FlapCeilings;
            internal float[] FlapCeilingRow;
        }

        private ContactRecording BeginContactPushout(Animator animator)
        {
            ClearHandContactPushout();
            ClearSleeveFlapPushout();
            bool canPrepare = (UseHandContactPushout || UseSleeveFlapPushout) &&
                State == HumanoidMotionPlaybackState.Ready && animator != null &&
                (_poseCorrectionDocument == null || _poseCorrectionDocument.FrameCount == 0);
            HumanoidContactVertices vertices = canPrepare ? HumanoidContactVertices.Collect(animator) : null;
            HumanoidHandContactField hands = UseHandContactPushout && vertices != null ? HumanoidHandContactField.TryCreate(vertices) : null;
            HumanoidSleeveFlapField sleeves = UseSleeveFlapPushout ? HumanoidSleeveFlapField.TryCreate(animator, vertices) : null;
            if (hands == null && sleeves == null)
                return null;
            int frames = LastFrameIndex + 1;
            var recording = new ContactRecording { Hands = hands, Sleeves = sleeves };
            if (hands != null)
            {
                ResolveArms(animator);
                recording.Left = new Vector3[frames];
                recording.Right = new Vector3[frames];
                recording.IsLeftRejected = new bool[frames];
                recording.IsRightRejected = new bool[frames];
                recording.LeftHold = HumanoidHandContactHold.TryCreate(animator, frames, ClipFrameRate);
                recording.RightHold = HumanoidHandContactHold.TryCreate(animator, frames, ClipFrameRate);
                if (UseFingerContactConform)
                {
                    recording.LeftFingers = HumanoidFingerConform.TryCreate(animator, false, hands);
                    recording.RightFingers = HumanoidFingerConform.TryCreate(animator, true, hands);
                    recording.LeftCurls = recording.LeftFingers != null ? NewFingerCurlRecording(frames) : null;
                    recording.RightCurls = recording.RightFingers != null ? NewFingerCurlRecording(frames) : null;
                    recording.LeftThumbLimits = NewThumbLimitRecording(frames);
                    recording.RightThumbLimits = NewThumbLimitRecording(frames);
                }
            }
            if (sleeves != null)
            {
                recording.Flaps = new Vector3[HumanoidSleeveFlapField.SideCount][];
                for (int i = 0; i < recording.Flaps.Length; i++) recording.Flaps[i] = new Vector3[frames];
                recording.FlapRow = new Vector3[HumanoidSleeveFlapField.SideCount];
                recording.FlapCeilings = new float[HumanoidSleeveFlapField.SideCount][];
                // 평가에 실패해 기록하지 못한 프레임이 0 천장으로 이웃 밀어내기를 누르지 않게 무제한으로 시작함.
                for (int i = 0; i < recording.FlapCeilings.Length; i++)
                {
                    recording.FlapCeilings[i] = new float[frames];
                    Array.Fill(recording.FlapCeilings[i], float.PositiveInfinity);
                }
                recording.FlapCeilingRow = new float[HumanoidSleeveFlapField.SideCount];
            }
            return recording;
        }

        // 전 프레임을 순회해 잰 뒤 궤적을 만들고 되감아 현재 프레임에도 적용함.
        private void FinishContactPushout(ContactRecording recording)
        {
            float savedTime = CurrentTimeSeconds;
            _isPreparingHandPushout = true;
            try
            {
                for (int frame = 0; frame <= LastFrameIndex; frame++)
                    if (SeekFrame(frame)) RecordContactFrame(recording, frame);
                if (recording.Hands != null)
                {
                    recording.LeftHold?.Stabilize(recording.Left, recording.IsLeftRejected);
                    recording.RightHold?.Stabilize(recording.Right, recording.IsRightRejected);
                    _leftHandPushout = HumanoidHandPushoutTrack.Build(recording.Left);
                    _rightHandPushout = HumanoidHandPushoutTrack.Build(recording.Right);
                    RecordFingerPass(recording);
                    bool hasHandCorrection = _leftHandPushout != null || _rightHandPushout != null ||
                        _leftFingerCurls != null || _rightFingerCurls != null;
                    _handContactField = hasHandCorrection ? recording.Hands : null;
                }
                if (recording.Sleeves != null)
                    FinishSleeveFlapPushout(recording.Sleeves, recording.Flaps, recording.FlapCeilings);
            }
            finally
            {
                _isPreparingHandPushout = false;
                Seek(savedTime);
            }
        }

        // 손을 먼저 재고(팔이 밀린 자세로 남음) 그 자세에서 소매 날개를 잼. 재생 때도 손 밀기 뒤에 날개를 돌림.
        // ponytail: 날개는 평활 전 손 밀기 자세에서 잼(손바닥 추가 밀기 최대 15mm도 반영 전). 평활된 손 위치와 차이로 남는 관통이 보이면 손 궤적을 먼저 만들고 날개만 다시 순회.
        private void RecordContactFrame(ContactRecording recording, int frame)
        {
            if (recording.Hands != null)
            {
                RecordHandFrame(recording, frame);
            }
            if (recording.Sleeves == null || frame % HumanoidSleeveFlapField.MeasureFrameStride != 0) return;
            recording.Sleeves.Measure(recording.FlapRow, recording.FlapCeilingRow);
            for (int i = 0; i < recording.FlapRow.Length; i++)
            {
                recording.Flaps[i][frame] = recording.FlapRow[i];
                recording.FlapCeilings[i][frame] = recording.FlapCeilingRow[i];
            }
        }
    }
}
