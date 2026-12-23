using System;
using System.IO;
using FbxMotion.Settings;
using FbxMotion.EditorTools;
using UnityEditor;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    [CustomEditor(typeof(FBXMotionPipeline))]
    public class FBXMotionPipelineEditor : UnityEditor.Editor
    {
        private const string EditorPrefsPrefix = "MemberHan.FBXImporter.FBXMotionPipelineEditor";

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            DrawRequiredSettings();
            DrawImportSettings();
            DrawRetargetSettings();
            DrawIdlePoseGuardSettings();
            DrawRecordingSettings();
            DrawHandCorrectionSettings();
            DrawDebugSettings();

            serializedObject.ApplyModifiedProperties();
        }

        private void DrawRequiredSettings()
        {
            bool expanded = DrawFoldout("Required", "필수 설정");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_targetCharacter", "대상 캐릭터", showWarningOnNull: true);
            DrawRequiredSettingsValidation();

            EndFoldout(true);
        }

        private void DrawRequiredSettingsValidation()
        {
            if (target is FBXMotionPipeline pipeline && !pipeline.gameObject.activeInHierarchy)
            {
                EditorGUILayout.HelpBox(
                    "FBXMotionPipeline GameObject가 비활성 상태입니다. FBX 임포트와 녹화를 사용하려면 활성화해야 합니다.",
                    MessageType.Error);
            }

            SerializedProperty targetProperty = serializedObject.FindProperty("_targetCharacter");
            if (targetProperty?.objectReferenceValue is not GameObject targetCharacter)
            {
                EditorGUILayout.HelpBox("대상 캐릭터를 연결해야 FBX 리타게팅과 녹화를 실행할 수 있습니다.", MessageType.Error);
                return;
            }

            Animator animator = targetCharacter.GetComponent<Animator>();
            if (animator == null)
            {
                EditorGUILayout.HelpBox("대상 캐릭터 루트에 Animator가 필요합니다.", MessageType.Error);
                return;
            }

            if (animator.avatar == null || !animator.avatar.isValid || !animator.avatar.isHuman)
            {
                EditorGUILayout.HelpBox("대상 캐릭터에 유효한 Humanoid Avatar를 연결해야 합니다.", MessageType.Error);
            }
        }

        private void DrawImportSettings()
        {
            bool expanded = DrawFoldout("Import", "FBX 임포트");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_shouldSaveToImportFolder", "Import_FBX 폴더에 저장", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_shouldSaveToImportFolder"))
            {
                EditorGUILayout.HelpBox(
                    "Editor에서는 Assets/Resources/Import_FBX에 복사하고, 빌드에서는 persistentDataPath 아래 Import_FBX를 사용합니다.",
                    MessageType.Info);
            }

            EndFoldout(true);
        }

        private void DrawRetargetSettings()
        {
            bool expanded = DrawFoldout("Retarget", "Ghost 표시");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_showGhostModel", "Ghost 모델 표시", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_showGhostSkeletonWhenNoRenderers", "Renderer 없는 Ghost skeleton 표시", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_showGhostModel"))
            {
                EditorGUILayout.HelpBox("디버그용 표시입니다. 녹화 기준을 확인한 뒤에는 꺼두는 편이 좋습니다.", MessageType.Info);
            }

            EndFoldout(true);
        }

        private void DrawIdlePoseGuardSettings()
        {
            bool expanded = DrawFoldout("IdlePoseGuard", "대기 자세 보호");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorGUILayout.HelpBox("Target Idle Pose Guard 설정은 TargetIdlePoseGuard 컴포넌트에서 직접 편집합니다.", MessageType.Info);

            EndFoldout(true);
        }

        private void DrawRecordingSettings()
        {
            bool expanded = DrawFoldout("Recording", "녹화");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawSection("영상 녹화 (녹화 버튼)");
            EditorGUILayout.HelpBox("UI를 제외하고 MainCamera 화면만 영상으로 저장합니다.", MessageType.None);
            DrawFolderProperty("_motionVideoOutputFolder", "영상 저장 폴더", "영상 저장 폴더 선택");
            EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoFormat", "영상 파일 형식", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_alphaRecordingHiddenObjects", "MOV/WebM 녹화 시 숨길 오브젝트", showWarningOnNull: false);
            EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoFrameRate", "영상 FPS", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoResolution", "영상 해상도", showWarningOnNull: true);
            EditorGUILayout.HelpBox(
                "영상 FPS가 높을수록 녹화 중 재생이 느려 보입니다. 프레임마다 정확한 시각을 기록하는 모드라 출력 영상의 길이와 속도는 그대로입니다.",
                MessageType.None);
            EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoSkipLeadingStill", "선두 정지(준비) 구간 건너뛰기", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoRangeEnabled", "구간 녹화", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_motionVideoRangeEnabled"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoRangeStartFrame", "시작 프레임(포함)", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_motionVideoRangeEndFrame", "종료 프레임(포함, 0=끝)", showWarningOnNull: true);
                EditorGUILayout.HelpBox(
                    "프레임 번호는 영상 FPS가 아니라 모션 클립의 FPS 기준 0부터 시작입니다. 시작·종료 프레임 모두 영상에 포함됩니다.",
                    MessageType.None);
                EditorGUI.indentLevel--;
            }

            EndFoldout(true);
        }

        private void DrawHandCorrectionSettings()
        {
            bool expanded = DrawFoldout("HandCorrection", "엄지 보정");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorGUILayout.LabelField("엄지 회전 제한", EditorStyles.boldLabel);

            EditorDrawUtility.DrawProperty(serializedObject, "_enableThumbLocalRotationGuard", "엄지 본 회전 안전장치", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_enableThumbLocalRotationGuard"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbProximalMaxLocalAngle", "엄지 첫 관절 허용각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbIntermediateMaxLocalAngle", "엄지 둘째 관절 허용각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbDistalMaxLocalAngle", "엄지 끝 관절 허용각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_logThumbLocalRotationGuardCorrections", "엄지 본 회전 진단 로그", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField("엄지 Offset", EditorStyles.boldLabel);
            EditorDrawUtility.DrawProperty(serializedObject, "_ThumbRotationOffset", "엄지 회전 Offset", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_mirrorRightThumbRotationOffset", "오른손 Offset Mirror", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_LeftThumbRotationOffset", "왼손 추가 회전 Offset", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_RightThumbRotationOffset", "오른손 추가 회전 Offset", showWarningOnNull: true);
            EditorDrawUtility.DrawProperty(serializedObject, "_syncDetachedThumbBaseHelpers", "Thumb0 보조본 회전 동기화", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_syncDetachedThumbBaseHelpers"))
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.HelpBox("YYB는 실제 엄지 구동본과 스킨용 Thumb0 보조본이 분리되어 있어, 위치를 완전히 고정하면 엄지 뿌리가 탈골처럼 보일 수 있습니다. 기본값은 제한 추종입니다.", MessageType.Info);
                EditorDrawUtility.DrawProperty(serializedObject, "_detachedThumbBaseHelperSyncWeight", "Thumb0 보조본 동기화 비율", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_detachedThumbBaseHelperMaxLocalAngle", "Thumb0 보조본 최대 회전각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_syncDetachedThumbBaseHelperPositions", "Thumb0 보조본 위치 동기화", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }
            EditorDrawUtility.DrawProperty(serializedObject, "_stabilizeDetachedThumbBasePalm", "손꿈치 Thumb0 안정화", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_stabilizeDetachedThumbBasePalm"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_detachedThumbBasePalmStabilizeWeight", "손꿈치 안정화 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_detachedThumbBasePalmMaxLocalAngle", "손꿈치 허용 회전각", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_stabilizeThumbWebbingCrease", "엄지 웹빙 라인 안정화", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_stabilizeThumbWebbingCrease"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_thumbWebbingCreaseStabilizeWeight", "웹빙 안정화 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_thumbWebbingCreaseMaxLocalAngle", "웹빙 허용 회전각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_thumbWebbingCreaseMaxPositionOffset", "웹빙 허용 위치 이동", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_enableThumbVisualLengthGuard", "엄지 시각 길이 보정", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_enableThumbVisualLengthGuard"))
            {
                EditorGUI.indentLevel++;
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbProjectionMinPalmNormal", "엄지 손바닥 앞쪽 최소 성분", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbProjectionMaxPalmNormal", "엄지 손바닥 돌출 허용치", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbProjectionGuardWeight", "엄지 돌출 보정 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbIndexMaxSpreadAngle", "엄지-검지 최대 벌어짐", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbIndexSpreadGuardWeight", "엄지 벌어짐 보정 강도", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbMaxSegmentBendAngle", "엄지 마디 최대 굽힘각", showWarningOnNull: true);
                EditorDrawUtility.DrawProperty(serializedObject, "_ThumbSegmentStraightenWeight", "엄지 마디 펴기 강도", showWarningOnNull: true);
                EditorGUI.indentLevel--;
            }

            EndFoldout(true);
        }

        private void DrawDebugSettings()
        {
            bool expanded = DrawFoldout("Debug", "디버그");
            if (!expanded)
            {
                EndFoldout(false);
                return;
            }

            EditorDrawUtility.DrawProperty(serializedObject, "_showRuntimeAnimationLog", "런타임 애니메이션 로그", showWarningOnNull: true);
            if (EditorDrawUtility.GetBool(serializedObject, "_showRuntimeAnimationLog"))
            {
                EditorGUILayout.HelpBox("로그가 많아질 수 있으므로 캡처/녹화 QA가 끝나면 끄는 편이 좋습니다.", MessageType.Info);
            }

            EndFoldout(true);
        }

        private bool DrawFoldout(string key, string title)
        {
            EditorGUILayout.Space(4f);

            string editorPrefsKey = $"{EditorPrefsPrefix}.{key}";
            bool expanded = EditorPrefs.GetBool(editorPrefsKey, true);
            bool nextExpanded = EditorGUILayout.BeginFoldoutHeaderGroup(expanded, title);
            if (nextExpanded != expanded)
            {
                EditorPrefs.SetBool(editorPrefsKey, nextExpanded);
            }

            if (nextExpanded)
            {
                EditorGUI.indentLevel++;
            }

            return nextExpanded;
        }

        private static void EndFoldout(bool expanded)
        {
            if (expanded)
            {
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.EndFoldoutHeaderGroup();
        }

        private void DrawFolderProperty(string propertyName, string label, string browseTitle)
        {
            SerializedProperty property = serializedObject.FindProperty(propertyName);
            if (property == null)
            {
                EditorGUILayout.HelpBox($"Inspector 필드를 찾을 수 없습니다: {propertyName}", MessageType.Warning);
                return;
            }

            if (property.propertyType != SerializedPropertyType.String)
            {
                EditorGUILayout.PropertyField(property, new GUIContent(label, property.tooltip));
                return;
            }

            EditorGUILayout.BeginHorizontal();
            property.stringValue = EditorGUILayout.TextField(new GUIContent(label, property.tooltip), property.stringValue);
            if (GUILayout.Button("Browse", GUILayout.Width(70)))
            {
                string directory = "";
                try
                {
                    if (!string.IsNullOrEmpty(property.stringValue))
                    {
                        directory = Directory.Exists(property.stringValue)
                            ? property.stringValue
                            : Path.GetDirectoryName(property.stringValue) ?? "";
                    }
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"[FBXMotionPipelineEditor] 디렉터리 확인 실패: {ex.Message}");
                    directory = "";
                }

                string next = EditorUtility.OpenFolderPanel(browseTitle, directory, "");
                if (!string.IsNullOrEmpty(next))
                {
                    property.stringValue = next;
                }
            }
            EditorGUILayout.EndHorizontal();
        }
    }
}
