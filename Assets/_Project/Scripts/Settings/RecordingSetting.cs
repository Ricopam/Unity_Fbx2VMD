using System;
using System.IO;
using Fbx2Vmd.FBXImporter;
using Fbx2Vmd.Settings;
using UnityEngine;

[DisallowMultipleComponent]
public sealed partial class RecordingSetting : MonoBehaviour
{
    private void HandlePlaybackControlsEnsureRequested(FBXVmdPipeline pipeline)
    {
        if (!showGameViewMotionControls)
        {
            return;
        }

        HumanoidMotionPlaybackControlsView.Ensure(pipeline);
    }

    private void Awake()
    {
        FBXVmdPipeline.PlaybackControlsEnsureRequested += HandlePlaybackControlsEnsureRequested;

        if (Application.isPlaying)
        {
            WriteRuntimePlayModeStateQuietly(MainRecordingSettingsState.Playing);
        }

        if (loadSharedSettingsOnAwake)
        {
            LoadSharedSettings();
        }
    }

    private void OnDestroy()
    {
        FBXVmdPipeline.PlaybackControlsEnsureRequested -= HandlePlaybackControlsEnsureRequested;

        if (Application.isPlaying)
        {
            WriteRuntimePlayModeStateQuietly(MainRecordingSettingsState.Stopped);
            if (!Application.isEditor)
            {
                MainRecordingSettingsLauncher.CloseStartedProcessQuietly();
            }
        }
    }

    private void Start()
    {
        if (MainRecordingSettingsSurfacePolicy.ShouldOpenRuntimePopupFallback(
                openSettingsPopupOnStart,
                Application.isEditor,
                Application.isBatchMode,
                MainRecordingSettingsLauncher.IsSettingsProcessRunning()))
        {
            OpenSettingsPopup();
        }
    }

    private void Update()
    {
        if (!loadSharedSettingsOnAwake)
        {
            return;
        }

        float now = Time.unscaledTime;
        if (now < nextSharedSettingsPollTime)
        {
            return;
        }

        nextSharedSettingsPollTime = now + Mathf.Max(0.1f, sharedSettingsPollingIntervalSeconds);
        PollSharedSettingsIfChanged();
        WriteMotionStateQuietly();
    }

    public void SetRecordingFBXVmdPipeline(FBXVmdPipeline fileManager)
    {
        recordingFBXVmdPipeline = fileManager;
    }

    public MainRecordingSettingsPopup EnsureSettingsPopup()
    {
        if (settingsPopup == null)
        {
            settingsPopup = MainRecordingSettingsPopupSceneResolver.EnsurePopup(this);
        }

        settingsPopup.Bind(this, recordingFBXVmdPipeline);
        return settingsPopup;
    }

    public void OpenSettingsPopup()
    {
        EnsureSettingsPopup()?.Open();
    }

    public void CloseSettingsPopup()
    {
        if (settingsPopup != null)
        {
            settingsPopup.Close();
        }
    }
}
