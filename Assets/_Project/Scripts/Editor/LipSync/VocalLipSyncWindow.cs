using System;
using System.IO;
using System.Threading.Tasks;
using FbxMotion.CharacterLibrary;
using FbxMotion.FBXImporter;
using UnityEditor;
using UnityEngine;
using uLipSync;

namespace FbxMotion.LipSync
{
    /// <summary>
    /// 노래 음원 → 보컬/BGM 분리(audio-separator/demucs) → 보컬 기반 립싱크 AnimationClip 베이크.
    /// 분리는 백그라운드 Task로 돌리고 Update에서 완료를 폴링한다.
    /// </summary>
    public class VocalLipSyncWindow : EditorWindow
    {
        private const string DefaultProfilePath =
            "Packages/com.hecomi.ulipsync/Assets/Profiles/uLipSync-Profile-Sample-Female.asset";
        private const string DefaultOutputDir = "Assets/Generated/LipSync";

        // audio-separator 내장 앙상블 프리셋 — 콤보 첫 항목(인덱스 0)은 단일 모델 경로다.
        private static readonly string[] EnsemblePresets =
            { "vocal_clean", "vocal_balanced", "vocal_full", "karaoke" };
        private readonly System.Collections.Generic.List<GUIContent> _ensemblePresetOptions =
            new System.Collections.Generic.List<GUIContent>();

        [SerializeField] private string _sourceAudioPath = "";
        [SerializeField] private VocalStemSeparator.Engine _engine = VocalStemSeparator.Engine.AudioSeparator;
        [SerializeField] private string _model = VocalStemSeparator.DefaultModel;
        // A/B 실측(tmp/lipsync_ab): vocal_clean 앙상블이 단일 모델 대비 음소
        // 인식 확신도·커버리지에서 우위 — 기본값으로 채택. 비우면 모델 필드 단독 사용.
        [SerializeField] private string _ensemblePreset = "vocal_clean";
        [SerializeField] private string _pythonPath = "";
        [SerializeField] private string _outputDir = DefaultOutputDir;
        [SerializeField] private string _vocalWavPath = "";
        [SerializeField] private string _bgmWavPath = "";
        [SerializeField] private string _rawVocalWavPath = "";
        [SerializeField] private bool _cleanVocal = true;
        [SerializeField] private bool _highQualitySeparation; // 분리/정제 품질↑(느림)
        [SerializeField] private Profile _profile;
        [SerializeField] private GameObject _targetCharacter;
        [SerializeField] private float _minVolumeGate = 0.02f;
        [SerializeField] private float _releaseDamp = 0.35f; // 입 닫힘/잡음 하강 감쇠(0=끔)
        [SerializeField] private float _curveEpsilon = 1f; // 커브 간소화 허용 오차(모프 단위)
        [SerializeField] private bool _autoVolumeNorm = true;  // 클립 p95 기준 음량 정규화
        [SerializeField] private float _volumeLift = 0.7f;     // 정규화 후 지수(조용한 발성 부양)
        [SerializeField] private bool _channelSmoothing = true; // 개폐/전이 채널 스무딩
        [SerializeField] private float _openSmoothMs = 50f;      // 입 열림 시상수(ms)
        [SerializeField] private float _closeSmoothMs = 130f;    // 입 닫힘 시상수(ms)
        [SerializeField] private float _transitionSmoothMs = 80f; // 모음 전이 시상수(ms)
        [SerializeField] private bool _holdVowelWhileVoiced = true; // 발성 중 무판정 구간 모음 유지
        [SerializeField] private bool _useWav2VecPhonemes; // DL 음소 분석 경로
        [SerializeField] private Wav2VecPhonemeExtractor.PhonemeLanguage _phonemeLanguage;
        [SerializeField] private string _lyricsPath = ""; // 가사 텍스트(강제 정렬, 선택)
        [SerializeField] private string _lyricsTitle = "";  // 가사 검색용 곡명(비우면 파일명)
        [SerializeField] private string _lyricsArtist = ""; // 가사 검색용 아티스트(선택)
        private Task<(bool ok, LyricsFetcher.Candidate candidate, string error)> _lyricsFetching;
        private LyricsFetcher.Candidate _lyricsCandidate; // 승인 대기 중인 수집 후보
        [SerializeField] private bool _wpeDereverb; // 정제 체인의 디리버브를 WPE로 교체
        [SerializeField] private AnimationClip _previewClip;
        [SerializeField] private bool _previewWithAudio = true;

        private Task<VocalStemSeparator.Result> _separating;
        private Task<VocalStemSeparator.Result> _cleaning;
        // 분리 중 사용자가 필드를 편집해도 완료 처리가 시작 시점 값을 보게 스냅샷한다.
        private string _sepSourcePath;
        private VocalStemSeparator.Engine _sepEngine;
        private string _sepEnsemblePreset = "";
        private bool _sepCleanVocal;
        private bool _sepHighQuality;
        private bool _sepWpe;
        // 정제 체인은 분리 완료 콜백에서 시작되므로 출력 폴더/python 경로도 함께 스냅샷한다
        // — 분리 중 UI 편집으로 정제 산출물이 다른 폴더에 생기는 것을 막는다.
        private string _sepOutputDir;
        private string _sepPythonPath;
        private Task<(bool ok, string error)> _extracting;
        private string _extractCsvPath;
        private string _extractWavPath; // 추출 시작 시점의 보컬 경로 스냅샷
        private string _extractOutputDir;
        private string _cleanStage = ""; // 정제 체인 현재 패스 라벨
        private Task<PythonEnvProvisioner.Result> _provisioning;
        private System.Threading.CancellationTokenSource _cts;
        // 창 닫힘·도메인 리로드가 시작됐는지 — 참이면 진행 중 서버 작업의 취소는
        // 서버에 통지하지 않고 조용히 끊는다(서버에서는 계속 실행되어 재부착된다).
        private bool _shuttingDown;
        private bool _separateAfterProvision;
        private bool _previewWasPlaying;
        private string _message = "";
        private MessageType _messageType = MessageType.Info;
        private float _sepProgress; // 분리 진행률 0~1 (워커 스레드에서 갱신)
        // 이전 도메인이 남긴 고아 프로세스 감시 — Task는 소실돼도 프로세스는 살아 있을 수 있다.
        private System.Diagnostics.Process _orphanSepProc;
        private VocalOrphanedProcessGuard.Entry _orphanSepEntry;
        private System.Diagnostics.Process _orphanCleanProc;

        /// <summary>프로젝트 루트 — Assets의 부모.</summary>
        private static string ProjectRoot =>
            Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        [MenuItem("Tools/FBXImporter/보컬 립싱크")]
        private static void Open()
        {
            GetWindow<VocalLipSyncWindow>("보컬 립싱크");
        }

        private void OnEnable()
        {
            if (string.IsNullOrEmpty(_pythonPath))
            {
                // 프로비저닝된 venv가 이미 있으면 그걸 우선 쓴다.
                string venvPy = PythonEnvProvisioner.VenvPythonPath(
                    PythonEnvProvisioner.VenvDir(ProjectRoot));
                _pythonPath = File.Exists(venvPy)
                    ? venvPy
                    : VocalStemSeparator.FindPython() ?? "";
            }
            if (_profile == null)
            {
                _profile = AssetDatabase.LoadAssetAtPath<Profile>(DefaultProfilePath);
            }
            WatchOrphanedProcesses();
            _shuttingDown = false;
            ResumeServerJobs();
        }

