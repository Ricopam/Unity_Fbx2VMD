using FbxMotion.FBXImporter;
using NUnit.Framework;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tests.Editor.FBXImporter
{
    public class FBXConversionCoordinatorTargetTests
    {
        [Test]
        public void Given_MissingTargetCharacter_When_ResolvingTargetAnimator_Then_ReturnsTargetError()
        {
            bool resolved = TryResolveTargetAnimator(
                targetObject: null,
                out Animator targetAnimator,
                out string errorMessage);

            Assert.That(resolved, Is.False);
            Assert.That(targetAnimator, Is.Null);
            Assert.That(errorMessage, Is.EqualTo("Target Character가 지정되어 있지 않습니다."));
        }

        [Test]
        public void Given_TargetWithoutAnimator_When_ResolvingTargetAnimator_Then_ReturnsAvatarError()
        {
            GameObject targetObject = new GameObject("TargetWithoutAnimator");
            try
            {
                bool resolved = TryResolveTargetAnimator(
                    targetObject,
                    out Animator targetAnimator,
                    out string errorMessage);

                Assert.That(resolved, Is.False);
                Assert.That(targetAnimator, Is.Null);
                Assert.That(errorMessage, Is.EqualTo("Target Character에 유효한 Humanoid Avatar가 없습니다."));
            }
            finally
            {
                Object.DestroyImmediate(targetObject);
            }
        }

        [Test]
        public void Given_TargetSessionReset_When_CheckingOwnership_Then_CoordinatorOwnsGuardBaselineRecapture()
        {
            MethodInfo coordinatorMethod = typeof(FBXConversionCoordinator).GetMethod(
                "RecaptureTargetGuardBaselines",
                BindingFlags.Static | BindingFlags.NonPublic);
            string pipelineSource = PartialClassSource.Read("FBXMotionPipeline");
            int resetMethodStart = pipelineSource.IndexOf(
                "internal void ResetTargetStateAfterSession(",
                System.StringComparison.Ordinal);
            int nextMethodStart = pipelineSource.IndexOf(
                "internal void RestoreIdlePoseBeforeRetargetBaselines()",
                resetMethodStart,
                System.StringComparison.Ordinal);
            string resetMethodSource = resetMethodStart >= 0 && nextMethodStart > resetMethodStart
                ? pipelineSource.Substring(
                    resetMethodStart,
                    nextMethodStart - resetMethodStart)
                : string.Empty;

            Assert.That(coordinatorMethod, Is.Not.Null);
            Assert.That(resetMethodStart, Is.GreaterThanOrEqualTo(0));
            Assert.That(nextMethodStart, Is.GreaterThan(resetMethodStart));
            Assert.That(resetMethodSource, Does.Contain("FBXConversionCoordinator.RecaptureTargetGuardBaselines("));
            Assert.That(resetMethodSource, Does.Not.Contain("targetCharacter.GetComponent<HumanoidArmDeformationGuard>()"));
            Assert.That(resetMethodSource, Does.Not.Contain("targetCharacter.GetComponent<HumanoidThumbDeformationGuard>()"));
        }

        [Test]
        public void Given_ConversionEntry_When_CheckingOwnership_Then_PipelineDispatchesThroughCoordinator()
        {
            string pipelineSource = PartialClassSource.Read("FBXMotionPipeline");
            string coordinatorSource = PartialClassSource.Read("FBXConversionCoordinator");
            int entryStart = pipelineSource.IndexOf(
                "internal async void ProcessFBXAsync(string sourcePath)",
                System.StringComparison.Ordinal);
            int entryEnd = pipelineSource.IndexOf(
                "internal void BeginConversionSession(",
                entryStart,
                System.StringComparison.Ordinal);
            string entrySource = pipelineSource.Substring(entryStart, entryEnd - entryStart);

            Assert.That(entrySource, Does.Contain("EnsureServicesInitialized();"));
            Assert.That(entrySource, Does.Contain("await _conversionCoordinator.ConvertAsync("));
            Assert.That(entrySource, Does.Contain("new FBXConversionRequest(sourcePath)"));
            Assert.That(entrySource, Does.Not.Contain("await ProcessFBXSessionAsync(sourcePath)"));
            Assert.That(coordinatorSource, Does.Contain("return await RunSessionAsync(request);"));
        }

        [Test]
        public void Given_SessionUseCase_When_CheckingOwnership_Then_CoordinatorOwnsOrderedFlow()
        {
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            MethodInfo sessionMethod = typeof(FBXMotionPipeline).GetMethod(
                "ProcessFBXSessionAsync",
                privateInstance);
            MethodInfo prepareGhostMethod = typeof(FBXMotionPipeline).GetMethod(
                "PrepareGhostModel",
                privateInstance);
            string pipelineSource = PartialClassSource.Read("FBXMotionPipeline");
            string coordinatorSource = PartialClassSource.Read("FBXConversionCoordinator");
            Assert.That(sessionMethod, Is.Null);
            Assert.That(prepareGhostMethod, Is.Not.Null);
            Assert.That(pipelineSource, Does.Contain("new FBXConversionCoordinator(this, _importController)"));
            Assert.That(coordinatorSource, Does.Not.Contain("_pipeline.ProcessFBXSessionAsync("));

            // 세션 흐름이 보조 메서드로 나뉘어 있어 메서드별로 호출 순서를 확인함.
            PartialClassSource.AssertCallOrder(
                coordinatorSource,
                "Task<FBXConversionResult> RunSessionAsync(FBXConversionRequest request)",
                "_pipeline.BeginConversionSession(",
                "RunEditorHumanoidPlaybackSession(",
                "RunRuntimePlaybackSessionAsync(");
            PartialClassSource.AssertCallOrder(
                coordinatorSource,
                "Task<FBXConversionResult> RunRuntimePlaybackSessionAsync(",
                "ImportRuntimeModelAsync(",
                "PrepareRuntimePlayback(");
            PartialClassSource.AssertCallOrder(
                coordinatorSource,
                "FBXConversionResult PrepareRuntimePlayback(",
                "TryPrepareAnimationAndTarget(",
                "_pipeline.PrepareRuntimeHumanoidPlayback(");
            PartialClassSource.AssertCallOrder(
                coordinatorSource,
                "bool TryPrepareAnimationAndTarget(",
                "TryPrepareGhostAnimation(",
                "TryResolveTargetAnimator(");
            PartialClassSource.AssertCallOrder(
                coordinatorSource,
                "bool TryPrepareGhostAnimation(",
                "_pipeline.PrepareGhostModel(",
                "TryPrepareRuntimeAnimation(");
        }

        [Test]
        public void Given_EditorInteractiveImport_When_CheckingFlow_Then_PreparesNativePlaybackBeforeGhostPath()
        {
            string coordinatorSource = PartialClassSource.Read("FBXConversionCoordinator");
            int sessionStart = coordinatorSource.IndexOf(
                "public async Task<FBXConversionResult> RunSessionAsync(FBXConversionRequest request)",
                System.StringComparison.Ordinal);
            int runtimeImportStart = coordinatorSource.IndexOf(
                "ImportRuntimeModelAsync(",
                sessionStart,
                System.StringComparison.Ordinal);
            string editorEntrySource = coordinatorSource.Substring(
                sessionStart,
                runtimeImportStart - sessionStart);

            Assert.That(editorEntrySource,
                Does.Contain("_pipeline.ShouldUseEditorHumanoidPlaybackSession"));
            Assert.That(editorEntrySource,
                Does.Contain("RunEditorHumanoidPlaybackSession("));

            string driverSource = File.ReadAllText(Path.Combine(
                Directory.GetCurrentDirectory(),
                "Assets",
                "_Project",
                "Scripts",
                "Editor",
                "FBXImporter",
                "EditorHumanoidPlaybackSessionDriver.cs"));

            Assert.That(driverSource,
                Does.Contain("EditorHumanoidMotionImportController"));
            Assert.That(driverSource,
                Does.Contain("pipeline.PrepareEditorHumanoidPlayback("));
            Assert.That(driverSource, Does.Not.Contain("PrepareGhostModel("));
        }

        [Test]
        public async Task Given_StandaloneCoordinator_When_RunningMissingFileSession_Then_DelegatesToPipelineOwner()
        {
            GameObject pipelineObject = new GameObject("Pipeline");
            string missingPath = Path.Combine(
                Path.GetTempPath(),
                $"missing-{System.Guid.NewGuid():N}.fbx");
            try
            {
                FBXMotionPipeline pipeline = pipelineObject.AddComponent<FBXMotionPipeline>();
                MethodInfo ensureServicesMethod = typeof(FBXMotionPipeline).GetMethod(
                    "EnsureServicesInitialized",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                FieldInfo coordinatorField = typeof(FBXMotionPipeline).GetField(
                    "_conversionCoordinator",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                string coordinatorSource = PartialClassSource.Read("FBXConversionCoordinator");

                Assert.That(ensureServicesMethod, Is.Not.Null);
                Assert.That(coordinatorField, Is.Not.Null);
                ensureServicesMethod.Invoke(pipeline, null);
                var pipelineCoordinator = (FBXConversionCoordinator)coordinatorField.GetValue(pipeline);
                var standaloneCoordinator = new FBXConversionCoordinator(pipeline);

                Assert.That(pipelineCoordinator, Is.Not.Null);
                Assert.That(standaloneCoordinator, Is.Not.SameAs(pipelineCoordinator));
                Assert.That(coordinatorSource, Does.Contain("!ReferenceEquals(registeredCoordinator, this)"));

                string errorMessage = $"FBX 파일을 찾을 수 없습니다: {missingPath}";
                LogAssert.Expect(
                    LogType.Error,
                    $"[FBXImport] FBX 처리 실패함. 메시지={errorMessage}");

                FBXConversionResult result = await standaloneCoordinator.RunSessionAsync(
                    new FBXConversionRequest(missingPath));

                Assert.That(result.IsSuccess, Is.False);
                Assert.That(result.ErrorMessage, Is.EqualTo(errorMessage));
                Assert.That(pipeline.IsProcessing, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(pipelineObject);
            }
        }

        [Test]
        public void Given_UnusedPipelineHelpers_When_CheckingGodClassSurface_Then_LegacyMethodsAreAbsent()
        {
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

            Assert.That(typeof(FBXMotionPipeline).GetMethod("ValidateBoneMapping", privateInstance), Is.Null);
            Assert.That(typeof(FBXMotionPipeline).GetMethod("SetupGhostRetargeting", privateInstance), Is.Null);
            Assert.That(typeof(FBXMotionPipeline).GetMethod("GetHipsHeight", privateInstance), Is.Null);
        }

        private bool TryResolveTargetAnimator(
            GameObject targetObject,
            out Animator targetAnimator,
            out string errorMessage)
        {
            MethodInfo method = typeof(FBXConversionCoordinator).GetMethod(
                "TryResolveTargetAnimator",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);

            object[] arguments = { targetObject, null, string.Empty };
            bool resolved = (bool)method.Invoke(null, arguments);
            targetAnimator = (Animator)arguments[1];
            errorMessage = (string)arguments[2];
            return resolved;
        }
    }
}
