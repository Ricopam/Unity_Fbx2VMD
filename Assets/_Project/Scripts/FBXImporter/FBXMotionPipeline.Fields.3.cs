using UnityEngine;
using UnityEngine.Serialization;
using System;
using System.IO;
using System.Linq;
using FbxMotion.FileSystem;

namespace FbxMotion.FBXImporter
{
    public partial class FBXMotionPipeline
    {
        [Header("Thumb Digital Orthopedics (Offset)")]
        [Tooltip("양손 공통 엄지 회전 Offset입니다. YYB 엄지 기준축이 수동 기준과 다를 때 최종 렌더 포즈의 엄지 첫 관절 기준축을 보정합니다.")]
        [FormerlySerializedAs("ThumbRotationOffset")]
        [SerializeField] private Vector3 _ThumbRotationOffset= new Vector3(-10f, -30f, 0f);
        public Vector3 ThumbRotationOffset { get => _ThumbRotationOffset; private set => _ThumbRotationOffset = value; }

        [Tooltip("오른손 엄지에는 공통 Offset의 Y/Z축을 반전해 좌우 mirror 축 차이를 보정합니다.")]
        [FormerlySerializedAs("mirrorRightThumbRotationOffset")]
        [SerializeField] private bool _mirrorRightThumbRotationOffset= true;
        public bool mirrorRightThumbRotationOffset { get => _mirrorRightThumbRotationOffset; private set => _mirrorRightThumbRotationOffset = value; }

        [Tooltip("왼손 엄지에 공통 Offset 이후 추가로 더하는 회전 Offset입니다.")]
        [FormerlySerializedAs("LeftThumbRotationOffset")]
        [SerializeField] private Vector3 _LeftThumbRotationOffset= Vector3.zero;
        public Vector3 LeftThumbRotationOffset { get => _LeftThumbRotationOffset; private set => _LeftThumbRotationOffset = value; }

        [Tooltip("오른손 엄지에 공통 Offset 이후 추가로 더하는 회전 Offset입니다.")]
        [FormerlySerializedAs("RightThumbRotationOffset")]
        [SerializeField] private Vector3 _RightThumbRotationOffset= Vector3.zero;
        public Vector3 RightThumbRotationOffset { get => _RightThumbRotationOffset; private set => _RightThumbRotationOffset = value; }

        #region Private 필드
        internal IFileBrowserService _fileBrowserService;
        private AssimpFBXImporter _fbxImporter;
        private FBXImportController _importController;
        private FBXConversionCoordinator _conversionCoordinator;
        private HumanoidMotionPlaybackController _humanoidMotionPlaybackController;
        private HumanoidMotionRecordingController _humanoidMotionRecordingController;
        private NativeSkinningCorrectionPlaybackDriver
            _nativeSkinningCorrectionPlaybackDriver;
        private NativeSkinningPendingPlaybackRequest
            _pendingNativeSkinningPlaybackRequest;
        private string _nativeSkinningCorrectionSetupError = string.Empty;
        public bool IsNativeSkinningCorrectionEnabled { get; private set; } = true;
        public string LastNativeSkinningCorrectionFailure { get; private set; } = string.Empty;
        private HumanoidPoseCorrectionDocument _poseCorrectionDocument;
        private string _preparedMotionName = string.Empty;
        private float _lastRecordingProgressUpdateTime = -999f;
        private float _recordingProgressHoldUntilUnscaledTime;
        private FBXSessionState _sessionState = FBXSessionState.Idle;
        internal bool _isProcessing;
        private GameObject _activeGhostContainer;
        private TargetIdlePoseGuard _idlePoseGuard;
        #endregion

        public bool IsProcessing => _isProcessing;

        public float EffectiveThumbProximalMaxLocalAngle
        {
            get { return Mathf.Min(ThumbProximalMaxLocalAngle, THUMB_PROXIMAL_SAFE_MAX_LOCAL_ANGLE); }
        }