        /// <summary>도메인 리로드·창 재오픈으로 끊긴 서버 작업의 폴링을 재개한다.
        /// 서버가 작업을 소유하므로 리로드 중에도 처리는 계속된다 —
        /// 여기서는 상태 폴링 Task만 다시 만들어 완료·채택 경로로 연결한다.</summary>
        private void ResumeServerJobs()
        {
            if (_cts == null || _cts.IsCancellationRequested)
            {
                RenewCts();
            }
            string jobId = ServerJobTracker.PendingJobId("separate");
            if (jobId != null && _separating == null)
            {
                // 컨텍스트 `입력|출력dir|engine|cleanVocal|wpe|hq` — 분리 완료 후
                // 정제 체인으로 이어지는 판단이 스냅샷에 달려 있어 전부 복원한다.
                string[] ctx = ServerJobTracker.PendingContext("separate").Split('|');
                if (ctx.Length > 0 && !string.IsNullOrEmpty(ctx[0]))
                {
                    _sepSourcePath = ctx[0];
                }
                if (ctx.Length > 1 && !string.IsNullOrEmpty(ctx[1]))
                {
                    _sepOutputDir = ctx[1];
                }
                if (ctx.Length > 2)
                {
                    _sepEngine = ctx[2] == "demucs"
                        ? VocalStemSeparator.Engine.Demucs
                        : VocalStemSeparator.Engine.AudioSeparator;
                }
                if (ctx.Length > 3)
                {
                    _sepCleanVocal = ctx[3] == "1";
                }
                if (ctx.Length > 4)
                {
                    _sepWpe = ctx[4] == "1";
                }
                if (ctx.Length > 5)
                {
                    _sepHighQuality = ctx[5] == "1";
                }
                if (ctx.Length > 6)
                {
                    _sepEnsemblePreset = ctx[6];
                }
                _sepPythonPath = _pythonPath;
                _separating = LipSyncServerClient.ResumeSeparateAsync(
                    jobId, _cts.Token, p => _sepProgress = p,
                    () => !_shuttingDown);
                SetMessage("진행 중이던 서버 분리 작업에 다시 연결했습니다.", MessageType.Info);
            }
            jobId = ServerJobTracker.PendingJobId("clean");
            if (jobId != null && _cleaning == null)
            {
                string[] ctx = ServerJobTracker.PendingContext("clean").Split('|');
                if (ctx.Length > 0 && !string.IsNullOrEmpty(ctx[0]))
                {
                    _rawVocalWavPath = ctx[0];
                }
                if (ctx.Length > 1 && !string.IsNullOrEmpty(ctx[1]))
                {
                    _sepOutputDir = ctx[1];
                }
                _cleaning = LipSyncServerClient.ResumeCleanAsync(
                    jobId, ServerJobTracker.PendingContext("clean"), _cts.Token,
                    p => _sepProgress = p, s => _cleanStage = s,
                    () => !_shuttingDown);
                SetMessage("진행 중이던 서버 정제 작업에 다시 연결했습니다.", MessageType.Info);
            }
            jobId = ServerJobTracker.PendingJobId("phoneme");
            if (jobId != null && _extracting == null)
            {
                // 컨텍스트 `입력wav|출력csv` — 베이크에 쓰는 스냅샷을 함께 복원한다.
                string[] ctx = ServerJobTracker.PendingContext("phoneme").Split('|');
                if (ctx.Length > 1 && !string.IsNullOrEmpty(ctx[0]))
                {
                    _extractWavPath = ctx[0];
                    _extractCsvPath = ctx[1];
                    _extractOutputDir = Path.GetDirectoryName(_extractCsvPath);
                }
                _extracting = LipSyncServerClient.ResumePhonemeAsync(
                    jobId, _extractCsvPath, _cts.Token, p => _sepProgress = p,
                    () => !_shuttingDown);
                SetMessage("진행 중이던 서버 음소 추출에 다시 연결했습니다.", MessageType.Info);
            }
            jobId = ServerJobTracker.PendingJobId("lyrics");
            if (jobId != null && _lyricsFetching == null)
            {
                _lyricsFetching = LipSyncServerClient.ResumeLyricsAsync(
                    jobId, ServerJobTracker.PendingContext("lyrics"), _cts.Token,
                    () => !_shuttingDown);
                SetMessage("진행 중이던 서버 가사 수집에 다시 연결했습니다.", MessageType.Info);
            }
        }

        /// <summary>재컴파일·창 닫힘으로 관리 Task가 소실된 뒤에도 외부 프로세스는
        /// 계속 돌 수 있다 — 마커에 같은 작업의 생존 프로세스가 있으면
        /// 중복 실행 대신 완료 폴링을 붙여 채택 경로로 연결한다.</summary>
        private void WatchOrphanedProcesses()
        {
            if (string.IsNullOrEmpty(_vocalWavPath)
                && !string.IsNullOrEmpty(_rawVocalWavPath)
                && VocalOrphanedProcessGuard.TryFindLive(
                    "clean", Path.GetFullPath(_rawVocalWavPath),
                    out VocalOrphanedProcessGuard.Entry cleanOrphan))
            {
                _orphanCleanProc?.Dispose();
                VocalOrphanedProcessGuard.TryAttach(
                    cleanOrphan.Pid, cleanOrphan.StartedUtc, out _orphanCleanProc);
            }
            if (!string.IsNullOrEmpty(_sourceAudioPath)
                && VocalOrphanedProcessGuard.TryFindLive(
                    "separate", Path.GetFullPath(_sourceAudioPath),
                    out VocalOrphanedProcessGuard.Entry sepOrphan)
                && VocalOrphanedProcessGuard.TryAttach(
                    sepOrphan.Pid, sepOrphan.StartedUtc, out _orphanSepProc))
            {
                _orphanSepEntry = sepOrphan;
            }
        }

        private void OnDisable()
        {
            _shuttingDown = true; // 이 취소는 리로드용 — 서버 작업에는 통지하지 않는다.
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null; // 재비활성화 시 disposed CTS의 Cancel이 ObjectDisposedException을 던진다.
            _orphanSepProc?.Dispose();
            _orphanSepProc = null;
            _orphanSepEntry = null;
            _orphanCleanProc?.Dispose();
            _orphanCleanProc = null;
            LipSyncClipPreview.Stop();
            StemAudioPreview.Stop();
            EditorUtility.ClearProgressBar();
        }

