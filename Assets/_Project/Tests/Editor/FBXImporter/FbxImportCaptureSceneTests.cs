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
        public void MainRecordingScene_KeepsThumbProtectionEnabled()
        {
            EditorSceneManager.OpenScene(MainRecordingScenePath);
            FBXMotionPipeline pipeline = Object.FindFirstObjectByType<FBXMotionPipeline>();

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
                Assert.That(idlePoseGuard.TryApply(isProcessing: false, hasActiveMotion: false), Is.True,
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
