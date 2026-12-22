using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// Main_Recoding Play 중 지정 클립을 제품 경로로 하나씩 불러와 전 프레임의 보정 전·후 자세를 기록하고,
    /// MotionQualityAnalyzer 문제 구간을 클립별 보고서로 남김. 재생 결과는 바꾸지 않음.
    /// </summary>
    internal sealed class MotionQualityCheckRunner
    {
        // 판정 기준 검증에 쓰는 클립: 정상 1개(satisfaction_2)와 위팔 근육 이상이 확인된 4개.
        internal static readonly string[] DefaultClips =
            { "satisfaction_2.fbx", "MCLS try 03.fbx", "neo_1_001.fbx", "mikumikuni_retake_000.fbx", "tetoris_001 1.fbx" };
        private const string MainRecordingScenePath = "Assets/_Project/Scene/Main_Recoding.unity";
        // 에디터 갱신 한 번에 쓰는 시간 상한(ms) — 넘으면 다음 갱신에서 이어 감.
        private const long PollBudgetMilliseconds = 50;
        private static readonly TimeSpan ClipTimeout = TimeSpan.FromMinutes(40);
        private static readonly HumanBodyBones[] Bones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Chest, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };
        private enum Phase { Starting, Importing, Preparing, Scanning }

        private static MotionQualityCheckRunner _active;
        private readonly FBXMotionPipeline _pipeline;
        private readonly Queue<string> _clips;
        private readonly int _frameLimit;
        // 표면(Native 스키닝) 보정은 메시만 바꾸고 본 회전·위치는 그대로라, 끄면 이 검사 지표는 같고 표면 보정 실패 클립도 측정할 수 있음.
        private readonly bool _useSurfaceCorrection;
        private readonly bool _initialSurfaceCorrection;
        private readonly MotionQualityReportWriter _report;
        private readonly Stopwatch _clipWatch = new Stopwatch();
        private readonly List<MotionQualityPose> _pre = new List<MotionQualityPose>();
        private readonly List<MotionQualityPose> _final = new List<MotionQualityPose>();
        private MotionQualityPoseSampler _sampler;
        private HumanoidMotionPlaybackController _controller;
        private Phase _phase = Phase.Starting;
        private string _clip;
        private bool _isImportCompleted;
        private bool _holdsEditorLock;
        private int _frame;
        private int _lastFrame;
        private double _preparationSeconds;

        private MotionQualityCheckRunner(FBXMotionPipeline pipeline, IEnumerable<string> clips, int frameLimit,
            bool useSurfaceCorrection, string directory)
        {
            _pipeline = pipeline;
            _clips = new Queue<string>(clips);
            _frameLimit = frameLimit;
            _useSurfaceCorrection = useSurfaceCorrection;
            _initialSurfaceCorrection = pipeline.IsNativeSkinningCorrectionEnabled;
            _report = new MotionQualityReportWriter(directory, useSurfaceCorrection);
        }

        internal static bool IsRunning => _active != null;

        [MenuItem("Tools/FBXImporter/보정 품질 일괄 검사")]
        private static void RunDefault() => RunFromMenu(true);

        [MenuItem("Tools/FBXImporter/보정 품질 일괄 검사 (표면 보정 끔)")]
        private static void RunWithoutSurfaceCorrection() => RunFromMenu(false);

        private static void RunFromMenu(bool useSurfaceCorrection)
        {
            if (!TryStart(DefaultClips, 0, out string message, useSurfaceCorrection))
                EditorUtility.DisplayDialog("보정 품질 일괄 검사", message, "확인");
        }

        /// <summary>
        /// frameLimit 0이면 클립 전체, 양수면 앞에서 그 프레임 수만 검사(시간 실측용).
        /// useSurfaceCorrection false면 표면 보정을 끄고 검사한 뒤 끝나면 원래 설정으로 되돌림.
        /// </summary>
        internal static bool TryStart(IReadOnlyList<string> clips, int frameLimit, out string message,
            bool useSurfaceCorrection = true)
        {
            FBXMotionPipeline pipeline = UnityEngine.Object.FindFirstObjectByType<FBXMotionPipeline>();
            message = StartBlocker(pipeline, clips);
            if (message != null) return false;
            string root = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            string directory = Path.Combine(root, "Docs", "Workflow", "Local", "evidence", "quality-check",
                DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + "_motion-quality-check");
            _active = new MotionQualityCheckRunner(pipeline, clips, frameLimit, useSurfaceCorrection, directory);
            EditorApplication.update += _active.Poll;
            message = directory;
            Debug.Log($"보정 품질 일괄 검사 시작: {clips.Count}개 클립 → {directory}");
            return true;
        }

        private static string StartBlocker(FBXMotionPipeline pipeline, IReadOnlyList<string> clips)
        {
            if (_active != null || ClipFootProductCaptureRunner.IsRunning) return "이미 검사가 진행 중입니다.";
            if (!EditorApplication.isPlaying || SceneManager.GetActiveScene().path != MainRecordingScenePath)
                return "Main_Recoding 씬을 Play 상태로 연 뒤 실행해 주세요.";
            if (pipeline == null || pipeline.targetCharacter == null) return "캐릭터가 불러와진 파이프라인이 없습니다.";
            if (pipeline.IsProcessing || pipeline.IsImportedMotionRecording) return "FBX 처리·녹화가 끝난 뒤 실행해 주세요.";
            if (clips == null || clips.Count == 0) return "검사할 클립이 없습니다.";
            foreach (string clip in clips)
                if (!File.Exists(InputPath(clip))) return $"입력 FBX가 없습니다: {clip}";
            return null;
        }

        private static string InputPath(string clip) =>
            Path.Combine(Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
                "Assets", "Resources", "Import_FBX", clip);

        private void Poll()
        {
            try
            {
                if (!EditorApplication.isPlaying) { Stop("Play 모드가 끝나 검사를 중단했습니다."); return; }
                if (_phase != Phase.Starting && _clipWatch.Elapsed > ClipTimeout)
                    throw new TimeoutException($"{_clip} 검사 시간이 {ClipTimeout.TotalMinutes}분을 넘었습니다.");
                if (_phase != Phase.Starting && _pipeline.SessionState == FBXMotionPipeline.FBXSessionState.Failed)
                    throw new InvalidOperationException(_pipeline.LastSessionMessage);
                Step();
            }
            catch (Exception error)
            {
                // 실패 기록 자체가 실패해도 에디터 잠금은 풀고 다음 클립으로 넘어감.
                try
                {
                    Debug.LogWarning($"보정 품질 검사 {_clip} 실패({_phase}): {error.Message}");
                    _report.WriteFailure(_clip, _phase.ToString(), error.Message);
                }
                finally { EndClip(); }
            }
        }

        private void Step()
        {
            switch (_phase)
            {
                case Phase.Starting: StartNextClip(); break;
                case Phase.Importing: WaitImport(); break;
                case Phase.Preparing: WaitPreparation(); break;
                case Phase.Scanning: ScanFrames(); break;
            }
        }

        private void StartNextClip()
        {
            if (_clips.Count == 0) { Stop($"보정 품질 검사 완료: {_report.OutputDirectory}"); return; }
            _clip = _clips.Dequeue();
            _clipWatch.Restart();
            _pre.Clear(); _final.Clear();
            _pipeline.TryStopImportedMotion();
            _isImportCompleted = false;
            FBXMotionPipeline.PlaybackControlsEnsureRequested += OnImportCompleted;
            if (!_pipeline.TryStartFbxImportFromSharedSettings(InputPath(_clip)))
                throw new InvalidOperationException("제품 FBX 가져오기 요청이 거부되었습니다.");
            _phase = Phase.Importing;
        }

        // 가져오기는 한 갱신 안에 끝날 수도 있고 재생 컨트롤러도 재사용되므로, 에디터 가져오기 완료 알림으로 완료를 판단함.
        private void OnImportCompleted(FBXMotionPipeline pipeline)
        {
            if (ReferenceEquals(pipeline, _pipeline)) _isImportCompleted = true;
        }

        private void WaitImport()
        {
            if (!_isImportCompleted || _pipeline.IsProcessing || !_pipeline.HasPreparedImportedMotion ||
                !IsWaitingForPlay(_pipeline.SessionState)) return;
            // 앞 클립보다 짧으면 재생 막대가 범위를 줄이며 끝 프레임 일시정지로 바뀌므로 처음으로 되돌림.
            if (_pipeline.SessionState == FBXMotionPipeline.FBXSessionState.PreviewPaused &&
                !_pipeline.TrySeekImportedMotionFrame(0))
                throw new InvalidOperationException("첫 프레임으로 되돌리지 못했습니다.");
            if (_pipeline.IsNativeSkinningCorrectionEnabled != _useSurfaceCorrection &&
                !_pipeline.TrySetNativeSkinningCorrectionEnabled(_useSurfaceCorrection))
                throw new InvalidOperationException("표면 보정 설정을 바꾸지 못했습니다.");
            if (!_pipeline.TryPlayImportedMotion()) throw new InvalidOperationException("재생 시작 실패: " + _pipeline.LastSessionMessage);
            _phase = Phase.Preparing;
        }

        private static bool IsWaitingForPlay(FBXMotionPipeline.FBXSessionState state) =>
            state == FBXMotionPipeline.FBXSessionState.Ready || state == FBXMotionPipeline.FBXSessionState.PreviewPaused;

        private void WaitPreparation()
        {
            if (_pipeline.IsPreparingImportedMotionCorrection || !_pipeline.IsImportedMotionPlaying) return;
            if (!_pipeline.TryPauseImportedMotion()) throw new InvalidOperationException("준비 후 일시정지 실패");
            _controller = MotionQualityPoseSampler.ReadController(_pipeline);
            _sampler = new MotionQualityPoseSampler(_pipeline.targetCharacter.GetComponent<Animator>(), Bones);
            _lastFrame = _frameLimit > 0
                ? Mathf.Min(_pipeline.ImportedMotionLastFrameIndex, _frameLimit - 1)
                : _pipeline.ImportedMotionLastFrameIndex;
            _frame = 0;
            _preparationSeconds = _clipWatch.Elapsed.TotalSeconds;
            LockEditorRefresh();
            _phase = Phase.Scanning;
        }

        private void ScanFrames()
        {
            var budget = Stopwatch.StartNew();
            while (_frame <= _lastFrame && budget.ElapsedMilliseconds < PollBudgetMilliseconds)
            {
                if (!_controller.SeekFrame(_frame)) throw new InvalidOperationException($"{_frame}프레임 탐색 실패");
                _final.Add(_sampler.Capture());
                MotionQualityPose pre = default;
                if (!_controller.TryCapturePoseBeforeFootStabilization(() => pre = _sampler.Capture()))
                    throw new InvalidOperationException($"{_frame}프레임 보정 전 자세 측정 실패");
                _pre.Add(pre);
                _frame++;
            }
            if (_frame <= _lastFrame) return;
            List<MotionQualityWindow> windows = MotionQualityAnalyzer.Analyze(_pre, _final,
                _sampler.BoneNames, _sampler.MuscleNames);
            _report.WriteClip(_clip, _final.Count, _preparationSeconds,
                _clipWatch.Elapsed.TotalSeconds - _preparationSeconds, windows);
            Debug.Log($"보정 품질 검사 {_clip}: {_final.Count}프레임, {windows.Count}구간, {_clipWatch.Elapsed.TotalSeconds:F0}초");
            EndClip();
        }

        private void EndClip()
        {
            FBXMotionPipeline.PlaybackControlsEnsureRequested -= OnImportCompleted;
            UnlockEditorRefresh();
            _sampler?.Dispose();
            _sampler = null;
            _phase = Phase.Starting;
        }

        // 스캔 중 에셋 임포트·도메인 리로드가 재생 세션을 깨지 않게 잠금.
        private void LockEditorRefresh()
        {
            AssetDatabase.StartAssetEditing();
            EditorApplication.LockReloadAssemblies();
            _holdsEditorLock = true;
        }

        private void UnlockEditorRefresh()
        {
            if (!_holdsEditorLock) return;
            _holdsEditorLock = false;
            EditorApplication.UnlockReloadAssemblies();
            AssetDatabase.StopAssetEditing();
        }

        private void Stop(string message)
        {
            EditorApplication.update -= Poll;
            EndClip();
            if (EditorApplication.isPlaying && _pipeline != null &&
                _pipeline.IsNativeSkinningCorrectionEnabled != _initialSurfaceCorrection &&
                !_pipeline.TrySetNativeSkinningCorrectionEnabled(_initialSurfaceCorrection))
                Debug.LogWarning($"검사 후 표면 보정을 원래 설정({(_initialSurfaceCorrection ? "켬" : "끔")})으로 되돌리지 못했습니다. " +
                    "FBX를 다시 불러온 뒤 설정에서 직접 바꿔 주세요.");
            _active = null;
            Debug.Log(message);
        }
    }
}