        private void Update()
        {
            if (_provisioning != null && _provisioning.IsCompleted)
            {
                bool cancelled = _provisioning.IsCanceled;
                PythonEnvProvisioner.Result prov = cancelled || _provisioning.IsFaulted
                    ? new PythonEnvProvisioner.Result
                    {
                        error = cancelled
                            ? "사용자가 취소했습니다."
                            : _provisioning.Exception?.GetBaseException().Message
                    }
                    : _provisioning.Result;
                _provisioning = null;
                bool runSeparate = _separateAfterProvision;
                _separateAfterProvision = false;
                EditorUtility.ClearProgressBar();
                if (prov.success)
                {
                    _pythonPath = prov.pythonExe;
                    SetMessage(prov.reused
                        ? "Python 환경 확인 — 기존 venv 재사용"
                        : "Python 환경 설치 완료 — " + prov.venvDir, MessageType.Info);
                    if (runSeparate)
                    {
                        StartSeparation();
                    }
                }
                else if (cancelled)
                {
                    SetMessage("Python 환경 준비가 취소됐습니다.", MessageType.Info);
                }
                else
                {
                    SetMessage("Python 환경 준비 실패: " + prov.error, MessageType.Error);
                }
            }
            if (_separating != null && _separating.IsCompleted)
            {
                bool cancelled = _separating.IsCanceled;
                VocalStemSeparator.Result result = cancelled || _separating.IsFaulted
                    ? new VocalStemSeparator.Result
                    {
                        error = cancelled
                            ? "사용자가 취소했습니다."
                            : _separating.Exception?.GetBaseException().Message
                    }
                    : _separating.Result;
                _separating = null;
                _sepProgress = 0f;
                EditorUtility.ClearProgressBar();
                if (result.success)
                {
                    _bgmWavPath = result.instrumentalPath ?? "";
                    // 정제 체인은 audio-separator 전용 — demucs 보컬에 걸면 확정 실패한다.
                    // 분리 중 편집된 값이 아니라 시작 시점 스냅샷으로 판단한다.
                    if (_sepCleanVocal && _sepEngine == VocalStemSeparator.Engine.AudioSeparator)
                    {
                        _rawVocalWavPath = result.vocalPath;
                        StartCleanup();
                    }
                    else
                    {
                        _vocalWavPath = result.vocalPath;
                        _rawVocalWavPath = "";
                        SetMessage($"분리 완료 — 보컬: {Path.GetFileName(_vocalWavPath)}", MessageType.Info);
                    }
                }
                else if (cancelled)
                {
                    SetMessage("분리가 취소됐습니다.", MessageType.Info);
                }
                else
                {
                    SetMessage("분리 실패: " + result.error, MessageType.Error);
                }
            }
            if (_cleaning != null && _cleaning.IsCompleted)
            {
                bool cancelled = _cleaning.IsCanceled;
                VocalStemSeparator.Result result = cancelled || _cleaning.IsFaulted
                    ? new VocalStemSeparator.Result
                    {
                        error = cancelled
                            ? "사용자가 취소했습니다."
                            : _cleaning.Exception?.GetBaseException().Message
                    }
                    : _cleaning.Result;
                _cleaning = null;
                _sepProgress = 0f;
                EditorUtility.ClearProgressBar();
                if (result.success)
                {
                    _vocalWavPath = result.vocalPath;
                    foreach (string warning in result.warnings)
                    {
                        UnityEngine.Debug.LogWarning("[보컬 정제] " + warning);
                    }
                    string suffix = result.warnings.Count > 0
                        ? $" (주의 {result.warnings.Count}건 — 콘솔 확인)"
                        : "";
                    SetMessage($"정제 완료 — 분석용 보컬: {Path.GetFileName(_vocalWavPath)}{suffix}", MessageType.Info);
                }
                else if (cancelled)
                {
                    // 취소해도 원본 보컬로 베이크할 수 있게 복원한다.
                    _vocalWavPath = _rawVocalWavPath;
                    _cleanStage = "";
                    SetMessage("보컬 정제가 취소됐습니다.", MessageType.Info);
                }
                else
                {
                    // 정제 실패 시 원본 보컬로라도 진행할 수 있게 폴백한다.
                    _vocalWavPath = _rawVocalWavPath;
                    SetMessage("정제 실패(원본 보컬로 대체): " + result.error, MessageType.Warning);
                }
            }
            if (_lyricsFetching != null && _lyricsFetching.IsCompleted)
            {
                bool cancelled = _lyricsFetching.IsCanceled;
                (bool ok, LyricsFetcher.Candidate candidate, string error) fetch =
                    (!cancelled && !_lyricsFetching.IsFaulted)
                        ? _lyricsFetching.Result
                        : (false, null,
                            cancelled
                                ? "가사 검색이 취소됐습니다."
                                : _lyricsFetching.Exception?.GetBaseException().Message);
                _lyricsFetching = null;
                if (fetch.ok)
                {
                    _lyricsCandidate = fetch.candidate;
                    SetMessage("가사 후보를 찾았습니다 — 내용 확인 후 적용하세요.",
                        MessageType.Info);
                }
                else
                {
                    SetMessage("가사 자동 검색 실패: " + fetch.error,
                        MessageType.Warning);
                }
            }
            if (_extracting != null && _extracting.IsCompleted)
            {
                bool cancelled = _extracting.IsCanceled;
                string extractError = null;
                if (!cancelled)
                {
                    extractError = _extracting.IsFaulted
                        ? _extracting.Exception?.GetBaseException().Message
                        : (_extracting.Result.ok ? null : _extracting.Result.error);
                }
                _extracting = null;
                _sepProgress = 0f;
                EditorUtility.ClearProgressBar();
                if (cancelled)
                {
                    SetMessage("음소 추출이 취소됐습니다.", MessageType.Info);
                }
                else if (extractError != null)
                {
                    SetMessage(extractError, MessageType.Error);
                }
                else
                {
                    FinishWav2VecBake();
                }
            }
            // 고아 프로세스 완료 폴링 — Task가 소실돼도 프로세스 종료를 감지해 결과를 채택한다.
            if (_orphanCleanProc != null && !IsOrphanRunning(_orphanCleanProc))
            {
                _orphanCleanProc.Dispose();
                _orphanCleanProc = null;
                if (string.IsNullOrEmpty(_vocalWavPath) && TryAdoptCleanedVocal())
                {
                    SetMessage("이전 정제 프로세스 완료 — 결과를 채택했습니다.", MessageType.Info);
                }
                else
                {
                    SetMessage("이전 정제 프로세스가 종료됐으나 산출물을 찾지 못했습니다.",
                        MessageType.Warning);
                }
            }
            if (_orphanSepProc != null && !IsOrphanRunning(_orphanSepProc))
            {
                _orphanSepProc.Dispose();
                _orphanSepProc = null;
                TryAdoptSeparated();
            }
            // 미리듣기가 자연 종료하면 버튼 라벨을 "듣기"로 되돌린다.
            if (StemAudioPreview.ClearIfFinished())
            {
                Repaint();
            }
            // 재생 중엔 진행바가 따라가도록 매 프레임 다시 그린다.
            if (StemAudioPreview.PlayingPath != null && StemAudioPreview.IsPlaying())
            {
                Repaint();
            }
            // 클립 미리보기: 진행 바 갱신 + 끝까지 재생돼 자동 정지되면 음성도 정리한다.
            bool previewPlaying = LipSyncClipPreview.IsPlaying;
            if (previewPlaying)
            {
                Repaint();
            }
            if (_previewWasPlaying && !previewPlaying)
            {
                StemAudioPreview.Stop();
                Repaint();
            }
            _previewWasPlaying = previewPlaying;
            // 분리·정제·음소 추출 중엔 진행률 바 갱신을 위해 매 프레임 다시 그린다.
            if (_separating != null || _cleaning != null || _extracting != null)
            {
                Repaint();
                string title = _separating != null ? "보컬 분리"
                    : _cleaning != null ? "보컬 정제" : "음소 추출";
                string stage = _separating != null
                    ? (_sepProgress > 0f ? "오디오 스템 분리 중…" : "모델 로딩/입력 분석 중…")
                    : _cleaning != null
                    ? (string.IsNullOrEmpty(_cleanStage) ? "보컬 정제 중…" : _cleanStage + " 중…")
                    : (_sepProgress > 0f ? "wav2vec2 음소 분석 중…" : "모델 다운로드/로딩 중…");
                EditorUtility.DisplayProgressBar(title, stage,
                    _sepProgress > 0f ? _sepProgress : 0.05f);
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("1. 음원 → 보컬/BGM 분리", EditorStyles.boldLabel);
            DrawPathRow("원본 음원", ref _sourceAudioPath, "mp3/wav/flac/m4a 선택",
                "wav;mp3;flac;m4a;ogg", preview: true);
            // 듣기 출력 장치 — 기본 장치와 실제로 듣는 장치가 다르면 소리가 안 들린다.
            string[] devices = StemAudioPreview.GetOutputDeviceNames();
            if (devices.Length > 0)
            {
                // 이름 목록의 index 0은 매퍼(-1) — 표시 인덱스와 장치 번호가 1 어긋난다.
                // 저장된 장치가 제거되면 번호가 범위 밖일 수 있으니 클램프한다.
                int next = EditorGUILayout.Popup(
                    new GUIContent("출력 장치",
                        "듣기 소리가 나갈 장치. 소리가 안 나오면 실제로 듣는 장치를 선택"),
                    Mathf.Clamp(StemAudioPreview.SelectedDeviceNumber + 1,
                        0, devices.Length - 1), devices);
                if (next - 1 != StemAudioPreview.SelectedDeviceNumber)
                {
                    StemAudioPreview.SelectedDeviceNumber = next - 1;
                }
            }
            _engine = (VocalStemSeparator.Engine)EditorGUILayout.EnumPopup("분리 엔진", _engine);
            _model = EditorGUILayout.TextField("모델", _model);
            using (new EditorGUI.DisabledScope(_engine != VocalStemSeparator.Engine.AudioSeparator))
            {
                // 오타로 잘못된 프리셋명이 들어가는 걸 막기 위해 팝업으로 제한한다.
                // 직렬화된 값이 목록에 없으면(신규 프리셋 등) 그대로 보여 선택이 날아가지 않게 한다.
                _ensemblePresetOptions.Clear();
                _ensemblePresetOptions.Add(new GUIContent("(단일 모델 — 위 모델 필드)"));
                foreach (string name in EnsemblePresets)
                {
                    _ensemblePresetOptions.Add(new GUIContent(name));
                }
                int presetIndex = Array.IndexOf(EnsemblePresets, _ensemblePreset) + 1;
                if (presetIndex == 0 && !string.IsNullOrEmpty(_ensemblePreset))
                {
                    _ensemblePresetOptions.Add(new GUIContent(_ensemblePreset + " (직접 입력)"));
                    presetIndex = _ensemblePresetOptions.Count - 1;
                }
                int nextPreset = EditorGUILayout.Popup(
                    new GUIContent("앙상블 프리셋",
                        "audio-separator 내장 앙상블(vocal_clean/vocal_balanced/vocal_full/karaoke). '단일 모델'이면 위 모델 필드의 단일 ckpt를 쓴다"),
                    presetIndex, _ensemblePresetOptions.ToArray());
                if (nextPreset != presetIndex && nextPreset <= EnsemblePresets.Length)
                {
                    // 목록 밖 인덱스는 "(직접 입력)" 표시 항목 — 값 자체는 유지한다.
                    _ensemblePreset = nextPreset == 0
                        ? "" : EnsemblePresets[nextPreset - 1];
                }
                _cleanVocal = EditorGUILayout.Toggle(
                    new GUIContent("보컬 정제",
                        "원곡에서 리드 보컬만 추출(카라오케 앙상블) → 잔향/에코 제거 → 노이즈 제거. 립싱크용 리드 보컬만 남긴다"),
                    _cleanVocal);
                using (new EditorGUI.DisabledScope(!_cleanVocal))
                {
                    _wpeDereverb = EditorGUILayout.Toggle(
                        new GUIContent("WPE 디리버브",
                            "신경망 디리버브 대신 WPE(결정적 선형 예측) — 신경망이 리드 보컬을 깎는 곡에서 사용"),
                        _wpeDereverb);
                }
            }
            _highQualitySeparation = EditorGUILayout.Toggle(
                new GUIContent("고품질 분리(느림)",
                    "audio-separator: 예측 윈도 중첩 0.25→0.5. demucs: shifts 1→2. 처리 시간이 늘지만 분리 품질이 오른다"),
                _highQualitySeparation);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(
                _provisioning != null || _separating != null || _cleaning != null
                || _extracting != null))
            {
                _pythonPath = EditorGUILayout.TextField("python 경로", _pythonPath);
                if (GUILayout.Button("환경 자동 준비", GUILayout.Width(100)))
                {
                    StartProvisioning(false);
                }
            }
            EditorGUILayout.EndHorizontal();
            if (_provisioning != null)
            {
                EditorGUILayout.LabelField(
                    "python venv 생성 + 패키지 설치 중(최초 수 분 소요)...",
                    EditorStyles.miniLabel);
            }
            EditorGUILayout.BeginHorizontal();
            _outputDir = EditorGUILayout.TextField("출력 폴더", _outputDir);
            if (GUILayout.Button("...", GUILayout.Width(30)))
            {
                string picked = EditorUtility.OpenFolderPanel("출력 폴더", _outputDir, "");
                if (!string.IsNullOrEmpty(picked)) _outputDir = picked;
            }
            EditorGUILayout.EndHorizontal();

            using (new EditorGUI.DisabledScope(
                _separating != null || _cleaning != null || _provisioning != null
                || _extracting != null))
            {
                if (GUILayout.Button("보컬/BGM 분리"))
                {
                    StartSeparation();
                }
            }
            if (_separating != null || _cleaning != null || _provisioning != null
                || _extracting != null)
            {
                if (GUILayout.Button("취소"))
                {
                    _cts?.Cancel();
                }
            }
            if (_separating != null || _cleaning != null || _extracting != null)
            {
                // tqdm 퍼센트가 아직 안 잡히면 준비 단계로 표시한다.
                Rect rect = EditorGUILayout.GetControlRect(false, 18f);
                float shown = _sepProgress > 0f
                    ? _sepProgress
                    : Mathf.PingPong((float)EditorApplication.timeSinceStartup * 0.3f, 1f);
                string label = _separating != null
                    ? (_sepProgress > 0f
                        ? $"분리 중… {(_sepProgress * 100f):F0}%"
                        : "분리 준비 중…(모델 로딩/입력 분석)")
                    : _cleaning != null
                    ? (_sepProgress > 0f
                        ? $"{_cleanStage} 중… {(_sepProgress * 100f):F0}%"
                        : "정제 준비 중…(모델 로딩)")
                    : (_sepProgress > 0f
                        ? $"음소 추출 중… {(_sepProgress * 100f):F0}%"
                        : "음소 추출 준비 중…(모델 다운로드/로딩)");
                EditorGUI.ProgressBar(rect, shown, label);
            }

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("2. 보컬 → 립싱크 클립 베이크", EditorStyles.boldLabel);
            DrawPathRow("보컬 WAV", ref _vocalWavPath, "분리된 보컬 wav 선택", "wav",
                preview: true);
            if (!string.IsNullOrEmpty(_rawVocalWavPath))
            {
                DrawPathRow("정제 전 보컬", ref _rawVocalWavPath, "정제 전 보컬 wav", "wav",
                    preview: true);
            }
            // 정제 Task는 비직렬화라 창 닫힘/도메인 리로드로 소실되면
            // 정제 전 보컬만 남고 보컬 WAV가 영구히 빈 상태로 고착된다 — 복구 경로를 둔다.
            if (IsOrphanRunning(_orphanCleanProc))
            {
                EditorGUILayout.HelpBox(
                    "이전 정제 프로세스가 계속 실행 중입니다 — 완료되면 결과를 확인합니다.",
                    MessageType.Info);
            }
            else if (string.IsNullOrEmpty(_vocalWavPath)
                && !string.IsNullOrEmpty(_rawVocalWavPath)
                && _cleaning == null && _separating == null
                && _provisioning == null && _extracting == null)
            {
                EditorGUILayout.HelpBox(
                    "보컬 정제가 완료되지 않았습니다(창 닫힘/재컴파일로 중단).", MessageType.Warning);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("정제 결과 채택/재시도"))
                {
                    if (!TryAdoptCleanedVocal() && !TryWatchLiveOrphan())
                    {
                        StartCleanup();
                    }
                }
                if (GUILayout.Button("정제 전 보컬 사용"))
                {
                    _vocalWavPath = _rawVocalWavPath;
                }
                EditorGUILayout.EndHorizontal();
            }
            _profile = (Profile)EditorGUILayout.ObjectField("uLipSync 프로필", _profile, typeof(Profile), false);
            EditorGUILayout.BeginHorizontal();
            _targetCharacter = (GameObject)EditorGUILayout.ObjectField(
                "대상 캐릭터", _targetCharacter, typeof(GameObject), true);
            if (GUILayout.Button("활성 캐릭터", GUILayout.Width(80)))
            {
                FBXMotionPipeline pipeline = CharacterLibraryCoordinator.Current?.BoundPipeline;
                if (pipeline != null && pipeline.targetCharacter != null)
                {
                    _targetCharacter = pipeline.targetCharacter;
                }
            }
            EditorGUILayout.EndHorizontal();
            _minVolumeGate = EditorGUILayout.Slider("무음 게이트", _minVolumeGate, 0f, 0.2f);
            using (new EditorGUI.DisabledScope(_channelSmoothing))
            {
                _releaseDamp = EditorGUILayout.Slider(
                    new GUIContent("감쇄(노이즈/여운)",
                        "입 닫힘 하강 감쇠 — 개폐/전이 스무딩이 켜진 동안은 적용되지 않는다"),
                    _releaseDamp, 0f, 0.95f);
            }
            _curveEpsilon = EditorGUILayout.Slider(
                new GUIContent("커브 간소화",
                    "허용 오차(모프 단위) 이내의 중간 키프레임을 제거해 .anim 크기와 미세 떨림을 줄인다. 0=끔"),
                _curveEpsilon, 0f, 5f);
            _autoVolumeNorm = EditorGUILayout.ToggleLeft(
                new GUIContent("음량 자동 정규화",
                    "이 클립의 p95를 완전 개구 기준으로 정규화 — 조용한 곡·조용한 구간도 입이 반응한다"),
                _autoVolumeNorm);
            using (new EditorGUI.DisabledScope(!_autoVolumeNorm))
            {
                _volumeLift = EditorGUILayout.Slider(
                    new GUIContent("음량 부양",
                        "정규화 후 지수 — 1 미만이면 조용한 발성 구간의 개구를 키운다(무음은 그대로 닫힘)"),
                    _volumeLift, 0.3f, 1.5f);
            }
            _channelSmoothing = EditorGUILayout.ToggleLeft(
                new GUIContent("개폐/전이 스무딩",
                    "입 열림·닫힘·모음 전이를 발음 속도에 맞춰 스무딩 — 프레임 단위 스냅을 제거한다"),
                _channelSmoothing);
            using (new EditorGUI.DisabledScope(!_channelSmoothing))
            {
                _openSmoothMs = EditorGUILayout.Slider("열림(ms)", _openSmoothMs, 0f, 300f);
                _closeSmoothMs = EditorGUILayout.Slider("닫힘(ms)", _closeSmoothMs, 0f, 500f);
                _transitionSmoothMs = EditorGUILayout.Slider("모음 전이(ms)", _transitionSmoothMs, 0f, 300f);
            }
            _holdVowelWhileVoiced = EditorGUILayout.ToggleLeft(
                new GUIContent("무판정 구간 모음 유지",
                    "발성 중 모음비율이 모두 0인 구간에서 마지막 모음 형태를 유지 — " +
                    "wav2vec2가 1프레임 펄스로 출력하는 데이터의 파닥거림을 막는다"),
                _holdVowelWhileVoiced);
            _useWav2VecPhonemes = EditorGUILayout.ToggleLeft(
                "wav2vec2 음소 분석 사용(코러스 잔류에 강함, uLipSync 대신)",
                _useWav2VecPhonemes);
            if (_useWav2VecPhonemes)
            {
                _phonemeLanguage = (Wav2VecPhonemeExtractor.PhonemeLanguage)
                    EditorGUILayout.EnumPopup(
                        new GUIContent("음소 언어",
                            "보컬 가사 언어 — 언어별 wav2vec2 모델을 사용한다(첫 실행 시 모델 다운로드)"),
                        _phonemeLanguage);
                DrawPathRow("가사(선택)", ref _lyricsPath,
                    "가사 텍스트/lrc 파일 — 있으면 강제 정렬로 음소 오류 제거 "
                    + "(일본어:가나, 한국어:한글, 영어:IPA 표기)", "txt,lrc");
                EditorGUILayout.BeginHorizontal();
                _lyricsTitle = EditorGUILayout.TextField(
                    new GUIContent("곡명", "가사 검색용 — 비우면 원곡 파일명 사용"),
                    _lyricsTitle);
                _lyricsArtist = EditorGUILayout.TextField(
                    new GUIContent("아티스트", "가사 검색용(선택) — 매칭 정확도↑"),
                    _lyricsArtist);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(
                    _lyricsFetching != null
                    || (string.IsNullOrEmpty(_sourceAudioPath)
                        && string.IsNullOrEmpty(_vocalWavPath))))
                {
                    if (GUILayout.Button("가사 자동 검색"))
                    {
                        StartLyricsFetch();
                    }
                }
                if (_lyricsFetching != null)
                {
                    GUILayout.Label("검색 중…", GUILayout.Width(70));
                }
                EditorGUILayout.EndHorizontal();
                // 자동 매칭은 오탐 위험이 있어 사용자 승인 후에만 적용한다.
                if (_lyricsCandidate != null)
                {
                    EditorGUILayout.HelpBox(
                        $"[{_lyricsCandidate.source}] {_lyricsCandidate.title}"
                        + $" / {_lyricsCandidate.artist}"
                        + $" (점수 {_lyricsCandidate.score:F2}"
                        + (_lyricsCandidate.timedLines > 0
                            ? $", 싱크 {_lyricsCandidate.timedLines}줄" : "")
                        + ")\n" + _lyricsCandidate.preview,
                        MessageType.None);
                    EditorGUILayout.BeginHorizontal();
                    if (GUILayout.Button("이 가사 적용"))
                    {
                        _lyricsPath = _lyricsCandidate.path;
                        _lyricsCandidate = null;
                        SetMessage("가사 적용: " + Path.GetFileName(_lyricsPath),
                            MessageType.Info);
                    }
                    if (GUILayout.Button("무시"))
                    {
                        _lyricsCandidate = null;
                    }
                    EditorGUILayout.EndHorizontal();
                }
            }

