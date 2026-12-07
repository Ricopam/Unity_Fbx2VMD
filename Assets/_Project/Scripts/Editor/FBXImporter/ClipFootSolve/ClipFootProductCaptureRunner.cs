using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// Main_Recoding Play 중 한 클립을 제품 설정 그대로(표면 보정·손 밀어내기 포함) 불러와 지정 구간의 최종 화면을 PNG로 남김.
    /// 접지 경로 설정(FBXVmdPipeline.UseClipFootPlan)을 바꿔 두 번 실행하면 같은 구도의 기존·새 경로 비교 재료가 됨.
    /// 카메라는 구간마다 한 자리에 고정하고 바닥 격자를 함께 찍어, 발이 바닥에서 미끄러지는지 보이게 함.
    /// </summary>
    // ponytail: 가져오기→준비 대기 흐름이 MotionQualityCheckRunner·ClipFootSolveTrialRunner와 세 번째로 겹침.
    // 기존 접지 계층을 지울 때 시제품 비교 도구를 함께 정리하면서 공통 흐름 하나로 합칠 것.
    internal sealed class ClipFootProductCaptureRunner
    {
        private const string MainRecordingScenePath = "Assets/_Project/Scene/Main_Recoding.unity";
        // 표면 보정은 재생 자세가 정해진 뒤 플레이어 루프의 늦은 단계에서 메시에 반영되므로, 탐색 뒤 이만큼 게임 프레임이 지난 뒤 찍음.
        private const int SettlePlayerFramesAfterSeek = 2;
        // 기존 접지 경로는 직전 프레임들의 상태(게이트 보류·발 확산)를 이어 쓰므로, 구간 앞을 이만큼 차례로 재생한 뒤 찍기 시작함.
        private const int PreRollFrames = 60;
        private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(60);
        private enum Phase { Importing, Preparing, Aiming, Capturing }

        private readonly struct Step
        {
            internal Step(int frame, bool isSaved, int range) { Frame = frame; IsSaved = isSaved; Range = range; }
            internal int Frame { get; }
            // 이 단계가 속한 구간의 순번. 고정 구도를 구간 단위로 고르는 데 씀.
            internal int Range { get; }
            internal bool IsSaved { get; }
        }

        private static ClipFootProductCaptureRunner _active;
        private readonly FBXVmdPipeline _pipeline;
        private readonly string _clip, _ranges, _directory, _label;
        private readonly bool _expectsClipFootPlan;
        private readonly Stopwatch _watch = Stopwatch.StartNew();
        private readonly List<Step> _steps = new List<Step>();
        private readonly Dictionary<int, Vector3> _aims = new Dictionary<int, Vector3>();
        // 구간 순번별 고정 카메라 조준점과, 그 구간에서 캐릭터가 조준점을 벗어날 수 있는 수평 거리의 상한.
        private (Vector3 Aim, float Reach)[] _fixedViews;
        private ClipFootTrialFrameCapture _capture;
        private HumanoidMotionPlaybackController _controller;
        private Transform _hips;
        private Phase _phase = Phase.Importing;
        private bool _isImportCompleted, _holdsReloadLock;
        private int _index, _seekPlayerFrame = -1, _savedCount;

        private ClipFootProductCaptureRunner(FBXVmdPipeline pipeline, string clip, string ranges, string directory, string label)
        {
            _pipeline = pipeline;
            _clip = clip;
            _ranges = ranges;
            _directory = directory;
            _label = label;
            _expectsClipFootPlan = pipeline.UseClipFootPlan;
        }

        internal static bool IsRunning => _active != null;

        /// <summary>
        /// ranges("300-660,2200-2560") 구간의 화면을 directory에 "{label}_{프레임}.png"로 저장함.
        /// 접지 경로와 표면 보정은 호출 시점의 파이프라인 설정을 그대로 씀. 같은 이름표의 이전 PNG는 지우고 시작함.
        /// </summary>
        internal static bool TryStart(string clip, string ranges, string directory, string label, out string message)
        {
            FBXVmdPipeline pipeline = UnityEngine.Object.FindFirstObjectByType<FBXVmdPipeline>();
            message = StartBlocker(pipeline, clip, ranges, directory, label);
            if (message != null) return false;
            var runner = new ClipFootProductCaptureRunner(pipeline, clip, ranges, directory, label);
            Directory.CreateDirectory(directory);
            // 더 짧게 다시 찍을 때 이전 실행의 그림이 섞이지 않게 함.
            foreach (string stale in Directory.GetFiles(directory, label + "_*.png")) File.Delete(stale);
            pipeline.TryStopImportedMotion();
            FBXVmdPipeline.PlaybackControlsEnsureRequested += runner.OnImportCompleted;
            if (!pipeline.TryStartFbxImportFromSharedSettings(InputPath(clip)))
            {
                FBXVmdPipeline.PlaybackControlsEnsureRequested -= runner.OnImportCompleted;
                message = "제품 FBX 가져오기 요청이 거부되었습니다.";
                return false;
            }
            _active = runner;
            EditorApplication.update += runner.Poll;
            message = directory;
            Debug.Log($"제품 화면 구간 캡처 시작: {clip} [{label}] → {directory}");
            return true;
        }

        private static string StartBlocker(FBXVmdPipeline pipeline, string clip, string ranges, string directory, string label)
        {
            if (_active != null || MotionQualityCheckRunner.IsRunning || ClipFootSolveTrialRunner.IsRunning)
                return "다른 검사가 진행 중입니다.";
            if (!EditorApplication.isPlaying || SceneManager.GetActiveScene().path != MainRecordingScenePath)
                return "Main_Recoding 씬을 Play 상태로 연 뒤 실행해 주세요.";
            if (pipeline == null || pipeline.targetCharacter == null) return "캐릭터가 불러와진 파이프라인이 없습니다.";
            if (pipeline.IsProcessing || pipeline.IsImportedMotionRecording) return "FBX 처리·녹화가 끝난 뒤 실행해 주세요.";
            if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(label)) return "저장 폴더와 이름표가 필요합니다.";
            // 구간 형식은 몇 분 걸리는 가져오기·준비 전에 미리 확인함.
            if (!ClipFootTrialFrameCapture.TryParseRanges(ranges, new List<Vector2Int>(), out string rangeError)) return rangeError;
            return File.Exists(InputPath(clip)) ? null : $"입력 FBX가 없습니다: {clip}";
        }

        private static string InputPath(string clip) =>
            Path.Combine(Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath,
                "Assets", "Resources", "Import_FBX", clip);

        private void OnImportCompleted(FBXVmdPipeline pipeline)
        {
            if (ReferenceEquals(pipeline, _pipeline)) _isImportCompleted = true;
        }

        private void Poll()
        {
            try
            {
                if (!EditorApplication.isPlaying) { Stop("Play 모드가 끝나 캡처를 중단했습니다."); return; }
                if (_watch.Elapsed > Timeout) throw new TimeoutException($"캡처 시간이 {Timeout.TotalMinutes}분을 넘었습니다.");
                if (_pipeline.SessionState == FBXVmdPipeline.FBXSessionState.Failed)
                    throw new InvalidOperationException(_pipeline.LastSessionMessage);
                switch (_phase)
                {
                    case Phase.Importing: WaitImport(); break;
                    case Phase.Preparing: WaitPreparation(); break;
                    case Phase.Aiming: RecordAims(); break;
                    case Phase.Capturing: CaptureNextFrame(); break;
                }
            }
            catch (Exception error)
            {
                Stop($"제품 화면 구간 캡처 실패({_phase}): {error.Message}");
            }
        }

        private void WaitImport()
        {
            FBXVmdPipeline.FBXSessionState state = _pipeline.SessionState;
            bool isWaitingForPlay = state == FBXVmdPipeline.FBXSessionState.Ready ||
                state == FBXVmdPipeline.FBXSessionState.PreviewPaused;
            if (!_isImportCompleted || _pipeline.IsProcessing || !_pipeline.HasPreparedImportedMotion || !isWaitingForPlay) return;
            if (state == FBXVmdPipeline.FBXSessionState.PreviewPaused && !_pipeline.TrySeekImportedMotionFrame(0))
                throw new InvalidOperationException("첫 프레임으로 되돌리지 못했습니다.");
            if (!_pipeline.TryPlayImportedMotion()) throw new InvalidOperationException("재생 시작 실패: " + _pipeline.LastSessionMessage);
            _phase = Phase.Preparing;
        }

        private void WaitPreparation()
        {
            if (_pipeline.IsPreparingImportedMotionCorrection || !_pipeline.IsImportedMotionPlaying) return;
            if (!_pipeline.TryPauseImportedMotion()) throw new InvalidOperationException("준비 후 일시정지 실패");
            // 계획 준비가 실패해 기존 경로로 떨어졌는데 새 경로 이름표로 찍히면 비교가 같은 그림이 되므로 막음.
            if (_pipeline.IsImportedMotionClipFootPlanActive != _expectsClipFootPlan)
                throw new InvalidOperationException(
                    $"접지 경로가 요청과 다릅니다(요청: 클립 전체 발 계획 {(_expectsClipFootPlan ? "켬" : "끔")}).");
            _controller = MotionQualityPoseSampler.ReadController(_pipeline);
            Animator animator = _pipeline.targetCharacter.GetComponent<Animator>();
            _hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            _capture = new ClipFootTrialFrameCapture(_ranges, _directory, animator.humanScale);
            BuildSteps(_pipeline.ImportedMotionLastFrameIndex);
            if (_savedCount == 0) throw new InvalidOperationException("구간이 모두 클립 끝을 넘어 찍을 프레임이 없습니다.");
            EditorApplication.LockReloadAssemblies();
            _holdsReloadLock = true;
            _index = 0;
            _phase = Phase.Aiming;
        }

        private void BuildSteps(int lastFrame)
        {
            for (int index = 0; index < _capture.Ranges.Count; index++)
            {
                Vector2Int range = _capture.Ranges[index];
                int end = Mathf.Min(range.y, lastFrame);
                for (int frame = Mathf.Max(0, range.x - PreRollFrames); frame <= end; frame++)
                {
                    bool isSaved = frame >= range.x;
                    _steps.Add(new Step(frame, isSaved, index));
                    if (isSaved) _savedCount++;
                }
            }
        }

        // 카메라 기준점은 접지 보정 전 골반 위치로 잡아, 접지 경로가 골반을 옮겨도 두 실행의 구도가 같게 함.
        // 찍기 전에 한 번에 모아 두어, 찍는 순회에서는 같은 프레임을 두 번 평가하지 않음.
        private void RecordAims()
        {
            var budget = Stopwatch.StartNew();
            while (_index < _steps.Count && budget.ElapsedMilliseconds < 50)
            {
                Step step = _steps[_index++];
                if (!step.IsSaved || _aims.ContainsKey(step.Frame)) continue;
                Vector3 aim = default;
                if (!_controller.SeekFrame(step.Frame) ||
                    !_controller.TryCapturePoseBeforeFootStabilization(() => aim = _hips.position))
                    throw new InvalidOperationException($"{step.Frame}프레임 보정 전 골반 위치 측정 실패");
                _aims[step.Frame] = aim;
            }
            if (_index < _steps.Count) return;
            FixViewPerRange();
            _index = 0;
            _phase = Phase.Capturing;
        }

        // 카메라가 캐릭터를 따라가면 발이 바닥에서 미끄러지는지 보이지 않으므로, 구간마다 골반 이동 범위의 가운데에 조준점을 고정함.
        private void FixViewPerRange()
        {
            var travels = new Bounds?[_capture.Ranges.Count];
            foreach (Step step in _steps)
            {
                if (!step.IsSaved) continue;
                Vector3 hips = _aims[step.Frame];
                Vector3 onFloor = new Vector3(hips.x, 0f, hips.z);
                Bounds travel = travels[step.Range] ?? new Bounds(onFloor, Vector3.zero);
                travel.Encapsulate(onFloor);
                travels[step.Range] = travel;
            }
            _fixedViews = new (Vector3, float)[travels.Length];
            for (int index = 0; index < travels.Length; index++)
                if (travels[index] is Bounds travel) _fixedViews[index] = (travel.center, travel.extents.magnitude);
        }

        // 한 갱신에 한 단계만 진행함: 탐색 → 표면 보정이 메시에 반영되길 기다림 → 저장. 앞 재생 프레임은 탐색만 함.
        private void CaptureNextFrame()
        {
            if (_index >= _steps.Count)
            {
                Stop($"제품 화면 구간 캡처 완료: {_savedCount}장 [{_label}] → {_directory}");
                return;
            }
            // 에디터를 일시정지하면 게임 프레임이 돌지 않아 메시가 갱신되지 않으므로 풀릴 때까지 기다림.
            if (EditorApplication.isPaused) return;
            Step step = _steps[_index];
            if (_seekPlayerFrame < 0)
            {
                if (!_controller.SeekFrame(step.Frame)) throw new InvalidOperationException($"{step.Frame}프레임 탐색 실패");
                _seekPlayerFrame = Time.frameCount;
                if (step.IsSaved) return;
            }
            if (step.IsSaved)
            {
                if (Time.frameCount - _seekPlayerFrame < SettlePlayerFramesAfterSeek) return;
                (Vector3 aim, float reach) = _fixedViews[step.Range];
                _capture.Save($"{_label}_{step.Frame:D5}.png", aim, reach);
            }
            _seekPlayerFrame = -1;
            _index++;
        }

        private void Stop(string message)
        {
            EditorApplication.update -= Poll;
            FBXVmdPipeline.PlaybackControlsEnsureRequested -= OnImportCompleted;
            if (_holdsReloadLock)
            {
                _holdsReloadLock = false;
                EditorApplication.UnlockReloadAssemblies();
            }
            _capture?.Dispose();
            _active = null;
            Debug.Log(message);
        }
    }
}
