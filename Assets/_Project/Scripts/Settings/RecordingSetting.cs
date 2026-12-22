using System;
using System.IO;
using FbxMotion.FBXImporter;
using FbxMotion.Settings;
using UnityEngine;

[DisallowMultipleComponent]
public sealed partial class RecordingSetting : MonoBehaviour
{
    private void HandlePlaybackControlsEnsureRequested(FBXMotionPipeline pipeline)
    {
        if (!showGameViewMotionControls)
        {
            return;
        }

        HumanoidMotionPlaybackControlsView.Ensure(pipeline);
    }

    private void Awake()
    {
        FBXMotionPipeline.PlaybackControlsEnsureRequested += HandlePlaybackControlsEnsureRequested;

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
        FBXMotionPipeline.PlaybackControlsEnsureRequested -= HandlePlaybackControlsEnsureRequested;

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

    public void SetRecordingFBXMotionPipeline(FBXMotionPipeline fileManager)
    {
        recordingFBXMotionPipeline = fileManager;
    }

    public MainRecordingSettingsPopup EnsureSettingsPopup()
    {
        if (settingsPopup == null)
        {
            settingsPopup = MainRecordingSettingsPopupSceneResolver.EnsurePopup(this);
        }

        settingsPopup.Bind(this, recordingFBXMotionPipeline);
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
