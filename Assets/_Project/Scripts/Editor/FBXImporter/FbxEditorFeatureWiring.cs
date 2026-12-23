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
            HumanoidPlaybackEditorHooks.CreateRootTranslationSampler = () => new EditorHumanoidRootTranslationSampler();
            ConversionEditorHooks.HumanoidPlaybackSession = new Editor.EditorHumanoidPlaybackSessionDriver();
            MotionVideoEditorHooks.TryFindMotionStartTime = HumanoidMotionLeadingStillLocator.TryFindMotionStartTime;
            CharacterLibrary.CharacterLibraryEditorHooks.EnsureHumanoidAvatar =
                CharacterLibrary.EditorHumanoidAvatarConfigurator.EnsureHumanoidAvatar;
            CharacterLibrary.CharacterLibraryEditorHooks.CopyMaterialRemaps =
                CharacterLibrary.EditorModelMaterialRemapCopier.CopyFromSource;
            FbxImportEditorHooks.ConfigureEditorImportSettings =
                EditorFbxImportSettingsDriver.ConfigureEditorImportSettingsIfNeeded;
        }
    }
}
