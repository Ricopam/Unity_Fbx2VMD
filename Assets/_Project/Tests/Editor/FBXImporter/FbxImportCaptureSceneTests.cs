using FbxMotion.FBXImporter;
using NUnit.Framework;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace Tests.Editor.FBXImporter
{
    public class FbxImportCaptureSceneTests
    {
        private const string MainRecordingScenePath = "Assets/_Project/Scene/Main_Recoding.unity";
        private const string CaptureScenePath = "Assets/_Project/Scene/FbxImport_Capture.unity";

        [Test]
        public void FbxImportCaptureScene_IsRegisteredAndConfiguredForCaptureOnly()
        {
            Assert.That(File.Exists(CaptureScenePath), Is.True, "A separate FBX import/capture scene must exist.");
            Assert.That(BuildSettingsContains(CaptureScenePath), Is.True, "Capture-only scene must be available from build settings.");

            EditorSceneManager.OpenScene(CaptureScenePath);

            FBXMotionPipeline fileManager = Object.FindFirstObjectByType<FBXMotionPipeline>();
            Camera mainCamera = Camera.main;

            Assert.That(fileManager, Is.Not.Null, "Capture scene must contain FBXMotionPipeline for FBX selection/import.");
            Assert.That(fileManager.targetCharacter, Is.Not.Null, "Capture scene must keep a target character for Unity playback/camera capture.");
            Assert.That(mainCamera, Is.Not.Null, "Capture scene must keep a MainCamera for Unity shooting.");

            Assert.That(CountMissingScripts(), Is.Zero, "캡처 씬에 끊긴 스크립트가 남으면 안 됩니다.");
        }

        [Test]
        public void MainRecordingScene_HasNoMissingScripts()
        {
            EditorSceneManager.OpenScene(MainRecordingScenePath);

            Assert.That(CountMissingScripts(), Is.Zero, "Main_Recoding 씬에 끊긴 스크립트가 남으면 안 됩니다.");
        }

        [Test]
        public void MainRecordingScene_TargetCharacterIsActiveHumanoid()
        {
            EditorSceneManager.OpenScene(MainRecordingScenePath);
            FBXMotionPipeline pipeline = Object.FindFirstObjectByType<FBXMotionPipeline>();

            Assert.That(pipeline.targetCharacter, Is.Not.Null);
            Assert.That(pipeline.targetCharacter.activeInHierarchy, Is.True);
            Animator animator = pipeline.targetCharacter.GetComponent<Animator>();
            Assert.That(animator, Is.Not.Null);
            Assert.That(animator.avatar, Is.Not.Null);
            Assert.That(animator.avatar.isValid && animator.avatar.isHuman, Is.True);
        }

        [Test]
        public void MainRecordingScene_KeepsArmAndThumbProtectionEnabled()
        {
            EditorSceneManager.OpenScene(MainRecordingScenePath);
            FBXMotionPipeline pipeline = Object.FindFirstObjectByType<FBXMotionPipeline>();

            Assert.That(pipeline.enableYybArmSwingLimitCorrection, Is.True);
            Assert.That(pipeline.enableAnatomicalArmGuard, Is.True);
            Assert.That(pipeline.attachTargetArmDeformationGuard, Is.True);
            Assert.That(pipeline.targetGuardClampAnatomicalArmMuscles, Is.True);
            Assert.That(pipeline.targetGuardClampArmStretchMuscles, Is.True);
            Assert.That(pipeline.enableYybArmVisualTwistCorrection, Is.True);
            Assert.That(pipeline.enableYybArmSleeveAnchorCorrection, Is.True);
            Assert.That(pipeline.YybArmSleeveAnchorInfluence, Is.EqualTo(0.825f).Within(0.0001f));
            Assert.That(pipeline.enableThumbAnatomicalGuard, Is.True);
            Assert.That(pipeline.enableThumbLocalRotationGuard, Is.True);
            Assert.That(pipeline.enableThumbVisualLengthGuard, Is.True);
        }

        private static int CountMissingScripts()
        {
            int count = 0;
            foreach (Transform item in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                count += GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item.gameObject);
            }

            return count;
        }

        [Test]
        public void NewFBXMotionPipeline_DefaultsGhostDisplayOff()
        {
            var root = new GameObject("New FBXMotionPipeline Ghost Default Test");

            try
            {
                FBXMotionPipeline fileManager = root.AddComponent<FBXMotionPipeline>();

                Assert.That(fileManager.showGhostModel, Is.False,
                    "A newly added FBXMotionPipeline must not show imported Ghost models until the user enables the option.");
                Assert.That(fileManager.showGhostSkeletonWhenNoRenderers, Is.False,
                    "Rendererless Ghost skeleton fallback must also default off with the Ghost display option.");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PipelineAwake_WhenIdlePoseGuardIsMissing_AddsAndInitializesGuard()
        {
            var pipelineObject = new GameObject("Pipeline Idle Pose Guard Test");
            var targetObject = new GameObject("Pipeline Idle Pose Target");

            try
            {
                FBXMotionPipeline fileManager = pipelineObject.AddComponent<FBXMotionPipeline>();
                fileManager.targetCharacter = targetObject;

                MethodInfo awakeMethod = typeof(FBXMotionPipeline).GetMethod(
                    "Awake",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.That(awakeMethod, Is.Not.Null, "FBXMotionPipeline must keep its Unity Awake lifecycle entry point.");

                awakeMethod.Invoke(fileManager, null);

                TargetIdlePoseGuard idlePoseGuard = pipelineObject.GetComponent<TargetIdlePoseGuard>();
                Assert.That(idlePoseGuard, Is.Not.Null,
                    "FBXMotionPipeline must provide its idle pose guard even when the scene omitted the component.");
                Assert.That(idlePoseGuard.TryApply(isProcessing: false, hasActiveRetargeter: false), Is.True,
                    "The runtime-provided idle pose guard must be initialized for the assigned target.");
            }
            finally
            {
                Object.DestroyImmediate(targetObject);
                Object.DestroyImmediate(pipelineObject);
            }
        }

        [Test]
        public void MainImportScenes_DefaultGhostDisplayOff()
        {
            AssertSceneGhostDisplayOff(MainRecordingScenePath, "Main_Recoding");
            AssertSceneGhostDisplayOff(CaptureScenePath, "FbxImport_Capture");
        }

        [Test]
        public void MainRecordingScene_DoesNotReplaceImportedFbxPoseWithManualFullBodyReference()
        {
            EditorSceneManager.OpenScene(MainRecordingScenePath);

            FBXMotionPipeline fileManager = Object.FindFirstObjectByType<FBXMotionPipeline>();

            Assert.That(fileManager, Is.Not.Null, "Main_recoding scene must keep FBXMotionPipeline for FBX selection/import.");
            Assert.That(fileManager.ShouldUseManualAnimatorFingerPoseReference, Is.False,
                "Main_Recoding must not copy manual finger pose into the normal Play/import path.");
            Assert.That(fileManager.ShouldUseManualAnimatorFullBodyPoseReference, Is.False,
                "Main_Recoding must preserve the imported FBX full-body pose during normal Play/import playback.");
            Assert.That(fileManager.ShouldUseManualAnimatorBodyRotationReference, Is.False,
                "Main_Recoding must not copy manual body rotation into the normal Play/import path.");
            Assert.That(fileManager.ShouldUseManualAnimatorBodyPositionYReference, Is.False,
                "Main_Recoding must not copy manual body Y into the normal Play/import path.");
            Assert.That(fileManager.ShouldUseManualAnimatorHipsLocalPositionReference, Is.False,
                "Main_Recoding must not copy manual Hips local position into the default playback/import path.");
            Assert.That(fileManager.useManualAnimatorThumbLocalRotationReference, Is.False,
                "Main_Recoding must not copy manual thumb local rotation into the normal Play/import path.");
            Assert.That(fileManager.useManualAnimatorHandLocalRotationReference, Is.False,
                "Main_Recoding must not copy manual hand local rotation into the normal Play/import path.");
            Assert.That(fileManager.useManualAnimatorThumbSegmentDirectionReference, Is.False,
                "Main_Recoding must not copy manual thumb segment directions into the normal Play/import path.");
            Assert.That(fileManager.useManualAnimatorThumbHandDirectionReference, Is.False,
                "Main_Recoding must not copy manual thumb-hand directions into the normal Play/import path.");
            Assert.That(fileManager.useManualAnimatorHandPalmFrameReference, Is.False,
                "Main_Recoding must not copy manual palm frame into the normal Play/import path.");
            Assert.That(fileManager.useManualAnimatorThumbBasePositionReference, Is.False,
                "Main_Recoding must not copy manual thumb base position into the normal Play/import path.");
            Assert.That(fileManager.preserveManualFingerReferenceThumbMuscles, Is.False,
                "Main_Recoding must not preserve manual thumb muscles while the manual finger reference is disabled.");
            Assert.That(fileManager.manualAnimatorHipsLocalPositionMaxOffset, Is.EqualTo(0.12f).Within(0.0001f),
                "Main_Recoding keeps only the conservative serialized Hips reference cap while the reference is disabled.");
            Assert.That(fileManager.ShouldPreserveRetargetBodyPosition, Is.False,
                "Main_Recoding must let the imported FBX body position drive the moving-root solve.");
            Assert.That(fileManager.MovementScaleMultiplier, Is.GreaterThanOrEqualTo(0.9f),
                "Main_Recoding must keep the visible root carrier moving for manual-style natural motion.");
            Assert.That(fileManager.ShouldUseRetargetBodyPositionXZRootMotion, Is.True,
                "Main_Recoding must add bodyPosition X/Z root motion to the manual-style preview carrier.");
            Assert.That(fileManager.ShouldUseEditorHumanoidRootTranslationReference, Is.False,
                "Main_Recoding must not add Humanoid RootT translation on top of bodyPosition X/Z root motion.");
        }

        private static bool BuildSettingsContains(string scenePath)
        {
            return EditorBuildSettings.scenes.Any(scene =>
                scene.enabled && string.Equals(scene.path, scenePath, System.StringComparison.Ordinal));
        }

        private static void AssertSceneGhostDisplayOff(string scenePath, string sceneName)
        {
            EditorSceneManager.OpenScene(scenePath);

            FBXMotionPipeline fileManager = Object.FindFirstObjectByType<FBXMotionPipeline>();

            Assert.That(fileManager, Is.Not.Null, $"{sceneName} must contain FBXMotionPipeline.");
            Assert.That(fileManager.showGhostModel, Is.False,
                $"{sceneName} must keep Ghost display off by default; it is only a user-enabled debug option.");
            Assert.That(fileManager.showGhostSkeletonWhenNoRenderers, Is.False,
                $"{sceneName} must keep rendererless Ghost skeleton fallback off while Ghost display is disabled.");
        }
    }
}