            using (new EditorGUI.DisabledScope(
                _separating != null || _cleaning != null || _extracting != null
                || _provisioning != null || _lyricsFetching != null))
            {
                if (GUILayout.Button("립싱크 베이크 + 클립 저장"))
                {
                    Bake();
                }
            }

            EditorGUILayout.Space(8);
            DrawPathRow("녹화용 BGM", ref _bgmWavPath, "분리된 BGM wav 선택", "wav",
                preview: true);

            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField("3. 클립 재생 테스트", EditorStyles.boldLabel);
            _previewClip = (AnimationClip)EditorGUILayout.ObjectField(
                "립싱크 클립", _previewClip, typeof(AnimationClip), false);
            _previewWithAudio = EditorGUILayout.Toggle("보컬 동시 재생", _previewWithAudio);
            bool previewPlaying = LipSyncClipPreview.IsPlaying;
            using (new EditorGUI.DisabledScope(
                !previewPlaying && (_previewClip == null || _targetCharacter == null
                    || EditorApplication.isPlaying)))
            {
                if (GUILayout.Button(previewPlaying ? "정지" : "캐릭터에 재생"))
                {
                    if (previewPlaying)
                    {
                        StopClipPreview();
                    }
                    else
                    {
                        StartClipPreview();
                    }
                    previewPlaying = LipSyncClipPreview.IsPlaying; // 정지 후 stale 상태로 접근 방지
                }
            }
            if (previewPlaying && LipSyncClipPreview.Clip != null)
            {
                float len = Mathf.Max(LipSyncClipPreview.Clip.length, 0.001f);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("위치", GUILayout.Width(EditorGUIUtility.labelWidth));
                EditorGUI.BeginChangeCheck();
                float t = GUILayout.HorizontalSlider(LipSyncClipPreview.Time, 0f, len);
                if (EditorGUI.EndChangeCheck())
                {
                    LipSyncClipPreview.Seek(t);
                    // 보컬 동시 재생 중이면 같은 위치로 맞춰 입모양과 소리를 같이 확인한다.
                    if (StemAudioPreview.PlayingPath == _vocalWavPath
                        && StemAudioPreview.IsPlaying())
                    {
                        StemAudioPreview.Seek(t);
                    }
                }
                EditorGUILayout.LabelField(
                    $"{LipSyncClipPreview.Time:F1}/{len:F1}s", GUILayout.Width(95));
                EditorGUILayout.EndHorizontal();
            }

