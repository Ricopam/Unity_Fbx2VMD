using FbxMotion.Settings;
using UnityEditor;

namespace FbxMotion.Settings.EditorTools
{
    internal static class RecordingSettingSceneConfigurator
    {
        public static void Configure(RecordingSetting recordingSetting)
        {
            if (recordingSetting == null)
            {
                return;
            }

            var serialized = new SerializedObject(recordingSetting);
            serialized.FindProperty("settingsPopup").objectReferenceValue = null;
            serialized.FindProperty("openSettingsPopupOnStart").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