        public bool ShouldSaveToImportFolder => _shouldSaveToImportFolder;
        internal FBXImportController ImportController => _importController;
        internal FBXConversionCoordinator ConversionCoordinator => _conversionCoordinator;
        internal FBXSessionState SessionState => _sessionState;
        internal string LastSessionMessage { get; private set; } = string.Empty;
        // 설정창 상태 게시용: 마지막 세션 진행률(0~1)과 안내 문구.
        public float SessionProgress { get; private set; }
        public string SessionStatusMessage => LastSessionMessage;
        public float ImportedMotionRecordingProgress =>
            _humanoidMotionRecordingController?.NormalizedRecordingProgress ?? 0f;
        // 마지막으로 평가된 프레임의 하체 접지 상태 이름(Applied·NoGround·PreparationFailed·Disabled·Unavailable).
        public string ImportedMotionFootGroundingStatus =>
            (_humanoidMotionPlaybackController?.LastGroundingStatus ??
                HumanoidFootGroundingStatus.Unavailable).ToString();
        public string ImportedMotionRecordingOutputPath =>
            _humanoidMotionRecordingController?.OutputFilePath ?? string.Empty;
        public bool HasPreparedImportedMotion =>
            _humanoidMotionPlaybackController?.IsPrepared ?? false;
        public bool IsImportedMotionPlaying =>
            _humanoidMotionPlaybackController?.State ==
            HumanoidMotionPlaybackState.Playing;
        public bool IsImportedMotionRecording =>
            _humanoidMotionRecordingController?.IsRecording ?? false;
        // smoke/e2e 증거 수집이 해석된 구간과 캡처 수를 읽을 때 사용함.
        internal HumanoidMotionRecordingController MotionRecordingController =>
            _humanoidMotionRecordingController;

        public bool IsPreparingImportedMotionCorrection =>
            _nativeSkinningCorrectionPlaybackDriver?.IsPreparing ?? false;
        public float ImportedMotionCorrectionPreparationProgress =>
            _nativeSkinningCorrectionPlaybackDriver?.Progress ?? 1f;
        public int ImportedMotionCorrectionProcessedFrameCount =>
            _nativeSkinningCorrectionPlaybackDriver?.ProcessedFrameCount ?? 0;
        public int ImportedMotionCorrectionTotalFrameCount =>
            _nativeSkinningCorrectionPlaybackDriver?.TotalFrameCount ?? 0;
        public int ImportedMotionCurrentFrameIndex =>
            _humanoidMotionPlaybackController?.CurrentFrameIndex ?? 0;
        public int ImportedMotionLastFrameIndex =>
            _humanoidMotionPlaybackController?.LastFrameIndex ?? 0;
        public float ImportedMotionCurrentTimeSeconds =>
            _humanoidMotionPlaybackController?.CurrentTimeSeconds ?? 0f;
        public float ImportedMotionClipLengthSeconds =>
            _humanoidMotionPlaybackController?.ClipLengthSeconds ?? 0f;
        public float ImportedMotionFrameRate =>
            _humanoidMotionPlaybackController?.ClipFrameRate ?? 0f;
        public string ImportedMotionClipName =>
            _humanoidMotionPlaybackController?.ClipName ?? string.Empty;
        public int ImportedMotionPoseCorrectionFrameCount =>
            _poseCorrectionDocument?.FrameCount ?? 0;
        internal bool IsImportedMotionClipFootPlanActive =>
            _humanoidMotionPlaybackController?.IsClipFootPlanActive ?? false;
        // 준비된 재생 세션의 접지 반응을 토글함 — 시연 영상 끔/켬 비교 경로.
        internal void SetImportedMotionGroundResponse(bool isEnabled) =>
            _humanoidMotionPlaybackController?.SetGroundResponseEnabled(isEnabled);
        internal bool IsImportedMotionGroundResponseEnabled =>
            _humanoidMotionPlaybackController?.IsGroundResponseEnabled ?? false;
        // 표면 보정 스위치가 켜져 있어도 준비 오류·재생 장애면 실제로 적용되지 않음.
        internal string CurrentNativeSkinningCorrectionFault =>
            !string.IsNullOrEmpty(_nativeSkinningCorrectionSetupError) ? _nativeSkinningCorrectionSetupError
            : (_nativeSkinningCorrectionPlaybackDriver?.IsFaulted ?? false) ? _nativeSkinningCorrectionPlaybackDriver.FailureMessage
            : string.Empty;
#if UNITY_EDITOR
        internal bool ShouldUseEditorHumanoidPlaybackSession =>
            Application.isPlaying;
#else
        internal bool ShouldUseEditorHumanoidPlaybackSession => false;
#endif
        internal bool ShouldFaceTargetToCameraOnIdle =>
            _idlePoseGuard != null && _idlePoseGuard.ShouldFaceTargetToCameraOnIdle;

        public float EffectiveThumbProjectionMinPalmNormal
        {
            get
            {
                if (Mathf.Approximately(ThumbProjectionMinPalmNormal, LEGACY_THUMB_PROJECTION_MIN_PALM_NORMAL))
                {
                    return DEFAULT_THUMB_PROJECTION_MIN_PALM_NORMAL;
                }

                return Mathf.Clamp01(ThumbProjectionMinPalmNormal);
            }
        }
    }
}
