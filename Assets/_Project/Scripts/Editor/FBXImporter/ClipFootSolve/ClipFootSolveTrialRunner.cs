using System;
using System.Diagnostics;
using System.IO;
using RootMotion.FinalIK;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 재작성 가치 판정용 시제품. Main_Recoding Play 중 한 클립을 제품 경로로 불러와 보정 전 자세를 모으고,
    /// 전체 클립 발 풀이 결과를 보정 전 자세 위에 적용해 현재 제품 자세와 같은 지표로 비교함. 재생 결과는 바꾸지 않음.
    /// </summary>
    internal sealed class ClipFootSolveTrialRunner
    {
        private const string DefaultClip = "satisfaction_2.fbx";
        private const string MainRecordingScenePath = "Assets/_Project/Scene/Main_Recoding.unity";
        private const long PollBudgetMilliseconds = 50;
        // 다리가 거의 펴져 굽힘면이 불안정해지는 기준(사인값) — 제품 다리 풀이와 같은 값.
        private const float MinimumStableBendSine = 0.0175f;
        private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(60);
        private static readonly HumanBodyBones[] Bones =
        {
            HumanBodyBones.Hips,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };
        private enum Phase { Importing, Preparing, Collecting, Applying }

        private sealed class Leg
        {
            internal Transform Upper, Lower, Foot;
            internal HumanoidFootSoleSampler Sole;
            internal Vector3 BendNormal;
        }

        private static ClipFootSolveTrialRunner _active;
        private readonly FBXMotionPipeline _pipeline;
        private readonly string _clip;
        private readonly string _directory;
        private readonly int _frameLimit;
        private readonly string _captureRanges;
        private readonly bool _initialSurfaceCorrection;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly ClipFootTrialTrack _source = new ClipFootTrialTrack();
        private readonly ClipFootTrialTrack _current = new ClipFootTrialTrack();
        private readonly ClipFootTrialTrack _trial = new ClipFootTrialTrack();
        private readonly Leg[] _legs = new Leg[2];
        private MotionQualityPoseSampler _sampler;
        private HumanoidMotionPlaybackController _controller;
        private Transform _root, _hips;
        private ClipFootSolveInput _input;
        private ClipFootTrialFrameCapture _capture;
        private ClipFootPlan _plan;
        private Phase _phase = Phase.Importing;
        private bool _isImportCompleted, _holdsEditorLock;
        private int _frame, _lastFrame;
        private double _collectStartSeconds, _collectSeconds, _solveMilliseconds;

        private ClipFootSolveTrialRunner(FBXMotionPipeline pipeline, string clip, int frameLimit, string directory,
            string captureRanges)
        {
            _captureRanges = captureRanges;
            _pipeline = pipeline;
            _clip = clip;
            _frameLimit = frameLimit;
            _directory = directory;
            _initialSurfaceCorrection = pipeline.IsNativeSkinningCorrectionEnabled;
        }

        internal static bool IsRunning => _active != null;

        [MenuItem("Tools/FBXImporter/전체 클립 발 풀이 시제품 비교 (satisfaction_2)")]
        private static void RunDefault()
        {
            if (!TryStart(DefaultClip, 0, out string message))
                EditorUtility.DisplayDialog("전체 클립 발 풀이 시제품", message, "확인");
        }

        /// <summary>
        /// frameLimit 0이면 클립 전체, 양수면 앞에서 그 프레임 수만 비교함. 성공 시 message는 결과 폴더임.
        /// captureRanges("300-660,2200-2560")를 주면 그 구간의 현재 제품·시제품 화면을 frames 폴더에 PNG로 남김.
        /// </summary>
        internal static bool TryStart(string clip, int frameLimit, out string message, string captureRanges = null)
        {
            FBXMotionPipeline pipeline = UnityEngine.Object.FindFirstObjectByType<FBXMotionPipeline>();
            message = StartBlocker(pipeline, clip);
            if (message != null) return false;
            string root = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
            message = Path.Combine(root, "Docs", "Workflow", "Local", "evidence", "clip-foot-solve",
                DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + "_" + Path.GetFileNameWithoutExtension(clip));
            var runner = new ClipFootSolveTrialRunner(pipeline, clip, frameLimit, message, captureRanges);
            pipeline.TryStopImportedMotion();
            FBXMotionPipeline.PlaybackControlsEnsureRequested += runner.OnImportCompleted;
            if (!pipeline.TryStartFbxImportFromSharedSettings(InputPath(clip)))
            {
                FBXMotionPipeline.PlaybackControlsEnsureRequested -= runner.OnImportCompleted;
                message = "제품 FBX 가져오기 요청이 거부되었습니다.";
                return false;
            }
            _active = runner;
            EditorApplication.update += runner.Poll;
            Debug.Log($"전체 클립 발 풀이 시제품 비교 시작: {clip} → {message}");
            return true;
        }

        private static string StartBlocker(FBXMotionPipeline pipeline, string clip)
        {
            if (_active != null || MotionQualityCheckRunner.IsRunning || ClipFootProductCaptureRunner.IsRunning)
                return "다른 검사가 진행 중입니다.";
            if (!EditorApplication.isPlaying || SceneManager.GetActiveScene().path != MainRecordingScenePath)
                return "Main_Recoding 씬을 Play 상태로 연 뒤 실행해 주세요.";
            if (pipeline == null || pipeline.targetCharacter == null) return "캐릭터가 불러와진 파이프라인이 없습니다.";
            if (pipeline.IsProcessing || pipeline.IsImportedMotionRecording) return "FBX 처리·녹화가 끝난 뒤 실행해 주세요.";
            return File.Exists(InputPath(clip)) ? null : $"입력 FBX가 없습니다: {clip}";
        }

        private static string InputPath(string clip) =>
            Path.Combine(Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
                "Assets", "Resources", "Import_FBX", clip);

        private void OnImportCompleted(FBXMotionPipeline pipeline)
        {
            if (ReferenceEquals(pipeline, _pipeline)) _isImportCompleted = true;
        }

        private void Poll()
        {
            try
            {
                if (!EditorApplication.isPlaying) { Stop("Play 모드가 끝나 비교를 중단했습니다."); return; }
                if (_watch.Elapsed > Timeout) throw new TimeoutException($"비교 시간이 {Timeout.TotalMinutes}분을 넘었습니다.");
                if (_pipeline.SessionState == FBXMotionPipeline.FBXSessionState.Failed)
                    throw new InvalidOperationException(_pipeline.LastSessionMessage);
                switch (_phase)
                {
                    case Phase.Importing: WaitImport(); break;
                    case Phase.Preparing: WaitPreparation(); break;
                    case Phase.Collecting: CollectFrames(); break;
                    case Phase.Applying: ApplyFrames(); break;
                }
            }
            catch (Exception error)
            {
                Stop($"전체 클립 발 풀이 시제품 비교 실패({_phase}, f{_frame}): {error.Message}");
            }
        }

        // 가져오기·준비 순서는 보정 품질 일괄 검사(MotionQualityCheckRunner)와 같은 제품 경로를 따름.
        private void WaitImport()
        {
            FBXMotionPipeline.FBXSessionState state = _pipeline.SessionState;
            bool isWaitingForPlay = state == FBXMotionPipeline.FBXSessionState.Ready ||
                state == FBXMotionPipeline.FBXSessionState.PreviewPaused;
            if (!_isImportCompleted || _pipeline.IsProcessing || !_pipeline.HasPreparedImportedMotion || !isWaitingForPlay) return;
            if (state == FBXMotionPipeline.FBXSessionState.PreviewPaused && !_pipeline.TrySeekImportedMotionFrame(0))
                throw new InvalidOperationException("첫 프레임으로 되돌리지 못했습니다.");
            // 표면 보정은 제품 자세에 맞춰 준비되므로 시제품 자세와 공정하게 비교하려면 양쪽 모두 끔.
            if (_pipeline.IsNativeSkinningCorrectionEnabled && !_pipeline.TrySetNativeSkinningCorrectionEnabled(false))
                throw new InvalidOperationException("표면 보정을 끄지 못했습니다.");
            if (!_pipeline.TryPlayImportedMotion()) throw new InvalidOperationException("재생 시작 실패: " + _pipeline.LastSessionMessage);
            _phase = Phase.Preparing;
        }

        private void WaitPreparation()
        {
            if (_pipeline.IsPreparingImportedMotionCorrection || !_pipeline.IsImportedMotionPlaying) return;
            if (!_pipeline.TryPauseImportedMotion()) throw new InvalidOperationException("준비 후 일시정지 실패");
            _controller = MotionQualityPoseSampler.ReadController(_pipeline);
            Animator animator = _pipeline.targetCharacter.GetComponent<Animator>();
            _sampler = new MotionQualityPoseSampler(animator, Bones);
            _root = animator.transform;
            _hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            _lastFrame = _frameLimit > 0
                ? Mathf.Min(_pipeline.ImportedMotionLastFrameIndex, _frameLimit - 1)
                : _pipeline.ImportedMotionLastFrameIndex;
            // 밑창 점은 선 자세에서 고르도록 첫 프레임의 보정 전 자세에서 측정기를 만듦.
            if (!_controller.SeekFrame(0) || !_controller.TryCapturePoseBeforeFootStabilization(() => CreateLegs(animator)))
                throw new InvalidOperationException("첫 프레임에서 다리 측정을 준비하지 못했습니다.");
            _input = NewInput(_lastFrame + 1, animator.humanScale);
            if (!string.IsNullOrEmpty(_captureRanges))
                _capture = new ClipFootTrialFrameCapture(_captureRanges, Path.Combine(_directory, "frames"), animator.humanScale);
            _collectStartSeconds = _watch.Elapsed.TotalSeconds;
            LockEditorRefresh();
            _phase = Phase.Collecting;
        }

        private void CreateLegs(Animator animator)
        {
            SkinnedMeshRenderer[] renderers = animator.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            for (int side = 0; side < 2; side++)
            {
                bool isLeft = side == 0;
                var leg = new Leg
                {
                    Upper = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg),
                    Lower = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg),
                    Foot = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot),
                    BendNormal = animator.transform.right,
                };
                Transform toes = animator.GetBoneTransform(isLeft ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                if (!HumanoidFootSoleSampler.TryCreate(leg.Foot, toes, renderers, Vector3.up, out leg.Sole))
                    throw new InvalidOperationException("밑창 측정기를 만들지 못했습니다.");
                _legs[side] = leg;
            }
        }

        private ClipFootSolveInput NewInput(int count, float bodyScale)
        {
            var input = new ClipFootSolveInput
            {
                UpperLegs = new[] { new Vector3[count], new Vector3[count] },
                Ankles = new[] { new Vector3[count], new Vector3[count] },
                Toes = new[] { new Vector3[count], new Vector3[count] },
                SoleHeights = new[] { new float[count], new float[count] },
                LegLengths = new float[2],
                FrameRate = _controller.ClipFrameRate,
                BodyScale = bodyScale,
            };
            for (int side = 0; side < 2; side++)
                input.LegLengths[side] = Vector3.Distance(_legs[side].Upper.position, _legs[side].Lower.position) +
                    Vector3.Distance(_legs[side].Lower.position, _legs[side].Foot.position);
            return input;
        }

        // 1차: 프레임마다 현재 제품 자세와 보정 전 자세를 함께 기록함.
        private void CollectFrames()
        {
            var budget = Stopwatch.StartNew();
            while (_frame <= _lastFrame && budget.ElapsedMilliseconds < PollBudgetMilliseconds)
            {
                if (!_controller.SeekFrame(_frame)) throw new InvalidOperationException("프레임 탐색 실패");
                Record(_current);
                if (!_controller.TryCapturePoseBeforeFootStabilization(RecordSource))
                    throw new InvalidOperationException("보정 전 자세 측정 실패");
                _frame++;
            }
            if (_frame <= _lastFrame) return;
            _collectSeconds = _watch.Elapsed.TotalSeconds - _collectStartSeconds;
            var solveWatch = Stopwatch.StartNew();
            _plan = ClipFootSolver.Solve(_input);
            _solveMilliseconds = solveWatch.Elapsed.TotalMilliseconds;
            _frame = 0;
            _phase = Phase.Applying;
        }

        private void RecordSource()
        {
            MotionQualityPose pose = Record(_source);
            for (int side = 0; side < 2; side++)
            {
                _input.UpperLegs[side][_frame] = _legs[side].Upper.position;
                _input.Ankles[side][_frame] = pose.Ankles[side];
                _input.Toes[side][_frame] = pose.Toes[side];
                _input.SoleHeights[side][_frame] = _source.SoleHeights[side][_frame];
            }
        }

        // 2차: 보정 전 자세에 풀이 결과를 적용한 시제품 자세를 기록함. 캡처가 끝나면 제품 자세로 복원됨.
        private void ApplyFrames()
        {
            var budget = Stopwatch.StartNew();
            while (_frame <= _lastFrame && budget.ElapsedMilliseconds < PollBudgetMilliseconds)
            {
                if (!_controller.SeekFrame(_frame)) throw new InvalidOperationException("프레임 탐색 실패");
                SaveImageIfRequested("product");
                if (!_controller.TryCapturePoseBeforeFootStabilization(RecordTrial))
                    throw new InvalidOperationException("시제품 자세 측정 실패");
                _frame++;
            }
            if (_frame <= _lastFrame) return;
            string timing = $"수집 {_collectSeconds:F0}초, 전체 클립 풀이 {_solveMilliseconds:F1}ms, 전체 {_watch.Elapsed.TotalSeconds:F0}초";
            ClipFootTrialReport.Write(_directory, _clip, _input, _plan, _source, _current, _trial,
                _sampler.BoneNames, _sampler.MuscleNames, timing);
            Stop($"전체 클립 발 풀이 시제품 비교 완료: {_directory}");
        }

        private void RecordTrial()
        {
            _hips.position += Vector3.down * _plan.PelvisDrop[_frame];
            for (int side = 0; side < 2; side++)
                MoveFoot(_legs[side], _input.Ankles[side][_frame] + _plan.FootOffsets[side][_frame]);
            Record(_trial);
            SaveImageIfRequested("trial");
        }

        private void SaveImageIfRequested(string label)
        {
            if (_capture != null && _capture.Includes(_frame))
                _capture.Save($"{label}_{_frame:D5}.png", _source.Hips[_frame]);
        }

        // 발목을 목표로 옮기되 발 회전은 원본 그대로 둠(뒤꿈치를 고정하지 않음).
        private static void MoveFoot(Leg leg, Vector3 target)
        {
            Vector3 upper = leg.Lower.position - leg.Upper.position, lower = leg.Foot.position - leg.Lower.position;
            Vector3 poseNormal = Vector3.Cross(upper, lower);
            // 다리가 거의 펴지면 굽힘면이 수치적으로 흔들리므로 마지막으로 안정적이던 방향을 유지함.
            if (poseNormal.magnitude >= upper.magnitude * lower.magnitude * MinimumStableBendSine) leg.BendNormal = poseNormal;
            Quaternion footRotation = leg.Foot.rotation;
            IKSolverTrigonometric.Solve(leg.Upper, leg.Lower, leg.Foot, target, leg.BendNormal, 1f);
            leg.Foot.rotation = footRotation;
        }

        private MotionQualityPose Record(ClipFootTrialTrack track)
        {
            MotionQualityPose pose = _sampler.Capture();
            track.Poses.Add(pose);
            track.Hips.Add(_hips.position);
            for (int side = 0; side < 2; side++) track.SoleHeights[side].Add(LowestSoleHeight(_legs[side].Sole));
            return pose;
        }

        // Main_Recoding 바닥은 월드 높이 0임.
        private static float LowestSoleHeight(HumanoidFootSoleSampler sole)
        {
            if (!sole.TrySample() || !sole.TrySelectContact(true, Vector3.up, out _, out Vector3 front) ||
                !sole.TrySelectContact(false, Vector3.up, out _, out Vector3 rear))
                throw new InvalidOperationException("밑창 높이를 측정하지 못했습니다.");
            return Mathf.Min(front.y, rear.y);
        }

        // 스캔 중 에셋 임포트·도메인 리로드가 재생 세션을 깨지 않게 잠금.
        private void LockEditorRefresh()
        {
            AssetDatabase.StartAssetEditing();
            EditorApplication.LockReloadAssemblies();
            _holdsEditorLock = true;
        }

        private void Stop(string message)
        {
            EditorApplication.update -= Poll;
            FBXMotionPipeline.PlaybackControlsEnsureRequested -= OnImportCompleted;
            if (_holdsEditorLock)
            {
                _holdsEditorLock = false;
                EditorApplication.UnlockReloadAssemblies();
                AssetDatabase.StopAssetEditing();
            }
            _sampler?.Dispose();
            _capture?.Dispose();
            foreach (Leg leg in _legs) leg?.Sole?.Dispose();
            if (EditorApplication.isPlaying && _pipeline != null &&
                _pipeline.IsNativeSkinningCorrectionEnabled != _initialSurfaceCorrection &&
                !_pipeline.TrySetNativeSkinningCorrectionEnabled(_initialSurfaceCorrection))
                Debug.LogWarning("비교 후 표면 보정을 원래 설정으로 되돌리지 못했습니다. FBX를 다시 불러온 뒤 설정에서 직접 바꿔 주세요.");
            _active = null;
            Debug.Log(message);
        }
    }
}
