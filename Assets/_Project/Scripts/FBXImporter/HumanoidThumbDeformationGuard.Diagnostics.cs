using UnityEngine;

namespace FbxMotion.FBXImporter
{
    public partial class HumanoidThumbDeformationGuard
    {
        // E2E가 Guard 바인딩과 실제 보정 실행 여부를 증명할 수 있게 읽기 전용 진단을 제공함.
        internal int CapturedThumbBaselineBoneCount => _initialLocalRotations.Count;
        internal int LastFrameCorrectionCount => _lastFrameCorrectionCount;
        internal int CorrectionsAppliedTotal => _correctionsAppliedTotal;
        internal int FramesWithCorrections => _framesWithCorrections;
        internal bool HasBoundAnimator => targetAnimator != null;
    }
}