            DrawStatusLabel();
        }

        private void StartProvisioning(bool separateAfter)
        {
            if (_provisioning != null || _separating != null || _cleaning != null
                || _extracting != null || _lyricsFetching != null)
            {
                return; // 진행 중 재진입 — 실행 중 Task의 CTS 폐기·동시 설치 방지
            }
            _separateAfterProvision = separateAfter;
            RenewCts();
            _provisioning = PythonEnvProvisioner.EnsureReadyAsync(
                ProjectRoot, _engine, _cts.Token);
            EditorUtility.DisplayProgressBar("Python 환경 준비",
                "venv 생성/패키지 설치 중(최초 수 분 소요)...", 0.3f);
            SetMessage("Python 환경 준비 중...", MessageType.Info);
        }

        private void RenewCts()
        {
            _cts?.Dispose();
            _cts = new System.Threading.CancellationTokenSource();
        }

        private void StartSeparation()
        {
            // 실행 중 Task의 CTS를 RenewCts가 폐기하므로 동시 실행은 차단한다.
            if (_provisioning != null || _separating != null || _cleaning != null
                || _extracting != null || _lyricsFetching != null)
            {
                return;
            }
            if (string.IsNullOrEmpty(_sourceAudioPath) || !File.Exists(_sourceAudioPath))
            {
                SetMessage("원본 음원 파일이 없습니다.", MessageType.Error);
                return;
            }
            // 같은 원곡의 분리 프로세스가 이전 도메인에서 살아 남았으면 중복 실행하지 않는다.
            if (VocalOrphanedProcessGuard.TryFindLive(
                    "separate", Path.GetFullPath(_sourceAudioPath),
                    out VocalOrphanedProcessGuard.Entry sepOrphan)
                && VocalOrphanedProcessGuard.TryAttach(
                    sepOrphan.Pid, sepOrphan.StartedUtc, out _orphanSepProc))
            {
                _orphanSepEntry = sepOrphan;
                SetMessage($"이전 분리 프로세스가 계속 실행 중입니다(PID {sepOrphan.Pid})"
                    + " — 완료되면 자동으로 채택됩니다.", MessageType.Info);
                return;
            }
            // python 경로가 비었거나 파일이 없으면 환경 자동 준비부터 돌린다.
            if (string.IsNullOrEmpty(_pythonPath) || !File.Exists(_pythonPath))
            {
                StartProvisioning(true);
                return;
            }
            // 프로비저닝된 venv는 EnsureReady에서 이미 import 검증을 마쳤으므로
            // 메인스레드 동기 import 검사(최대 수 초 블로킹)를 생략한다.
            bool isProvisionedVenv = string.Equals(
                _pythonPath,
                PythonEnvProvisioner.VenvPythonPath(PythonEnvProvisioner.VenvDir(ProjectRoot)),
                System.StringComparison.OrdinalIgnoreCase);
            if (!isProvisionedVenv
                && !VocalStemSeparator.CheckInstalled(_engine, _pythonPath, out string installError))
            {
                // 수동 지정 python에 패키지가 없으면 프로젝트 venv를 자동 준비한다.
                SetMessage(installError + "\n→ 프로젝트 venv를 자동 준비합니다.", MessageType.Warning);
                StartProvisioning(true);
                return;
            }
            Directory.CreateDirectory(_outputDir);
            // 완료/정제 연결은 시작 시점 스냅샷으로 — 실행 중 필드 편집을 무시한다.
            _sepSourcePath = _sourceAudioPath;
            _sepEngine = _engine;
            _sepEnsemblePreset = _ensemblePreset;
            _sepCleanVocal = _cleanVocal;
            _sepHighQuality = _highQualitySeparation;
            _sepWpe = _wpeDereverb;
            _sepOutputDir = _outputDir;
            _sepPythonPath = _pythonPath;
            RenewCts();
            _sepProgress = 0f;
            _separating = SeparatePreferServerAsync();
            EditorUtility.DisplayProgressBar("보컬 분리", "오디오 스템 분리 중(수 분 소요)...", 0.5f);
            SetMessage("분리 실행 중...", MessageType.Info);
        }

        /// <summary>같은 정제 작업의 고아 프로세스가 살아 있으면 감시를 붙이고 true —
        /// 재시도가 프로세스를 중복 실행해 같은 출력을 동시에 쓰는 것을 막는다.</summary>
        private bool TryWatchLiveOrphan()
        {
            if (string.IsNullOrEmpty(_rawVocalWavPath)
                || !VocalOrphanedProcessGuard.TryFindLive(
                    "clean", Path.GetFullPath(_rawVocalWavPath),
                    out VocalOrphanedProcessGuard.Entry orphan))
            {
                return false;
            }
            _orphanCleanProc?.Dispose();
            VocalOrphanedProcessGuard.TryAttach(
                orphan.Pid, orphan.StartedUtc, out _orphanCleanProc);
            SetMessage($"이전 정제 프로세스가 계속 실행 중입니다(PID {orphan.Pid})"
                + " — 완료되면 결과를 확인합니다.", MessageType.Info);
            return true;
        }

        /// <summary>분리된 보컬에 정제 체인(디리버브→코러스 제거→디노이즈)을 돌린다.</summary>
        private void StartCleanup()
        {
            // 살아 있는 고아가 같은 출력을 쓰는 중이면 중복 실행 대신 완료 채택을 기다린다.
            if (TryWatchLiveOrphan())
            {
                return;
            }
            // 도메인 리로드/창 재오픈 후 재시도되면 스냅샷·CTS가 비어 있거나
            // 취소된 상태일 수 있으므로 현재 필드로 폴백하고 CTS는 새로 발급한다.
            if (_cts == null || _cts.IsCancellationRequested)
            {
                RenewCts();
            }
            bool resumed = _sepSourcePath == null;
            string outputDir = resumed ? _outputDir : _sepOutputDir;
            string pythonPath = resumed ? _pythonPath : _sepPythonPath;
            bool wpe = resumed ? _wpeDereverb : _sepWpe;
            bool highQuality = resumed ? _highQualitySeparation : _sepHighQuality;
            _sepProgress = 0f;
            _cleanStage = "";
            _cleaning = CleanPreferServerAsync(
                pythonPath, outputDir, wpe, highQuality, resumed);
            SetMessage("분리 완료 — 보컬 정제(잔향/코러스/노이즈) 중...", MessageType.Info);
        }

        /// <summary>가사 자동 검색 — 메타데이터는 원곡 우선, 없으면 보컬 스템 파일명을 쓴다.</summary>
        private void StartLyricsFetch()
        {
            string audio = !string.IsNullOrEmpty(_sourceAudioPath)
                && File.Exists(_sourceAudioPath)
                    ? _sourceAudioPath : _vocalWavPath;
            if (string.IsNullOrEmpty(audio) || !File.Exists(audio))
            {
                SetMessage("가사 검색에 쓸 음원 파일이 없습니다.", MessageType.Warning);
                return;
            }
            if (_cts == null || _cts.IsCancellationRequested)
            {
                RenewCts();
            }
            _lyricsCandidate = null;
            string lang = _phonemeLanguage
                == Wav2VecPhonemeExtractor.PhonemeLanguage.Korean ? "ko"
                : _phonemeLanguage == Wav2VecPhonemeExtractor.PhonemeLanguage.English
                    ? "en" : "ja";
            string outBase = Path.Combine(_outputDir,
                Path.GetFileNameWithoutExtension(audio) + "_lyrics");
            Directory.CreateDirectory(_outputDir);
            _lyricsFetching = LyricsPreferServerAsync(audio, outBase, lang);
            SetMessage("가사 검색 중(로컬 → 태그 → LRCLIB → VocaDB)…", MessageType.Info);
        }

        /// <summary>로컬 모델 서버가 살아 있으면 서버 경로, 아니면 기존 에디터
        /// 프로세스 경로로 분리한다 — 서버 경로는 리로드·에디터 종료에 무관하다.</summary>
        private async Task<VocalStemSeparator.Result> SeparatePreferServerAsync()
        {
            if (await LipSyncServerClient.IsAvailableAsync())
            {
                try
                {
                    // 컨텍스트 `입력|출력dir|engine|cleanVocal|wpe|hq|preset` — 재부착 후
                    // 정제 체인 연결에 필요한 스냅샷을 통째로 남긴다.
                    string engine = _sepEngine == VocalStemSeparator.Engine.Demucs
                        ? "demucs" : "audio_separator";
                    string resumeContext = string.Join("|",
                        Path.GetFullPath(_sepSourcePath),
                        Path.GetFullPath(_sepOutputDir), engine,
                        _sepCleanVocal ? "1" : "0", _sepWpe ? "1" : "0",
                        _sepHighQuality ? "1" : "0", _sepEnsemblePreset ?? "");
                    return await LipSyncServerClient.SeparateViaServerAsync(
                        _sepEngine, _sepSourcePath, _sepOutputDir, _model,
                        PythonEnvProvisioner.ModelsDir(ProjectRoot), _sepHighQuality,
                        _cts.Token, p => _sepProgress = p,
                        () => !_shuttingDown, resumeContext, _sepEnsemblePreset);
                }
                catch (LipSyncServerClient.SubmitRejectedException e)
                {
                    Debug.LogWarning("[LipSync] 서버 분리 제출 실패, 로컬로 전환: "
                        + e.Message);
                }
            }
            return await VocalStemSeparator.SeparateAsync(
                _sepEngine, _sepPythonPath, _sepSourcePath, _sepOutputDir, _model,
                _cts.Token, PythonEnvProvisioner.ProcessEnv(ProjectRoot),
                PythonEnvProvisioner.ModelsDir(ProjectRoot),
                p => _sepProgress = p,
                highQuality: _sepHighQuality,
                ensemblePreset: _sepEnsemblePreset);
        }

        /// <summary>정제 — 서버 우선, 실패 시 기존 로컬 체인으로 폴백한다.</summary>
        private async Task<VocalStemSeparator.Result> CleanPreferServerAsync(
            string pythonPath, string outputDir, bool wpe, bool highQuality,
            bool resumed)
        {
            if (await LipSyncServerClient.IsAvailableAsync())
            {
                try
                {
                    return await LipSyncServerClient.CleanViaServerAsync(
                        _rawVocalWavPath, outputDir, wpe,
                        PythonEnvProvisioner.ModelsDir(ProjectRoot), highQuality,
                        resumed ? _sourceAudioPath : _sepSourcePath,
                        _rawVocalWavPath,
                        _cts.Token, p => _sepProgress = p, s => _cleanStage = s,
                        () => !_shuttingDown);
                }
                catch (LipSyncServerClient.SubmitRejectedException e)
                {
                    Debug.LogWarning("[LipSync] 서버 정제 제출 실패, 로컬로 전환: "
                        + e.Message);
                }
            }
            return await VocalStemSeparator.CleanVocalAsync(
                pythonPath, _rawVocalWavPath, outputDir,
                wpe ? VocalStemSeparator.CleanupStepsWithWpe() : null,
                _cts.Token, PythonEnvProvisioner.ProcessEnv(ProjectRoot),
                PythonEnvProvisioner.ModelsDir(ProjectRoot),
                p => _sepProgress = p,
                s => _cleanStage = s,
                originalMixPath: resumed ? _sourceAudioPath : _sepSourcePath,
                salvageSourcePath: _rawVocalWavPath,
                highQuality: highQuality,
                projectRoot: ProjectRoot);
        }

        /// <summary>가사 수집 — 서버 우선, 실패 시 로컬 수집기로 폴백한다.</summary>
        private async Task<(bool ok, LyricsFetcher.Candidate candidate, string error)>
            LyricsPreferServerAsync(string audio, string outBase, string lang)
        {
            if (await LipSyncServerClient.IsAvailableAsync())
            {
                try
                {
                    return await LipSyncServerClient.LyricsViaServerAsync(
                        audio, outBase, _lyricsTitle, _lyricsArtist, lang,
                        _cts.Token, () => !_shuttingDown);
                }
                catch (LipSyncServerClient.SubmitRejectedException e)
                {
                    Debug.LogWarning("[LipSync] 서버 가사 수집 제출 실패, 로컬로 전환: "
                        + e.Message);
                }
            }
            return await LyricsFetcher.FetchAsync(
                _pythonPath, ProjectRoot, audio, outBase,
                _lyricsTitle, _lyricsArtist, lang,
                _cts.Token);
        }

        /// <summary>음소 추출 — 서버 우선, 실패 시 로컬 추출기로 폴백한다.</summary>
        private async Task<(bool ok, string error)> PhonemePreferServerAsync(string model)
        {
            if (await LipSyncServerClient.IsAvailableAsync())
            {
                try
                {
                    return await LipSyncServerClient.PhonemeViaServerAsync(
                        _extractWavPath, _extractCsvPath, model, _lyricsPath,
                        _cts.Token, p => _sepProgress = p, () => !_shuttingDown);
                }
                catch (LipSyncServerClient.SubmitRejectedException e)
                {
                    Debug.LogWarning("[LipSync] 서버 음소 추출 제출 실패, 로컬로 전환: "
                        + e.Message);
                }
            }
            return await Wav2VecPhonemeExtractor.ExtractAsync(
                _pythonPath, ProjectRoot, _extractWavPath, _extractCsvPath,
                model, PythonEnvProvisioner.ProcessEnv(ProjectRoot),
                _cts.Token, p => _sepProgress = p,
                lyricsPath: _lyricsPath);
        }

        /// <summary>고아 프로세스 핸들의 생존 여부 — 소실/권한 예외는 종료로 본다.</summary>
        private static bool IsOrphanRunning(System.Diagnostics.Process p)
        {
            try { return p != null && !p.HasExited; }
            catch (Exception) { return false; }
        }

        /// <summary>중단된 분리의 산출물이 디스크에 남아 있으면 raw 보컬로 채택한다 —
        /// 정제 채택과 달리 보컬 WAV가 아니라 정제 전 보컬로 두면
        /// 기존 복구 UI가 정제 재시도/직접 사용을 선택하게 해준다.</summary>
        private bool TryAdoptSeparated()
        {
            // 고아 마커의 Key가 실제 분리 대상 경로다 — 현재 소스와 다른 곡의 고아가
            // 종료됐을 때 현재 소스로 찾아 헛경고를 띄우지 않게 Key를 우선한다.
            string sourcePath = _orphanSepEntry != null
                && !string.IsNullOrEmpty(_orphanSepEntry.Key)
                ? _orphanSepEntry.Key : _sourceAudioPath;
            if (string.IsNullOrEmpty(sourcePath))
            {
                return false;
            }
            // 다른 곡의 고아 산출물을 현재 창 상태에 채택하면 안 된다 — 로그만 남긴다.
            bool sameSource = !string.IsNullOrEmpty(_sourceAudioPath)
                && string.Equals(Path.GetFullPath(sourcePath),
                    Path.GetFullPath(_sourceAudioPath),
                    System.StringComparison.OrdinalIgnoreCase);
            if (!sameSource)
            {
                UnityEngine.Debug.Log(
                    "[보컬 분리] 다른 원곡의 고아 분리 종료 — 채택 생략: " + sourcePath);
                return false;
            }
            string dir = _sepOutputDir ?? _outputDir;
            // Separate 본체와 동일한 FAT32/exFAT mtime 2초 보정.
            DateTime minWriteUtc = _orphanSepEntry != null
                ? _orphanSepEntry.StartedUtc.AddSeconds(-2) : DateTime.MinValue;
            VocalStemSeparator.ResolveOutputs(_engine, dir,
                Path.GetFullPath(sourcePath),
                out string vocal, out string instrumental, minWriteUtc: minWriteUtc);
            if (vocal == null)
            {
                SetMessage("이전 분리 프로세스가 종료됐으나 산출물을 찾지 못했습니다.",
                    MessageType.Warning);
                return false;
            }
            _rawVocalWavPath = vocal;
            if (!string.IsNullOrEmpty(instrumental))
            {
                _bgmWavPath = instrumental;
            }
            SetMessage($"이전 분리 프로세스 완료 — 보컬 채택: {Path.GetFileName(vocal)}",
                MessageType.Info);
            return true;
        }

        /// <summary>중단된 정제의 최종 산출물(_vocal_lead/_vocal_clean)이 디스크에 남아 있으면 채택한다.</summary>
        private bool TryAdoptCleanedVocal()
        {
            if (string.IsNullOrEmpty(_rawVocalWavPath) || !File.Exists(_rawVocalWavPath))
            {
                return false;
            }
            string baseName = Path.GetFileNameWithoutExtension(_rawVocalWavPath);
            if (baseName.Length > 60)
            {
                baseName = baseName.Substring(0, 60);
            }
            string outputDir = _sepOutputDir ?? _outputDir;
            // 이전 실행/동명 곡의 낡은 산출물을 채택하지 않게 원시 보컬보다 나중에 쓰인 파일만 인정한다.
            DateTime rawWriteUtc = File.GetLastWriteTimeUtc(_rawVocalWavPath);
            foreach (string suffix in new[] { "_vocal_lead.wav", "_vocal_clean.wav" })
            {
                string candidate = Path.Combine(outputDir, baseName + suffix);
                if (File.Exists(candidate)
                    && File.GetLastWriteTimeUtc(candidate) >= rawWriteUtc)
                {
                    _vocalWavPath = candidate;
                    SetMessage($"정제 산출물 채택: {Path.GetFileName(candidate)}", MessageType.Info);
                    return true;
                }
            }
            return false;
        }

        private void Bake()
        {
            try
            {
                // 실행 중 Task의 CTS를 공유하므로 동시 실행은 차단한다.
                if (_provisioning != null || _separating != null || _cleaning != null
                    || _extracting != null || _lyricsFetching != null)
                {
                    return;
                }
                if (!File.Exists(_vocalWavPath))
                {
                    SetMessage("보컬 WAV가 없습니다.", MessageType.Error);
                    return;
                }
                // 프로필은 uLipSync 분석 경로에서만 필요하다(wav2vec2는 미사용).
                if (_profile == null && !_useWav2VecPhonemes)
                {
                    SetMessage("uLipSync 프로필을 지정하세요.", MessageType.Error);
                    return;
                }
                if (_targetCharacter == null)
                {
                    SetMessage("대상 캐릭터를 지정하세요.", MessageType.Error);
                    return;
                }

                if (_useWav2VecPhonemes)
                {
                    // wav2vec2 음소 추출은 백그라운드 — 완료되면 Update가 FinishWav2VecBake로 이어준다.
                    if (string.IsNullOrEmpty(_pythonPath) || !File.Exists(_pythonPath))
                    {
                        SetMessage("python 경로가 없습니다. 환경 준비를 먼저 실행하세요.", MessageType.Error);
                        return;
                    }
                    // 추출 중 경로 편집으로 "구 wav의 CSV + 신 wav의 이름/길이"가
                    // 섞이지 않게 시작 시점 값을 스냅샷한다.
                    _extractWavPath = _vocalWavPath;
                    _extractOutputDir = _outputDir;
                    _extractCsvPath = Path.Combine(_outputDir,
                        Path.GetFileNameWithoutExtension(_vocalWavPath) + "_phonemes.csv");
                    Directory.CreateDirectory(_outputDir);
                    RenewCts();
                    _sepProgress = 0f;
                    _extracting = PhonemePreferServerAsync(
                        Wav2VecPhonemeExtractor.ModelFor(_phonemeLanguage));
                    SetMessage("wav2vec2 음소 추출 중…(첫 실행은 모델 다운로드)", MessageType.Info);
                    return;
                }

                AudioClip vocal = WavFileReader.Load(_vocalWavPath, out string wavError);
                if (vocal == null)
                {
                    SetMessage(wavError, MessageType.Error);
                    return;
                }
                BakedData data = null;
                try
                {
                    data = VocalLipSyncBaker.BakeAnalysis(vocal, _profile);
                    FinishBake(vocal, data, _vocalWavPath, _outputDir);
                    vocal = null;
                    data = null; // FinishBake가 파괴했으므로 소유권 해제
                }
                catch
                {
                    // 예외 경로에서도 wav2vec2 경로와 동일하게 임시 객체를 정리한다.
                    if (vocal != null)
                    {
                        DestroyImmediate(vocal);
                    }
                    if (data != null)
                    {
                        DestroyImmediate(data);
                    }
                    throw;
                }
            }
            catch (System.Exception error)
            {
                SetMessage("베이크 실패: " + error.Message, MessageType.Error);
                Debug.LogException(error);
            }
        }

        /// <summary>wav2vec2 추출 완료 후 처리 — CSV를 BakedData로 변환해 베이크를 마무리한다.</summary>
        private void FinishWav2VecBake()
        {
            AudioClip vocal = null;
            BakedData data = null;
            try
            {
                vocal = WavFileReader.Load(_extractWavPath, out string wavError);
                if (vocal == null)
                {
                    SetMessage(wavError, MessageType.Error);
                    return;
                }
                data = Wav2VecPhonemeExtractor.CsvToBakedData(
                    File.ReadAllText(_extractCsvPath), vocal.length);
                FinishBake(vocal, data, _extractWavPath, _extractOutputDir);
                vocal = null;
                data = null; // FinishBake가 파괴했으므로 소유권 해제
            }
            catch (System.Exception error)
            {
                if (vocal != null)
                {
                    DestroyImmediate(vocal);
                }
                if (data != null)
                {
                    DestroyImmediate(data);
                }
                SetMessage("음소 변환/베이크 실패: " + error.Message, MessageType.Error);
                Debug.LogException(error);
            }
        }

        /// <summary>분석 결과(BakedData)를 클립으로 굽고 에셋으로 저장한다(두 분석 경로 공용).</summary>
        private void FinishBake(AudioClip vocal, BakedData data,
            string clipNameSource, string outputDir)
        {
            var warnings = new System.Collections.Generic.List<string>();
            // VRM 프록시가 없는 모델(MMD 등)은 모음 모프명을 스캔해 자동 바인딩한다.
            var tuning = new VocalLipSyncBaker.BakeTuning
            {
                autoVolumeNorm = _autoVolumeNorm,
                volumeGamma = _volumeLift,
                openMs = _openSmoothMs,
                closeMs = _closeSmoothMs,
                transitionMs = _transitionSmoothMs,
                channelSmoothing = _channelSmoothing,
                holdVowelWhileVoiced = _holdVowelWhileVoiced,
            };
            AnimationClip clip = VocalLipSyncBaker.BakeClip(
                data, _targetCharacter, _minVolumeGate, warnings, _releaseDamp,
                _curveEpsilon, tuning);
            string assetPath;
            try
            {
                clip.name = Path.GetFileNameWithoutExtension(clipNameSource) + "_lipsync";

                string saveDir = Path.Combine(outputDir, "clips");
                Directory.CreateDirectory(saveDir);
                assetPath = AssetDatabase.GenerateUniqueAssetPath(
                    Path.Combine(saveDir, clip.name + ".anim").Replace('\\', '/'));
                AssetDatabase.CreateAsset(clip, assetPath);
                AssetDatabase.SaveAssets();
            }
            catch
            {
                // CreateAsset 전에 만든 비저장 클립이 누수되지 않게 파괴한다.
                DestroyImmediate(clip);
                throw;
            }
            DestroyImmediate(vocal);
            DestroyImmediate(data);
            _previewClip = clip;

            string extra = warnings.Count > 0 ? $" (경고 {warnings.Count}건)" : "";
            SetMessage($"클립 저장: {assetPath}{extra}", MessageType.Info);
            if (warnings.Count > 0)
            {
                Debug.LogWarning("[VocalLipSync] " + string.Join("\n", warnings));
            }
        }

        private void DrawPathRow(string label, ref string path, string title,
            string extensions, bool preview = false)
        {
            EditorGUILayout.BeginHorizontal();
            path = EditorGUILayout.TextField(label, path);
            if (GUILayout.Button("...", GUILayout.Width(30)))
            {
                string picked = EditorUtility.OpenFilePanel(title, "", extensions);
                if (!string.IsNullOrEmpty(picked))
                {
                    path = picked;
                }
            }
            bool playing = false;
            if (preview)
            {
                playing = StemAudioPreview.PlayingPath == path
                    && StemAudioPreview.IsPlaying();
                if (GUILayout.Button(playing ? "정지" : "듣기", GUILayout.Width(40)))
                {
                    string error = StemAudioPreview.Toggle(path);
                    if (error != null)
                    {
                        SetMessage(error, MessageType.Warning);
                    }
                    playing = StemAudioPreview.PlayingPath == path
                        && StemAudioPreview.IsPlaying();
                }
            }
            EditorGUILayout.EndHorizontal();
            // 재생 중인 행은 드래그로 특정 구간을 바로 확인할 수 있는 진행바를 단다.
            if (playing)
            {
                float dur = Mathf.Max(StemAudioPreview.DurationSec, 0.001f);
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("", GUILayout.Width(EditorGUIUtility.labelWidth));
                // 변경 체크로 사용자 드래그일 때만 시크 — 매 프레임 재시킹 방지.
                EditorGUI.BeginChangeCheck();
                float pos = GUILayout.HorizontalSlider(
                    StemAudioPreview.PositionSec, 0f, dur);
                if (EditorGUI.EndChangeCheck())
                {
                    StemAudioPreview.Seek(pos);
                }
                EditorGUILayout.LabelField(
                    $"{StemAudioPreview.PositionSec:F1}/{dur:F1}s",
                    GUILayout.Width(95));
                EditorGUILayout.EndHorizontal();
            }
        }

        /// <summary>립싱크 클립을 에디트 모드로 캐릭터에 재생한다(AnimationMode, 정지 시 복원).</summary>
        private void StartClipPreview()
        {
            if (!LipSyncClipPreview.Start(_previewClip, _targetCharacter))
            {
                SetMessage(LipSyncClipPreview.LastError
                    ?? "다른 도구가 애니메이션 미리보기를 사용 중입니다.", MessageType.Warning);
                return;
            }
            // Toggle은 재생 중이면 '정지'로 동작하므로, 이미 같은 보컬이 흐르고 있으면 건드리지 않는다.
            bool vocalAlreadyPlaying = StemAudioPreview.PlayingPath == _vocalWavPath
                && StemAudioPreview.IsPlaying();
            if (_previewWithAudio && !vocalAlreadyPlaying
                && !string.IsNullOrEmpty(_vocalWavPath))
            {
                string error = StemAudioPreview.Toggle(_vocalWavPath);
                if (error != null)
                {
                    SetMessage(error, MessageType.Warning);
                }
            }
            SetMessage("클립 재생 중... 정지하면 원래 포즈로 복원됩니다.", MessageType.Info);
        }

        private void StopClipPreview()
        {
            LipSyncClipPreview.Stop();
            StemAudioPreview.Stop();
        }

        private void SetMessage(string message, MessageType type)
        {
            _message = message;
            _messageType = type;
            Repaint();
        }

        private void DrawStatusLabel()
        {
            if (string.IsNullOrEmpty(_message)) return;
            EditorGUILayout.HelpBox(_message, _messageType);
        }
    }
}
