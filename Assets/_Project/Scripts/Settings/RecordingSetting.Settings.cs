using System;
using System.IO;
using FbxMotion.FBXImporter;
using FbxMotion.Settings;
using UnityEngine;

/// <summary>
/// 직렬화 설정 표면 — 본체에서 이관한 데이터 홀더 partial.
/// </summary>
public sealed partial class RecordingSetting
{
    [Header("녹화")]
    [InspectorName("녹화 FBXMotionPipeline")]
    [Tooltip("FBX 가져오기·재생·영상 녹화를 맡는 FBXMotionPipeline입니다.")]
    [UnityEngine.Serialization.FormerlySerializedAs("recordingFBXVmdPipeline")]
    [SerializeField] private FBXMotionPipeline recordingFBXMotionPipeline;

    [Header("설정 팝업")]
    [InspectorName("런타임 설정 팝업")]
    [Tooltip("Main·Main_Recoding 실행 중 자동으로 열 설정 팝업입니다. 비어 있으면 UI_Canvas 아래에 생성합니다.")]
    [SerializeField] private MainRecordingSettingsPopup settingsPopup;

    [InspectorName("시작 시 설정 팝업 열기")]
    [Tooltip("빌드 실행 또는 Play Mode 시작 시 설정 팝업을 자동으로 한 번 엽니다.")]
    [SerializeField] private bool openSettingsPopupOnStart = true;

    // Main 씬은 모든 조작을 설정창으로 옮겨 끔(PRD 수용 기준 1). Main_Recoding 전환 경로는 기존 동작 유지.
    [InspectorName("Game view 재생 컨트롤 표시")]
    [Tooltip("켜면 Play 중 FBX 버튼을 본떠 재생·정지·녹화 버튼과 타임라인을 Game view에 만듭니다.")]
    [SerializeField] private bool showGameViewMotionControls = true;

    [Header("공유 설정 파일")]
    [InspectorName("시작 시 공유 설정 로드")]
    [Tooltip("Play 시작 시 companion/Editor mirror가 저장한 공유 설정 파일을 읽습니다.")]
    [SerializeField] private bool loadSharedSettingsOnAwake = true;

    [InspectorName("공유 설정 파일 override")]
    [Tooltip("비워 두면 기본 공유 설정 파일 경로를 사용합니다. 테스트와 진단에서만 직접 지정합니다.")]
    [SerializeField] private string sharedSettingsFilePathOverride;

    [InspectorName("공유 설정 polling 간격")]
    [Tooltip("실행 중 공유 설정 파일의 LastWriteTimeUtc 변경을 확인하는 간격입니다.")]
    [SerializeField, Min(0.1f)] private float sharedSettingsPollingIntervalSeconds = 1f;

    public FBXMotionPipeline RecordingFBXMotionPipeline => recordingFBXMotionPipeline;
    public MainRecordingSettingsPopup SettingsPopup => settingsPopup;
    public bool OpenSettingsPopupOnStart => openSettingsPopupOnStart;
    public bool LoadSharedSettingsOnAwake => loadSharedSettingsOnAwake;
    public float SharedSettingsPollingIntervalSeconds => sharedSettingsPollingIntervalSeconds;
}
