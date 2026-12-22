using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using FbxMotion.Character;
using RootMotion;
using RootMotion.FinalIK;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// FBX를 불러와 재생 세션으로 잇는 흐름을 조정함.
    /// ConvertAsync는 요청을 검증하고 RunSessionAsync는 변환 use case 순서를 소유함.
    /// B-6d 리팩터링으로 분리함.
    /// </summary>
    public partial class FBXConversionCoordinator
    {
        private readonly FBXMotionPipeline _pipeline;
        private readonly FBXImportController _importController;
        private readonly List<BooleanFieldSnapshot> _retargetBooleanSnapshots =
            new List<BooleanFieldSnapshot>();

        private struct BooleanFieldSnapshot
        {
            public object Target;
            public FieldInfo Field;
            public bool Value;

            public BooleanFieldSnapshot(object target, FieldInfo field, bool value)
            {
                Target = target;
                Field = field;
                Value = value;
            }
        }

        public FBXConversionCoordinator(FBXMotionPipeline pipeline)
            : this(pipeline, null)
        {
        }

        internal FBXConversionCoordinator(
            FBXMotionPipeline pipeline,
            FBXImportController importController)
        {
            _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
            _importController = importController;
        }

        /// <summary>
        /// 요청을 검증하고 세션 기반 흐름에 위임함.
        /// </summary>
        public async Task<FBXConversionResult> ConvertAsync(FBXConversionRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.SourcePath))
                return FBXConversionResult.Fail("FBX 변환 요청이 비어 있습니다.");

            if (_pipeline.IsProcessing)
                return FBXConversionResult.Fail("이미 FBX 처리 중입니다.");

            try
            {
                return await RunSessionAsync(request);
            }
            catch (Exception e)
            {
                return FBXConversionResult.Fail(e.Message);
            }
        }

        private FBXConversionResult RunEditorHumanoidPlaybackSession(
            FBXConversionRequest request,
            FBXImportController importController)
        {
            return ConversionEditorHooks.HumanoidPlaybackSession?.RunSession(
                _pipeline,
                request,
                importController)
                ?? FBXConversionResult.Fail("에디터 재생 세션 드라이버가 연결되지 않았습니다.");
        }

        /// <summary>
        /// import부터 재생 준비까지의 변환 use case 순서를 조정함.
        /// </summary>
        public async Task<FBXConversionResult> RunSessionAsync(FBXConversionRequest request)
        {
            _pipeline.EnsureServicesInitialized();
            FBXConversionCoordinator registeredCoordinator = _pipeline.ConversionCoordinator;
            if (registeredCoordinator != null && !ReferenceEquals(registeredCoordinator, this))
            {
                return await registeredCoordinator.RunSessionAsync(request);
            }

            _pipeline.BeginConversionSession(System.IO.Path.GetFileName(request.SourcePath));
            FBXImportController importController = _importController ?? _pipeline.ImportController;

            try
            {
                if (_pipeline.ShouldUseEditorHumanoidPlaybackSession)
                {
                    return RunEditorHumanoidPlaybackSession(request, importController);
                }

                return await RunRuntimePlaybackSessionAsync(request, importController);
            }
            catch (Exception e)
            {
                string errorMessage = $"FBX 처리 실패: {e.Message}";
                _pipeline.FailSession(errorMessage, e);
                return FBXConversionResult.Fail(errorMessage);
            }
        }

        async Task<FBXConversionResult> RunRuntimePlaybackSessionAsync(
            FBXConversionRequest request, FBXImportController importController)
        {
            FBXModelImportResult importResult = await importController.ImportRuntimeModelAsync(request.SourcePath);
            if (!importResult.IsSuccess)
            {
                return FailWithSession(importResult.ErrorMessage);
            }

            return PrepareRuntimePlayback(
                request, importController, importResult.ImportedModel,
                importResult.OutputBaseName);
        }

        private FBXConversionResult PrepareRuntimePlayback(
            FBXConversionRequest request,
            FBXImportController importController,
            GameObject importedModel,
            string outputBaseName)
        {
            if (!TryPrepareAnimationAndTarget(
                    importController,
                    importedModel,
                    _pipeline.targetCharacter,
                    out AnimationClip targetClip,
                    out Animator targetAnimator,
                    out string errorMessage))
            {
                return FailWithSession(errorMessage);
            }

            _pipeline.PrepareRuntimeHumanoidPlayback(
                targetAnimator,
                targetClip,
                outputBaseName,
                importedModel,
                request.SourcePath);
            return FBXConversionResult.Succeed(outputBaseName);
        }

        private FBXConversionResult FailWithSession(string errorMessage)
        {
            _pipeline.FailSession(errorMessage);
            return FBXConversionResult.Fail(errorMessage);
        }

        private bool TryPrepareAnimationAndTarget(
            FBXImportController importController,
            GameObject importedModel,
            GameObject targetObject,
            out AnimationClip targetClip,
            out Animator targetAnimator,
            out string errorMessage)
        {
            if (!TryPrepareGhostAnimation(
                    importController,
                    importedModel,
                    out targetClip,
                    out errorMessage))
            {
                targetAnimator = null;
                return false;
            }
            return TryResolveTargetAnimator(
                targetObject, out targetAnimator, out errorMessage);
        }

        bool TryPrepareGhostAnimation(
            FBXImportController importController,
            GameObject importedModel,
            out AnimationClip targetClip,
            out string errorMessage)
        {
            _pipeline.PrepareGhostModel(importedModel);
            return importController.TryPrepareRuntimeAnimation(
                importedModel,
                _pipeline.showRuntimeAnimationLog,
                out _,
                out _,
                out targetClip,
                out errorMessage);
        }
    }
}
