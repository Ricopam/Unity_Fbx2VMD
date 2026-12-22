using FbxMotion.EditorTools;
using FbxMotion.Settings;
using UnityEditor;
using UnityEngine;

namespace FbxMotion.Settings.EditorTools
{
    [CustomEditor(typeof(RecordingSetting))]
    [CanEditMultipleObjects]
    public sealed class RecordingSettingEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            EditorDrawUtility.DrawSection("녹화");
            EditorDrawUtility.DrawProperty(serializedObject, "recordingFBXMotionPipeline", "녹화 FBXMotionPipeline");

            EditorGUILayout.Space(6f);
            EditorDrawUtility.DrawSection("설정 팝업");
            EditorDrawUtility.DrawProperty(serializedObject, "settingsPopup", "런타임 설정 팝업");
            EditorDrawUtility.DrawProperty(serializedObject, "openSettingsPopupOnStart", "시작 시 설정 팝업 열기");

            EditorGUILayout.Space(6f);
            EditorDrawUtility.DrawSection("공유 설정 파일");
            EditorDrawUtility.DrawProperty(serializedObject, "loadSharedSettingsOnAwake", "시작 시 공유 설정 로드");
            EditorDrawUtility.DrawProperty(serializedObject, "sharedSettingsFilePathOverride", "공유 설정 파일 override");
            EditorDrawUtility.DrawProperty(serializedObject, "sharedSettingsPollingIntervalSeconds", "공유 설정 polling 간격");

            serializedObject.ApplyModifiedProperties();
        }
    }
}
