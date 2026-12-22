using FbxMotion.FBXImporter;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tests.Editor.FBXImporter
{
    public class FBXMotionPipelinePathTests
    {
        private const string EditorSourcePath =
            "Assets/_Project/Scripts/Editor/FBXImporter/FBXMotionPipelineEditor.cs";
        private const string LegacyEditorSourcePath =
            "Assets/_Project/Scripts/Editor/Settings/FBXMotionPipelineEditor.cs";

        private static readonly Type[] HumanoidReferenceResolverParameterTypes =
        {
            typeof(string),
            typeof(string),
            typeof(string),
            typeof(Func<string, bool>)
        };

        private static readonly Type[] GhostSkeletonFallbackParameterTypes =
        {
            typeof(bool),
            typeof(int)
        };

        private static readonly Type[] SceneSupportParameterTypes =
        {
            typeof(string)
        };

        [Test]
        public void Given_FBXMotionPipelineEditor_When_InspectingSourceOwnership_Then_LivesWithFbxImporterEditorCode()
        {
            Assert.That(File.Exists(EditorSourcePath), Is.True, EditorSourcePath);
            Assert.That(File.Exists(LegacyEditorSourcePath), Is.False, LegacyEditorSourcePath);

            Type editorType = Type.GetType(
                "FbxMotion.FBXImporter.FBXMotionPipelineEditor, Assembly-CSharp-Editor",
                throwOnError: false);
            Assert.That(editorType, Is.Not.Null);
        }

        [Test]
        public void Given_MainSceneName_When_CheckingFbxSmokeSceneSupport_Then_AllowsOnlyMainRecoding()
        {
            Assert.That(IsSupportedMainScene("Main_Auto"), Is.False);
            Assert.That(IsSupportedMainScene("Main_recoding"), Is.True);
            Assert.That(IsSupportedMainScene("Main_Recoding"), Is.True);
            Assert.That(IsSupportedMainScene("Sub_Manual"), Is.False);
        }

        [Test]
        public void Given_ProjectSourceHasHumanoidClip_When_ResolvingEditorHumanoidReferencePath_Then_UsesSourcePath()
        {
            string sourcePath = "Assets/_Project/FBX/source.fbx";
            string manualPath = "Assets/_Project/FBX/source.fbx";

            string resolved = ResolveHumanoidReference(
                "Assets/Resources/Import_FBX/source.fbx",
                sourcePath,
                sourcePath,
                sourcePath,
                manualPath);

            Assert.That(resolved, Is.EqualTo(sourcePath));
        }

        [Test]
        public void Given_ControlledSourceAndProjectClipExists_When_ResolvingEditorHumanoidReferencePath_Then_UsesProjectFallbackPath()
        {
            string controlledPath = "Assets/Resources/Import_FBX/dance.fbx";
            string projectPath = "Assets/_Project/FBX/dance.fbx";

            string resolved = ResolveHumanoidReference(
                controlledPath,
                controlledPath,
                @"C:\Project\Assets\Resources\Import_FBX\dance.fbx",
                controlledPath,
                projectPath);

            Assert.That(resolved, Is.EqualTo(projectPath));
        }

        [Test]
        public void Given_ControlledSourceOnlyHasClip_When_ResolvingEditorHumanoidReferencePath_Then_FallsBackToControlledSourcePath()
        {
            string controlledPath = "Assets/Resources/Import_FBX/dance.fbx";

            string resolved = ResolveHumanoidReference(
                "Assets/Resources/Import_FBX/dance.fbx",
                controlledPath,
                @"C:\Project\Assets\Resources\Import_FBX\dance.fbx",
                controlledPath);

            Assert.That(resolved, Is.EqualTo(controlledPath));
        }

        [Test]
        public void Given_ImportedPathHasOnlyHumanoidClip_When_ResolvingEditorHumanoidReferencePath_Then_UsesImportedPath()
        {
            string importedPath = "Assets/Resources/Import_FBX/imported.fbx";

            string resolved = ResolveHumanoidReference(
                importedPath,
                "",
                "",
                importedPath);

            Assert.That(resolved, Is.EqualTo(importedPath));
        }

        [Test]
        public void Given_NoHumanoidClipCandidate_When_ResolvingEditorHumanoidReferencePath_Then_ReturnsEmptyPath()
        {
            string resolved = ResolveHumanoidReference(
                "Assets/Resources/Import_FBX/missing.fbx",
                "Assets/Resources/Import_FBX/missing.fbx",
                @"C:\Project\Assets\Resources\Import_FBX\missing.fbx");

            Assert.That(resolved, Is.EqualTo(""));
        }

        [Test]
        public void Given_EditorHumanoidReference_When_CheckingOwnership_Then_UsesDedicatedApplier()
        {
            Type applierType = typeof(FbxEditorFeatureWiring).Assembly.GetType(
                "FbxMotion.FBXImporter.EditorHumanoidReferenceApplier",
                throwOnError: false);
            Type optionsType = typeof(FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.EditorManualPoseReferenceOptions",
                throwOnError: false);

            Assert.That(applierType, Is.Not.Null);
            Assert.That(optionsType, Is.Not.Null);
            Assert.That(
                applierType?.GetMethod(
                    "Apply",
                    BindingFlags.Static | BindingFlags.NonPublic),
                Is.Not.Null);
            Assert.That(
                applierType?.GetMethod(
                    "ApplyManualPoseReference",
                    BindingFlags.Static | BindingFlags.NonPublic),
                Is.Not.Null);
            Assert.That(
                typeof(FBXMotionPipeline).GetMethod(
                    "ConfigureEditorHumanoidMuscleReference",
                    BindingFlags.Instance | BindingFlags.NonPublic),
                Is.Null);
            Assert.That(
                typeof(FBXMotionPipeline).GetMethod(
                    "ResolveEditorHumanoidReferencePath",
                    BindingFlags.Static | BindingFlags.NonPublic,
                    binder: null,
                    types: HumanoidReferenceResolverParameterTypes,
                    modifiers: null),
                Is.Null);
            Assert.That(
                typeof(FBXMotionPipeline).GetMethod(
                    "LoadEditorHumanoidAnimationClip",
                    BindingFlags.Static | BindingFlags.NonPublic),
                Is.Null);
            Assert.That(
                typeof(FBXMotionPipeline).GetMethod(
                    "ConfigureEditorManualFingerPoseReference",
                    BindingFlags.Instance | BindingFlags.NonPublic),
                Is.Null);
            Assert.That(
                typeof(FBXMotionPipeline).GetMethod(
                    "CreateEditorManualPoseReferenceOptions",
                    BindingFlags.Instance | BindingFlags.NonPublic),
                Is.Not.Null);
        }

        [Test]
        public void Given_ManualLowerBodyReference_When_SnapshottingEditorOptions_Then_EnablesManualPoseApplication()
        {
            var pipelineObject = new GameObject("EditorManualPoseOptionsPipeline");
            try
            {
                var pipeline = pipelineObject.AddComponent<FBXMotionPipeline>();
                pipeline.ShouldUseManualAnimatorLowerBodySegmentDirectionReference = true;
                MethodInfo createOptionsMethod = typeof(FBXMotionPipeline).GetMethod(
                    "CreateEditorManualPoseReferenceOptions",
                    BindingFlags.Instance | BindingFlags.NonPublic);

                Assert.That(createOptionsMethod, Is.Not.Null);
                object options = createOptionsMethod.Invoke(pipeline, null);
                PropertyInfo shouldUseLowerBodyProperty = options.GetType().GetProperty(
                    "ShouldUseLowerBodySegmentDirectionReference",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                PropertyInfo shouldApplyProperty = options.GetType().GetProperty(
                    "ShouldApply",
                    BindingFlags.Instance | BindingFlags.NonPublic);

                Assert.That(shouldUseLowerBodyProperty, Is.Not.Null);
                Assert.That(shouldApplyProperty, Is.Not.Null);
                Assert.That(shouldUseLowerBodyProperty.GetValue(options), Is.True);
                Assert.That(shouldApplyProperty.GetValue(options), Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(pipelineObject);
            }
        }

        [Test]
        public void Given_ThumbGuardBinding_When_CheckingOwnership_Then_UsesDedicatedApplier()
        {
            Type applierType = typeof(FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.HumanoidThumbDeformationGuardApplier",
                throwOnError: false);
            Type optionsType = typeof(FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.HumanoidThumbDeformationGuardOptions",
                throwOnError: false);

            Assert.That(applierType, Is.Not.Null);
            Assert.That(optionsType, Is.Not.Null);
            Assert.That(
                applierType?.GetMethod(
                    "Apply",
                    BindingFlags.Static | BindingFlags.NonPublic),
                Is.Not.Null);
            Assert.That(
                typeof(FBXMotionPipeline).GetMethod(
                    "ConfigureTargetThumbDeformationGuard",
                    BindingFlags.Instance | BindingFlags.NonPublic),
                Is.Null);
            Assert.That(
                typeof(FBXMotionPipeline).GetMethod(
                    "CreateThumbDeformationGuardOptions",
                    BindingFlags.Instance | BindingFlags.NonPublic),
                Is.Not.Null);
        }

        [Test]
        public void Given_ControlledSourceAlreadyInImportFolder_When_DecidingImportSettings_Then_PreservesExistingImporter()
        {
            string dataPath = Path.Combine("C:", "Project", "Assets");
            string controlledPath = Path.Combine(dataPath, "Resources", "Import_FBX", "dance.fbx");

            bool shouldConfigure = ShouldConfigureImportSettings(controlledPath, controlledPath, dataPath);

            Assert.That(shouldConfigure, Is.False);
        }

        [Test]
        public void Given_ExternalSourceCopiedToControlledImportFolder_When_DecidingImportSettings_Then_ConfiguresCopiedImporter()
        {
            string dataPath = Path.Combine("C:", "Project", "Assets");
            string sourcePath = Path.Combine("D:", "Downloads", "dance.fbx");
            string controlledPath = Path.Combine(dataPath, "Resources", "Import_FBX", "dance.fbx");

            bool shouldConfigure = ShouldConfigureImportSettings(sourcePath, controlledPath, dataPath);

            Assert.That(shouldConfigure, Is.True);
        }

        [Test]
        public void Given_PreviewRetargeterIsActive_When_DecidingIdlePoseFrameGuard_Then_SkipsGuard()
        {
            bool shouldApply = ShouldApplyTargetIdlePoseGuardThisFrame(
                isProcessing: false,
                hasActiveRetargeter: true);

            Assert.That(shouldApply, Is.False);
        }

        [Test]
        public void Given_NoProcessingAndNoRetargeter_When_DecidingIdlePoseFrameGuard_Then_AppliesGuard()
        {
            bool shouldApply = ShouldApplyTargetIdlePoseGuardThisFrame(
                isProcessing: false,
                hasActiveRetargeter: false);

            Assert.That(shouldApply, Is.True);
        }

        [Test]
        public void Given_Processing_When_DecidingIdlePoseFrameGuard_Then_SkipsGuard()
        {
            bool shouldApply = ShouldApplyTargetIdlePoseGuardThisFrame(
                isProcessing: true,
                hasActiveRetargeter: false);

            Assert.That(shouldApply, Is.False);
        }

        [Test]
        public void Given_GhostHasNoRenderers_When_ShowGhostModelIsEnabled_Then_UsesSkeletonDebugFallback()
        {
            Assert.That(ShouldAttachGhostSkeletonDebugRenderer(visible: true, rendererCount: 0), Is.True);
            Assert.That(ShouldAttachGhostSkeletonDebugRenderer(visible: false, rendererCount: 0), Is.False);
        }

        [Test]
        public void Given_GhostHasRenderers_When_ShowGhostModelIsEnabled_Then_StillUsesSkeletonDebugVisibilityAid()
        {
            Assert.That(
                ShouldAttachGhostSkeletonDebugRenderer(visible: true, rendererCount: 2),
                Is.True,
                "The visible Ghost container can still be hard to inspect in Scene/Game view, so enabling Ghost display must add a skeleton/root marker visibility aid even when renderers exist.");
        }

        [Test]
        public void Given_GhostPresentation_When_CheckingOwnership_Then_UsesDedicatedPresenter()
        {
            Type presenterType = typeof(FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.GhostModelPresenter",
                throwOnError: false);
            MethodInfo createContainerMethod = presenterType?.GetMethod(
                "CreateContainer",
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo setVisibilityMethod = presenterType?.GetMethod(
                "SetVisibility",
                BindingFlags.Static | BindingFlags.NonPublic);
            string pipelineSource = PartialClassSource.Read("FBXMotionPipeline");
            int createIndex = pipelineSource.IndexOf(
                "GhostModelPresenter.CreateContainer(",
                StringComparison.Ordinal);
            int registerIndex = createIndex < 0
                ? -1
                : pipelineSource.IndexOf(
                    "_activeGhostContainer = ghostContainer;",
                    createIndex,
                    StringComparison.Ordinal);
            int visibilityIndex = registerIndex < 0
                ? -1
                : pipelineSource.IndexOf(
                    "GhostModelPresenter.SetVisibility(",
                    registerIndex,
                    StringComparison.Ordinal);

            Assert.That(presenterType, Is.Not.Null);
            Assert.That(createContainerMethod, Is.Not.Null);
            Assert.That(setVisibilityMethod, Is.Not.Null);
            Assert.That(
                typeof(FBXMotionPipeline).GetMethod(
                    "CreateGhostContainer",
                    BindingFlags.Instance | BindingFlags.NonPublic),
                Is.Null);
            Assert.That(
                typeof(FBXMotionPipeline).GetMethod(
                    "SetGhostVisibility",
                    BindingFlags.Static | BindingFlags.NonPublic),
                Is.Null);
            Assert.That(createIndex, Is.GreaterThanOrEqualTo(0));
            Assert.That(registerIndex, Is.GreaterThan(createIndex));
            Assert.That(visibilityIndex, Is.GreaterThan(registerIndex));
        }

        [Test]
        public void Given_GhostSkeletonRenderer_When_CheckingFileOwnership_Then_UsesDedicatedSourceFile()
        {
            string importerDirectory = Path.Combine(
                Directory.GetCurrentDirectory(),
                "Assets",
                "_Project",
                "Scripts",
                "FBXImporter");
            string pipelineSource = PartialClassSource.Read("FBXMotionPipeline");
            string rendererPath = Path.Combine(
                importerDirectory,
                "GhostSkeletonDebugRenderer.cs");

            Assert.That(File.Exists(rendererPath), Is.True);
            string rendererSource = File.ReadAllText(rendererPath);
            Assert.That(
                pipelineSource,
                Does.Not.Contain("public sealed class GhostSkeletonDebugRenderer"));
            Assert.That(
                rendererSource,
                Does.Contain("public sealed class GhostSkeletonDebugRenderer"));
        }

        [Test]
        public void Given_ImportedModel_When_PreparingGhostPresentation_Then_PreservesContainerAndVisibility()
        {
            Type presenterType = typeof(FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.GhostModelPresenter",
                throwOnError: false);
            MethodInfo createContainerMethod = presenterType?.GetMethod(
                "CreateContainer",
                BindingFlags.Static | BindingFlags.NonPublic);
            MethodInfo setVisibilityMethod = presenterType?.GetMethod(
                "SetVisibility",
                BindingFlags.Static | BindingFlags.NonPublic);
            GameObject importedModel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            importedModel.name = "ImportedGhost";

            try
            {
                Assert.That(createContainerMethod, Is.Not.Null);
                Assert.That(setVisibilityMethod, Is.Not.Null);

                var container = (GameObject)createContainerMethod.Invoke(
                    null,
                    new object[] { importedModel });
                setVisibilityMethod.Invoke(
                    null,
                    new object[] { importedModel, false, false });
                Renderer renderer = importedModel.GetComponent<Renderer>();

                Assert.That(container.name, Is.EqualTo("GhostContainer_ImportedGhost"));
                Assert.That(container.transform.position, Is.EqualTo(Vector3.zero));
                Assert.That(container.transform.rotation, Is.EqualTo(Quaternion.identity));
                Assert.That(container.transform.localScale, Is.EqualTo(Vector3.one * 0.01f));
                Assert.That(importedModel.transform.parent, Is.EqualTo(container.transform));
                Assert.That(importedModel.transform.localPosition, Is.EqualTo(Vector3.zero));
                Assert.That(renderer.enabled, Is.False);
                Assert.That(importedModel.GetComponent<GhostSkeletonDebugRenderer>(), Is.Null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(
                    importedModel.transform.parent != null
                        ? importedModel.transform.parent.gameObject
                        : importedModel);
            }
        }

        [Test]
        public void Given_VisibleGhostWithRenderer_When_TogglingVisibility_Then_ReusesAndDisablesSkeletonAid()
        {
            Type presenterType = typeof(FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.GhostModelPresenter",
                throwOnError: false);
            MethodInfo setVisibilityMethod = presenterType?.GetMethod(
                "SetVisibility",
                BindingFlags.Static | BindingFlags.NonPublic);
            GameObject importedModel = GameObject.CreatePrimitive(PrimitiveType.Cube);

            try
            {
                Assert.That(setVisibilityMethod, Is.Not.Null);

                setVisibilityMethod.Invoke(null, new object[] { importedModel, true, true });
                setVisibilityMethod.Invoke(null, new object[] { importedModel, true, true });

                GhostSkeletonDebugRenderer[] debugRenderers =
                    importedModel.GetComponents<GhostSkeletonDebugRenderer>();
                Assert.That(debugRenderers, Has.Length.EqualTo(1));
                Assert.That(debugRenderers[0].enabled, Is.True);
                Assert.That(importedModel.GetComponent<Renderer>().enabled, Is.True);

                setVisibilityMethod.Invoke(null, new object[] { importedModel, false, true });

                Assert.That(debugRenderers[0].enabled, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(importedModel);
            }
        }

        [Test]
        public void Given_GhostSkeletonDebugRendererInitializedBeforeAnimator_When_AnimatorIsAdded_Then_ReacquiresAnimatorForSceneViewLines()
        {
            GameObject ghost = new GameObject("RendererlessGhostForSceneView");

            try
            {
                GhostSkeletonDebugRenderer debugRenderer = ghost.AddComponent<GhostSkeletonDebugRenderer>();
                debugRenderer.SetVisible(true);

                Animator animator = ghost.AddComponent<Animator>();
                InvokeInstance(debugRenderer, "LateUpdate");

                Assert.That(ReadInstanceField<Animator>(debugRenderer, "animator"), Is.EqualTo(animator),
                    "Rendererless Ghost display is enabled before HumanoidAvatarBuilder adds Animator, so the Scene view debug skeleton must reacquire it.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(ghost);
            }
        }

        [Test]
        public void Given_GhostContainerScaleIsSmall_When_DrawingDebugSkeleton_Then_CompensatesLinePositionsForSceneVisibility()
        {
            Assert.That(
                CalculateGhostSkeletonDebugDisplayScale(new Vector3(0.01f, 0.01f, 0.01f)),
                Is.EqualTo(100f).Within(0.0001f),
                "The automatic path wraps the imported Ghost in a 0.01 scale container, so debug skeleton lines must be expanded for Scene/Game visibility without changing the retargeting transform.");
        }

        private static string ResolveHumanoidReference(
            string importedRelativePath,
            string sourceRelativePath,
            string sourceFileName,
            params string[] humanoidClipPaths)
        {
            Type applierType = typeof(FbxEditorFeatureWiring).Assembly.GetType(
                "FbxMotion.FBXImporter.EditorHumanoidReferenceApplier",
                throwOnError: false);
            Assert.That(applierType, Is.Not.Null,
                "EditorHumanoidReferenceApplier should own reference path resolution.");

            MethodInfo method = applierType.GetMethod(
                "ResolveEditorHumanoidReferencePath",
                BindingFlags.Static | BindingFlags.NonPublic,
                binder: null,
                types: HumanoidReferenceResolverParameterTypes,
                modifiers: null);

            Assert.That(method, Is.Not.Null,
                "EditorHumanoidReferenceApplier must expose a fakeable reference path resolver.");

            var clips = new HashSet<string>(humanoidClipPaths, StringComparer.OrdinalIgnoreCase);
            Func<string, bool> hasHumanoidClip = clips.Contains;

            return (string)method.Invoke(null, new object[] { importedRelativePath, sourceRelativePath, sourceFileName, hasHumanoidClip });
        }

        private static bool ShouldConfigureImportSettings(string sourcePath, string targetPath, string dataPath)
        {
            MethodInfo method = typeof(EditorFbxImportSettingsDriver).GetMethod(
                "ShouldConfigureEditorImportSettings",
                BindingFlags.Static | BindingFlags.NonPublic,
                binder: null,
                types: new[] { typeof(string), typeof(string), typeof(string) },
                modifiers: null);

            Assert.That(method, Is.Not.Null, "EditorFbxImportSettingsDriver must expose a fakeable import-settings decision helper.");
            return (bool)method.Invoke(null, new object[] { sourcePath, targetPath, dataPath });
        }

        private static bool ShouldApplyTargetIdlePoseGuardThisFrame(bool isProcessing, bool hasActiveRetargeter)
        {
            MethodInfo method = typeof(FBXMotionPipeline).GetMethod(
                "ShouldApplyTargetIdlePoseGuardThisFrame",
                BindingFlags.Static | BindingFlags.NonPublic,
                binder: null,
                types: new[] { typeof(bool), typeof(bool) },
                modifiers: null);

            Assert.That(method, Is.Not.Null, "FBXMotionPipeline must expose a testable frame guard decision so preview-only retarget playback is not reset to the idle pose.");

            return (bool)method.Invoke(null, new object[] { isProcessing, hasActiveRetargeter });
        }

        private static bool ShouldAttachGhostSkeletonDebugRenderer(bool visible, int rendererCount)
        {
            Type presenterType = typeof(FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.GhostModelPresenter",
                throwOnError: false);
            Assert.That(presenterType, Is.Not.Null, "GhostModelPresenter should own Ghost visibility decisions.");

            MethodInfo method = presenterType.GetMethod(
                "ShouldAttachGhostSkeletonDebugRenderer",
                BindingFlags.Static | BindingFlags.NonPublic,
                binder: null,
                types: GhostSkeletonFallbackParameterTypes,
                modifiers: null);

            Assert.That(method, Is.Not.Null, "GhostModelPresenter must expose a testable fallback decision for Ghost visibility.");

            return (bool)method.Invoke(null, new object[] { visible, rendererCount });
        }

        private static T ReadInstanceField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.That(field, Is.Not.Null, $"{target.GetType().Name} must keep a private {fieldName} field for this visibility regression test.");

            return (T)field.GetValue(target);
        }

        private static void InvokeInstance(
            object target,
            string methodName,
            params object[] arguments)
        {
            MethodInfo method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.That(method, Is.Not.Null, $"{target.GetType().Name} must keep a private {methodName} method for this visibility regression test.");

            method.Invoke(target, arguments);
        }

        private static bool IsSupportedMainScene(string sceneName)
        {
            MethodInfo method = typeof(FbxPlaybackSmokeRunner).GetMethod(
                "IsSupportedMainScene",
                BindingFlags.Static | BindingFlags.NonPublic,
                binder: null,
                types: SceneSupportParameterTypes,
                modifiers: null);

            Assert.That(method, Is.Not.Null, "FbxPlaybackSmokeRunner should expose a testable scene support helper.");

            return (bool)method.Invoke(null, new object[] { sceneName });
        }

        private static float CalculateGhostSkeletonDebugDisplayScale(Vector3 lossyScale)
        {
            MethodInfo method = typeof(GhostSkeletonDebugRenderer).GetMethod(
                "CalculateDisplayScaleCompensation",
                BindingFlags.Static | BindingFlags.NonPublic,
                binder: null,
                types: new[] { typeof(Vector3) },
                modifiers: null);

            Assert.That(method, Is.Not.Null, "GhostSkeletonDebugRenderer must expose a testable display-scale compensation helper.");

            return (float)method.Invoke(null, new object[] { lossyScale });
        }

    }
}
