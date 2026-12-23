using UnityEngine;
using UnityEngine.Serialization;
using System;
using System.IO;
using System.Linq;
using FbxMotion.FileSystem;
using FbxMotion.Recording;

namespace FbxMotion.FBXImporter
{
    public partial class FBXMotionPipeline
{
        // 재생 컨트롤 표시 요청은 상위(UI) 도메인이 구독해 처리한다 — 파이프라인이 뷰 타입을 알지 못하게 한다.
        public static event Action<FBXMotionPipeline> PlaybackControlsEnsureRequested;

        // 에디터 녹화기 구현은 에디터 도메인이 등록한다 — 파이프라인이 에디터 타입을 알지 못하게 한다.
        public static Func<IMotionVideoRecorder> EditorMotionVideoRecorderFactory;

        internal const string IMPORT_FBX_FOLDER = "Import_FBX";
        internal const string FBX_EXTENSION = "fbx";
        private const float THUMB_PROXIMAL_SAFE_MAX_LOCAL_ANGLE = 30f;
        private const float LEGACY_THUMB_PROJECTION_MIN_PALM_NORMAL = 0.36f;
        private const float DEFAULT_THUMB_PROJECTION_MIN_PALM_NORMAL = 0.358f;
        private static Func<IFileBrowserService> fileBrowserServiceFactory = () => new FileBrowserService();
        private static Func<AssimpFBXImporter> fbxImporterFactory = () => new AssimpFBXImporter();

        internal enum FBXSessionState
        {
            Idle,
            Selected,
            Copied,
            LoadingFbx,
            AvatarReady,
            Ready,
            PreviewPlaying,
            PreviewPaused,
            GhostReady,
            Retargeting,
            Recording,
            Saving,
            Success,
            Failed,
            Cancelled
        }

        private enum NativeSkinningPendingPlaybackRequest
        {
            None,
            Play,
            Record
        }

        #region Public 필드
        [Header("FBX 임포트 설정")]
        [Tooltip("체크 시 선택한 FBX 파일을 Import_FBX 폴더에 복사하여 저장")]
        [FormerlySerializedAs("saveToImportFolder")] [SerializeField] private bool _shouldSaveToImportFolder = false;

        [Header("재생 대상 설정")]
        [Tooltip("애니메이션을 적용할 대상 캐릭터 (Humanoid Avatar 필요)")]
        [FormerlySerializedAs("targetCharacter")]
        [SerializeField] private GameObject _targetCharacter;
        public GameObject targetCharacter
        {
            get => _targetCharacter;
            set
            {
                // 준비된 모션은 이전 캐릭터의 본에 묶여 있으므로 대상이 바뀌면 재생 전에 해제함.
                bool shouldReleaseMotion =
                    ShouldReleaseMotionOnTargetChange(_targetCharacter, value, HasPreparedImportedMotion);
                bool wasRecording = shouldReleaseMotion && IsImportedMotionRecording;
                if (shouldReleaseMotion)
                {
                    ReleaseImportedMotionForTargetChange();
                }
                _targetCharacter = value;
                if (shouldReleaseMotion)
                {
                    // 상태 알림은 새 대상 기준으로 나가도록 대상 교체 뒤에 보냄.
                    SetSessionState(
                        FBXSessionState.Idle,
                        wasRecording
                            ? "캐릭터가 바뀌어 녹화와 FBX 모션을 중단했습니다. FBX를 다시 불러와 주세요."
                            : "캐릭터가 바뀌어 FBX 모션을 해제했습니다. FBX를 다시 불러와 주세요.",
                        0f);
                }
            }
        }

        #endregion
    }
}
