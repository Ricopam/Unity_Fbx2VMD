using System;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    internal sealed partial class HumanoidMotionPlaybackController
    {
        // 골반 포락선 기록 순회가 프레임마다 부르는 손·소매 측정. 공유 준비 중에만 설정됨.
        private Action<int> _recordContactFrame;

        /// <summary>
        /// 골반 낮춤 포락선과 손·소매 날개 밀어내기를 준비함. 포락선 기록 순회에서 손·소매도 함께 재서 전 프레임 순회를 한 번 줄임.
        /// 포락선의 골반 이동은 상체를 통째로 옮겨 손·몸통 상대 위치를 바꾸지 않으므로 포락선 적용 전 자세에서 재도 같음.
        /// 포락선을 준비하지 않는 설정이면 손·소매만 따로 순회함.
        /// </summary>
        internal void PreparePelvisEnvelopeAndHandPushout(Animator animator)
        {
            ContactRecording recording = BeginContactPushout(animator);
            if (recording == null)
            {
                PreparePelvisLoweringEnvelope(animator);
                return;
            }
            _recordContactFrame = frame => RecordContactFrame(recording, frame);
            try
            {
                PreparePelvisLoweringEnvelope(animator);
            }
            finally
            {
                _recordContactFrame = null;
            }
            FinishContactPushout(recording);
        }

        // 한 순회에서 함께 기록하는 손·소매 측정값.
        private sealed class ContactRecording
        {
            internal HumanoidHandContactField Hands;
            internal Vector3[] Left;
            internal Vector3[] Right;
            internal HumanoidSleeveFlapField Sleeves;
            internal Vector3[][] Flaps;
            internal Vector3[] FlapRow;
            internal float[][] FlapCeilings;
            internal float[] FlapCeilingRow;
            internal bool IsRecorded;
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
                _leftArm = ArmBones(animator, false);
                _rightArm = ArmBones(animator, true);
                recording.Left = new Vector3[frames];
                recording.Right = new Vector3[frames];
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

        // 공유 순회에서 기록하지 못했으면 따로 순회한 뒤 궤적을 만들고 되감아 현재 프레임에도 적용함.
        private void FinishContactPushout(ContactRecording recording)
        {
            float savedTime = CurrentTimeSeconds;
            _isPreparingHandPushout = true;
            try
            {
                // 기록 여부는 순회 전에 한 번만 판단함. 순회 중 첫 기록이 조건을 바꿔 한 프레임만 재고 멈추면 안 됨.
                bool needsOwnPass = !recording.IsRecorded;
                for (int frame = 0; needsOwnPass && frame <= LastFrameIndex; frame++)
                    if (SeekFrame(frame)) RecordContactFrame(recording, frame);
                if (recording.Hands != null)
                {
                    _leftHandPushout = HumanoidHandPushoutTrack.Build(recording.Left);
                    _rightHandPushout = HumanoidHandPushoutTrack.Build(recording.Right);
                    _handContactField = _leftHandPushout != null || _rightHandPushout != null ? recording.Hands : null;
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
        // ponytail: 날개는 평활 전 손 밀기 자세에서 잼. 평활된 손 위치와 차이로 남는 관통이 보이면 손 궤적을 먼저 만들고 날개만 다시 순회.
        private void RecordContactFrame(ContactRecording recording, int frame)
        {
            recording.IsRecorded = true;
            if (recording.Hands != null) RecordHandFrame(recording.Hands, frame, recording.Left, recording.Right);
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
