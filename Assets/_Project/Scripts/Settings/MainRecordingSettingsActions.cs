using System;
using FbxMotion.FBXImporter;
using UnityEngine;

namespace FbxMotion.Settings
{
    public static class MainRecordingSettingsActions
    {
        public static bool CanExecute(
            MainRecordingSettingsActionType action,
            RecordingSetting recordingSetting = null,
            FBXMotionPipeline fileManager = null)
        {
            switch (action)
            {
                case MainRecordingSettingsActionType.ImportFbx:
                    return ResolveFBXMotionPipeline(recordingSetting, fileManager) != null;
                case MainRecordingSettingsActionType.Close:
                case MainRecordingSettingsActionType.ComingSoon:
                    return true;
                default:
                    return false;
            }
        }

        public static bool Execute(
            MainRecordingSettingsActionType action,
            RecordingSetting recordingSetting = null,
            FBXMotionPipeline fileManager = null,
            Action<string> notify = null)
        {
            switch (action)
            {
                case MainRecordingSettingsActionType.ImportFbx:
                    FBXMotionPipeline resolvedFBXMotionPipeline = ResolveFBXMotionPipeline(recordingSetting, fileManager);
                    if (resolvedFBXMotionPipeline == null)
                    {
                        const string message = "FBX 가져오기 컨트롤러를 찾지 못했습니다.";
                        notify?.Invoke(message);
                        Debug.LogWarning($"[MainRecordingSettingsActions] {message}");
                        return false;
                    }

                    resolvedFBXMotionPipeline.OnClickImportButton();
                    return true;

                case MainRecordingSettingsActionType.ComingSoon:
                    notify?.Invoke("아직 연결되지 않은 기능입니다.");
                    return false;

                case MainRecordingSettingsActionType.Close:
                    return true;

                default:
                    return false;
            }
        }

        public static MainRecordingSettingsActionResult ApplySharedSettings(
            MainRecordingSettingsDocument document,
            RecordingSetting recordingSetting,
            FBXMotionPipeline fileManager = null,
            bool startFbxImport = true)
        {
            if (document == null)
            {
                return MainRecordingSettingsActionResult.Failure("공유 설정 문서가 비어 있습니다.");
            }

            if (recordingSetting != null)
            {
                return recordingSetting.ApplySharedSettingsDocument(
                    document,
                    fileManager,
                    startFbxImport);
            }

            if (!string.IsNullOrWhiteSpace(document.fbxPath) && fileManager == null)
            {
                return MainRecordingSettingsActionResult.Failure("FBX 설정을 적용할 FBXMotionPipeline를 찾지 못했습니다.");
            }

            return MainRecordingSettingsActionResult.Success("공유 설정을 적용했습니다.");
        }

        public static FBXMotionPipeline ResolveFBXMotionPipeline(
            RecordingSetting recordingSetting = null,
            FBXMotionPipeline fileManager = null)
        {
            return fileManager ?? recordingSetting?.RecordingFBXMotionPipeline;
        }
    }
}
