using System;
using FbxMotion.Profiling;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    internal enum HumanoidMotionPlaybackState
    {
        Empty,
        Ready,
        Playing,
        Paused
    }

    /// <summary>
    /// Humanoid 모션의 명시적 재생 상태와 시간을 관리함.
    /// </summary>
    internal sealed partial class HumanoidMotionPlaybackController : IDisposable
    {
        private readonly NativeHumanoidAnimationPlayer _player =
            new NativeHumanoidAnimationPlayer();
        private readonly HumanoidPoseFrameEditor _poseFrameEditor =
            new HumanoidPoseFrameEditor();
        private readonly HumanoidArmSupportPoseApplier _armSupportPoseApplier =
            new HumanoidArmSupportPoseApplier();
        private HumanoidPoseCorrectionDocument _poseCorrectionDocument;
        private readonly HumanoidPoseReferencePlayer _poseReferencePlayer =
            new HumanoidPoseReferencePlayer();
        private readonly HumanoidGroundResponse _groundResponse =
            new HumanoidGroundResponse();
        private readonly HumanoidShoeFlexWeights _shoeFlexWeights = new HumanoidShoeFlexWeights();
        private readonly HumanoidSourceClipCleanup _sourceClipCleanup = new HumanoidSourceClipCleanup();

        // 신발 혼합 띠 재배치 적용 여부. 준비 전에 설정하며 A/B 비교·롤백 시 해제함.
        internal bool UseShoeFlexWeights { get; set; } = true;
        // 원본 글리치(한 프레임 튐·멈춤) 정리 적용 여부. 준비 전에 설정하며 A/B 비교·롤백 시 해제함.
        internal bool UseSourceClipCleanup
        {
            get => _sourceClipCleanup.IsEnabled;
            set => _sourceClipCleanup.IsEnabled = value;
        }
        // 발을 원본 모션의 위치에 맞추는 발 IK 적용 여부. 준비 전에 설정하며 A/B 비교 시 해제함.
        internal bool UseFootIk { get; set; } = true;
        internal bool HasFootRotationReference => _leftFootRotation != null &&
            _rightFootRotation != null && _poseReferencePlayer.HasFootRotationReference;
        internal HumanoidFootGroundingStatus LastGroundingStatus { get; private set; } =
            HumanoidFootGroundingStatus.Disabled;

        internal HumanoidMotionPlaybackState State { get; private set; } =
            HumanoidMotionPlaybackState.Empty;

        internal float CurrentTimeSeconds { get; private set; }

        internal float ClipLengthSeconds { get; private set; }

        internal float ClipFrameRate { get; private set; }
        internal string ClipName { get; private set; } = string.Empty;

        // 선두 정지 구간 탐지처럼 준비된 클립 자체를 읽는 경로에서 사용함.
        internal AnimationClip PreparedClip { get; private set; }

        internal int CurrentFrameIndex =>
            HumanoidMotionFrameCalculator.CalculateFrameIndex(
                CurrentTimeSeconds,
                ClipLengthSeconds,
                ClipFrameRate);

        internal int LastFrameIndex =>
            HumanoidMotionFrameCalculator.CalculateLastFrameIndex(
                ClipLengthSeconds,
                ClipFrameRate);

        internal bool IsPrepared => State != HumanoidMotionPlaybackState.Empty;

        internal void Prepare(Animator targetAnimator, AnimationClip clip)
        {
            PrepareCore(targetAnimator, clip, null);
        }

        // 시연 녹화 전 하체 보정이 켜졌는지 확인하는 읽기 전용 상태.
        internal bool IsGroundResponseEnabled => _isGroundResponseEnabled;

        internal void SetGroundResponseEnabled(bool isEnabled)
        {
            _isGroundResponseEnabled = isEnabled;
            if (IsPrepared)
                EvaluateCurrentPoseWithCorrection();
        }

        internal void PrepareWithArmDirectionReference(
            Animator targetAnimator,
            AnimationClip clip,
            GameObject sourceModelAsset)
        {
            if (sourceModelAsset == null)
            {
                throw new ArgumentNullException(nameof(sourceModelAsset));
            }

            PrepareCore(
                targetAnimator,
                clip,
                prepared => InitializeEditorReferenceCorrections(prepared, sourceModelAsset));
        }

        private void PrepareCore(
            Animator targetAnimator,
            AnimationClip clip,
            Action<AnimationClip> initializeCanonicalPoseReference)
        {
            if (clip == null)
            {
                throw new ArgumentNullException(nameof(clip));
            }

            Dispose();
            // 이전 재생 그래프를 해제한 뒤 정리 클립으로 바꿔, 재생·발 계획·참조 모델 평가가 같은 클립을 씀.
            clip = _sourceClipCleanup.Resolve(clip);

            try
            {
                // 밑창 표본·스키닝 보정이 메시를 읽기 전에 신발 가중치 사본으로 교체함.
                if (UseShoeFlexWeights)
                    _shoeFlexWeights.Apply(targetAnimator);
                InitializePlayback(targetAnimator, clip, initializeCanonicalPoseReference == null
                    ? null : () => initializeCanonicalPoseReference(clip));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        // 재생 그래프를 만들고 원본 첫 프레임을 평가해 재생 준비 상태로 둠.
        private void InitializePlayback(
            Animator targetAnimator, AnimationClip clip,
            Action initializeCanonicalPoseReference)
        {
            if (initializeCanonicalPoseReference != null)
                InitializeFootRotationBindings(targetAnimator);
            _armSupportPoseApplier.Initialize(targetAnimator, clip);
            _player.UseFootIk = UseFootIk;
            _player.Initialize(targetAnimator, clip, _sourceClipCleanup.AssetOf(clip));
            _groundResponse.Initialize(targetAnimator);
            ClipLengthSeconds = Mathf.Max(0f, clip.length);
            ClipFrameRate = HumanoidMotionFrameCalculator.NormalizeFrameRate(
                clip.frameRate);
            ClipName = clip.name;
            PreparedClip = clip;
            CurrentTimeSeconds = 0f;
            // 리타깃 비율 차이로 바닥 아래로 내려간 만큼 몸 높이를 클립 단위로 맞춤.
            _player.ApplyVerticalOffset(HumanoidPlaybackFloorOffset.Resolve(targetAnimator, _player.EvaluateAt,
                ClipLengthSeconds, ClipFrameRate, _groundResponse));
            _player.EvaluateAt(CurrentTimeSeconds);
            _poseFrameEditor.Initialize(targetAnimator);
            initializeCanonicalPoseReference?.Invoke();
            if (!EvaluateCurrentPoseWithCorrection())
            {
                throw new InvalidOperationException("Humanoid 첫 프레임 보정을 적용하지 못했습니다.");
            }
            State = HumanoidMotionPlaybackState.Ready;
        }

        internal bool Play()
        {
            if (!IsPrepared || State == HumanoidMotionPlaybackState.Playing)
            {
                return false;
            }

            if (CurrentTimeSeconds >= ClipLengthSeconds)
            {
                CurrentTimeSeconds = 0f;
            }

            EvaluateCurrentPoseWithCorrection();
            State = HumanoidMotionPlaybackState.Playing;
            return true;
        }

        internal bool Pause()
        {
            if (State != HumanoidMotionPlaybackState.Playing)
            {
                return false;
            }

            State = HumanoidMotionPlaybackState.Paused;
            return true;
        }

        internal bool Stop()
        {
            if (!IsPrepared)
            {
                return false;
            }

            CurrentTimeSeconds = 0f;
            EvaluateCurrentPoseWithCorrection();
            State = HumanoidMotionPlaybackState.Ready;
            return true;
        }

        internal bool Seek(float timeSeconds)
        {
            if (!IsPrepared)
            {
                return false;
            }

            ValidateTime(timeSeconds, nameof(timeSeconds));
            CurrentTimeSeconds = Mathf.Clamp(timeSeconds, 0f, ClipLengthSeconds);
            EvaluateCurrentPoseWithCorrection();
            return true;
        }

        internal bool SeekFrame(int frameIndex)
        {
            if (!IsPrepared)
            {
                return false;
            }

            return Seek(HumanoidMotionFrameCalculator.CalculateTimeSeconds(
                frameIndex,
                ClipLengthSeconds,
                ClipFrameRate));
        }

        internal bool TryCaptureCurrentPose(out HumanPose pose)
        {
            pose = default;
            return IsPrepared && _poseFrameEditor.TryCapture(out pose);
        }

        internal bool TryCapturePoseBeforeFootStabilization(Action capture)
        {
            if (!IsPrepared || capture == null) return false;
            try
            {
                if (!EvaluateCurrentPoseWithCorrection(applyFootStabilization: false)) return false;
                capture();
                return true;
            }
            finally
            {
                if (!EvaluateCurrentPoseWithCorrection())
                    throw new InvalidOperationException("계측 후 접지 자세를 복원하지 못했습니다.");
            }
        }

        internal bool TryPreviewPoseCorrection(
            HumanoidPoseCorrectionDocument document)
        {
            if (!IsPrepared || document == null)
            {
                return false;
            }

            _poseCorrectionDocument = document;
            return EvaluateCurrentPoseWithCorrection();
        }

        internal bool RestoreCurrentPose()
        {
            if (!IsPrepared)
            {
                return false;
            }

            RestoreClipFootPlanPose();
            RestoreFootRotationBindings();
            _player.EvaluateAt(CurrentTimeSeconds);
            if (!TryCaptureFootBendNormals(
                    out Vector3 leftBendNormal,
                    out Vector3 rightBendNormal))
            {
                return false;
            }

            bool isApplied = TryApplyArmDirectionCorrection();
            ApplyFootRotationReference(CurrentTimeSeconds);
            _armSupportPoseApplier.Apply();
            return isApplied && TryApplyFootContactStabilization(
                leftBendNormal,
                rightBendNormal);
        }

        internal void Tick(float deltaTimeSeconds)
        {
            using var perfScope = PerfScope.Measure("HumanoidMotionPlaybackController.Tick");
            ValidateTime(deltaTimeSeconds, nameof(deltaTimeSeconds));
            if (State != HumanoidMotionPlaybackState.Playing)
            {
                return;
            }

            CurrentTimeSeconds = Mathf.Min(
                CurrentTimeSeconds + deltaTimeSeconds,
                ClipLengthSeconds);
            EvaluateCurrentPoseWithCorrection();

            if (CurrentTimeSeconds >= ClipLengthSeconds)
            {
                State = HumanoidMotionPlaybackState.Ready;
            }
        }

        public void Dispose()
        {
            ClearPreparedClipCorrections();
            _isGroundResponseEnabled = false;
            LastGroundingStatus = HumanoidFootGroundingStatus.Disabled;
            RestoreFootRotationBindings();
            _leftFootRotation = _rightFootRotation = null;
            _sourceToTargetRotation = Quaternion.identity;
            _groundResponse.Clear();
            _poseReferencePlayer.Dispose();
            _poseFrameEditor.Dispose();
            _player.Dispose();
            _armSupportPoseApplier.Dispose();
            _shoeFlexWeights.Restore();
            _sourceClipCleanup.Release();
            CurrentTimeSeconds = 0f;
            ClipLengthSeconds = 0f;
            ClipFrameRate = 0f;
            ClipName = string.Empty;
            PreparedClip = null;
            _poseCorrectionDocument = null;
            State = HumanoidMotionPlaybackState.Empty; }
    }
}
