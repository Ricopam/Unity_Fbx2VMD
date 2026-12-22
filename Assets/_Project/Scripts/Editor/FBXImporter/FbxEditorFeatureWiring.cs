using UnityEditor;

namespace FbxMotion.FBXImporter
{
    // 에디터 도메인의 구현을 런타임 파이프라인 훅에 연결한다.
    [InitializeOnLoad]
    internal static class FbxEditorFeatureWiring
    {
        static FbxEditorFeatureWiring()
        {
            FBXMotionPipeline.EditorMotionVideoRecorderFactory = () => new EditorMotionVideoRecorder();
            RetargetingEditorReferenceHooks.PoseReference = new Editor.EditorPoseReferenceDriver();
            RetargetingEditorReferenceHooks.LowerBodyDirection = new Editor.EditorLowerBodyDirectionDriver();
            RetargetingEditorReferenceHooks.FootReference = new Editor.EditorFootReferenceDriver();
            RetargetingEditorReferenceHooks.ThumbReference = new Editor.EditorThumbReferenceDriver();
            RetargetingEditorReferenceHooks.SleeveReference = new Editor.EditorRightSleeveSilhouetteDriver();
            RetargetingEditorReferenceHooks.FootHeightReference = new Editor.EditorFootHeightReferenceDriver();
            HumanoidPlaybackEditorHooks.CreateRootTranslationSampler = () => new EditorHumanoidRootTranslationSampler();
            ConversionEditorHooks.HumanoidPlaybackSession = new Editor.EditorHumanoidPlaybackSessionDriver();
            MotionVideoEditorHooks.TryFindMotionStartTime = HumanoidMotionLeadingStillLocator.TryFindMotionStartTime;
            HumanoidReferenceEditorHooks.Apply = EditorHumanoidReferenceApplier.Apply;
            HumanoidReferenceEditorHooks.ApplyManualPoseReference = EditorHumanoidReferenceApplier.ApplyManualPoseReference;
            CharacterLibrary.CharacterLibraryEditorHooks.EnsureHumanoidAvatar =
                CharacterLibrary.EditorHumanoidAvatarConfigurator.EnsureHumanoidAvatar;
            CharacterLibrary.CharacterLibraryEditorHooks.CopyMaterialRemaps =
                CharacterLibrary.EditorModelMaterialRemapCopier.CopyFromSource;
            FbxImportEditorHooks.ConfigureEditorImportSettings =
                EditorFbxImportSettingsDriver.ConfigureEditorImportSettingsIfNeeded;
        }
    }
}
