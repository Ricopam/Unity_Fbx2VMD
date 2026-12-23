using UnityEngine;
using System;

namespace FbxMotion.FBXImporter
{
    public partial class FBXMotionPipeline
    {
        private HumanoidThumbDeformationGuardOptions CreateThumbDeformationGuardOptions()
        {
            var options = new HumanoidThumbDeformationGuardOptions
            {
                ProximalMaxLocalAngle = EffectiveThumbProximalMaxLocalAngle,
                IntermediateMaxLocalAngle = ThumbIntermediateMaxLocalAngle,
                DistalMaxLocalAngle = ThumbDistalMaxLocalAngle,
                ProximalRotationOffset = ThumbRotationOffset,
                MirrorRightProximalRotationOffset = mirrorRightThumbRotationOffset,
                LeftProximalRotationOffset = LeftThumbRotationOffset,
                RightProximalRotationOffset = RightThumbRotationOffset,
                LogCorrections = logThumbLocalRotationGuardCorrections,
                ClampHumanoidThumbRotations = enableThumbLocalRotationGuard,
                SyncDetachedBaseHelpers =
                    syncDetachedThumbBaseHelpers && detachedThumbBaseHelperSyncWeight > 0f,
                SyncDetachedBaseHelperPositions = EffectiveDetachedThumbBaseHelperPositionSync,
                DetachedBaseHelperSyncWeight = detachedThumbBaseHelperSyncWeight
            };
            PopulateDetachedThumbGuardOptions(options);
            PopulateThumbWebbingOptions(options);
            return options;
        }

        private void PopulateDetachedThumbGuardOptions(
            HumanoidThumbDeformationGuardOptions options)
        {
            options.DetachedBaseHelperMaxLocalAngle = detachedThumbBaseHelperMaxLocalAngle;
            options.DetachedBaseHelperMaxPositionOffset = detachedThumbBaseHelperMaxPositionOffset;
            options.LeftDetachedBaseHelperDeltaAxisOffset = LeftDetachedThumbBaseHelperDeltaAxisOffset;
            options.RightDetachedBaseHelperDeltaAxisOffset = RightDetachedThumbBaseHelperDeltaAxisOffset;
            options.LeftDetachedBaseHelperTargetRotationOffset = LeftDetachedThumbBaseHelperTargetRotationOffset;
            options.RightDetachedBaseHelperTargetRotationOffset = RightDetachedThumbBaseHelperTargetRotationOffset;
            options.StabilizeDetachedBasePalm =
                stabilizeDetachedThumbBasePalm && detachedThumbBasePalmStabilizeWeight > 0f;
            options.DetachedBasePalmStabilizeWeight = detachedThumbBasePalmStabilizeWeight;
            options.DetachedBasePalmMaxLocalAngle = detachedThumbBasePalmMaxLocalAngle;
            options.EnableVisualLengthGuard = enableThumbVisualLengthGuard;
            options.ProjectionMinPalmNormal = EffectiveThumbProjectionMinPalmNormal;
            options.ProjectionMaxPalmNormal = ThumbProjectionMaxPalmNormal;
            options.ProjectionGuardWeight = ThumbProjectionGuardWeight;
            options.IndexMaxSpreadAngle = ThumbIndexMaxSpreadAngle;
            options.IndexSpreadGuardWeight = ThumbIndexSpreadGuardWeight;
            options.MaxSegmentBendAngle = ThumbMaxSegmentBendAngle;
            options.SegmentStraightenWeight = ThumbSegmentStraightenWeight;
        }

        private void PopulateThumbWebbingOptions(
            HumanoidThumbDeformationGuardOptions options)
        {
            options.StabilizeWebbingCrease =
                stabilizeThumbWebbingCrease && thumbWebbingCreaseStabilizeWeight > 0f;
            options.WebbingCreaseStabilizeWeight = thumbWebbingCreaseStabilizeWeight;
            options.WebbingCreaseMaxLocalAngle = thumbWebbingCreaseMaxLocalAngle;
            options.WebbingCreaseMaxPositionOffset = thumbWebbingCreaseMaxPositionOffset;
        }

    }
}
