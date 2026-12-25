using System;
using System.IO;
using System.Security.Cryptography;
using RootMotion.FinalIK;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    internal sealed partial class HumanoidMotionPlaybackController
    {
        // 다리가 거의 펴져 자세에서 구한 굽힘면이 불안정해지는 기준(사인값, 약 1도).
        private const float MinimumStablePlanBendSine = 0.0175f;
        // 지면을 찾지 못한 밑창에 기록하는 높이. 접지로 넣는 가장 높은 높이(체형 배율 × 0.08m)보다 충분히 큼.
        private const float AirborneSoleHeightMeters = 10f;
        private const string UncorrectedLegsCacheIdentity = "\nclip-foot-plan:none";
        private const string FrameEditsCacheIdentityPrefix = "\nframe-edits:";
        // 발 IK의 무릎 상한이나 다리 길이·골반 처리를 바꾸면 번호를 올려 이전 다리로 구운 표면 보정을 버림.
        private const string FootIkCacheIdentity = "\nfoot-ik:1";

        private sealed class PlanLeg
        {
            internal Transform Upper, Lower, Foot, Toes;
            internal float Length;
            // 허벅지 로컬 공간의 해부학 기준 굽힘 법선. 구하지 못하면 0이며 자세에서 구한 방향만 씀.
            internal Vector3 BendReference;
            // 계획이 다리를 풀기 전의 로컬 회전(허벅지·정강이·발). 푼 적이 없으면 null.
            internal Quaternion[] LocalRotationsBeforeSolve;
            // 앞꿈치로 디딘 신발에 더할 각. 원본 발끝이나 신발 모양을 읽지 못하면 null이며 신발 각을 바꾸지 않음.
            internal ClipFootRollPose Roll;
        }

        private ClipFootPlan _clipFootPlan;
        private string _clipFootPlanCacheIdentity = string.Empty;
        private Transform _planRoot, _planHips;
        // 계획이 골반을 내리기 전의 로컬 위치. 내린 적이 없으면 null.
        private Vector3? _planHipsLocalPositionBeforeDrop;
        private PlanLeg[] _planLegs;
        // 지면을 한 번도 찾지 못해 계획을 만들지 못했는지 여부. 화면의 '지면 없음' 경고에 씀.
        private bool _isClipFootPlanGroundMissing;
        // 하체 보정을 켠 채 계획 준비에 실패했는지 여부(지면 없음 제외). 화면의 '준비 실패' 경고에 씀.
        private bool _isClipFootPlanPreparationFailed;

        // 하체 보정을 끄면(접지 반응 끔) 계획을 적용하지 않아 끔/켬 비교 장면이 보정 전 다리로 나옴.
        // 계획을 만들지 못한 경우(본 누락·지면 없음)도 하체 접지를 보정하지 않고 보정 전 자세로 재생함.
        // 보정 전 자세는 발 IK까지 적용된 자세임. 발 IK는 접지가 아니라 리타게팅의 일부라 하체 보정과 따로 켜고 끔.
        // 프레임 편집이 생겨도 계획을 유지함: 편집 한 번에 클립 전체의 접지 방식이 바뀌면 고치지 않은 프레임의 다리까지 달라지기 때문.
        // 계획은 편집 전 자세로 만든 값이라, 다리·골반을 직접 고친 프레임은 고친 발목 위치에 계획 이동량만 더해지고 바닥에 다시 맞춰지지 않음.
        internal bool IsClipFootPlanActive => _clipFootPlan != null && _isGroundResponseEnabled;

        /// <summary>
        /// 클립 전 프레임의 보정 전 다리 궤적과 밑창 높이를 기록해 발 이동량·골반 하강 계획을 만듦.
        /// 계획은 프레임 번호로만 조회하므로 탐색·역재생에서도 결과가 같음.
        /// </summary>
        internal void PrepareClipFootPlan(Animator animator)
        {
            ClearClipFootPlan();
            // 준비는 프레임 편집 문서를 비운 직후에만 불리므로 계획은 항상 편집 전 자세 기준임.
            bool canPrepare = State == HumanoidMotionPlaybackState.Ready && _isGroundResponseEnabled &&
                animator != null && animator.isHuman;
            if (!canPrepare || !TryResolvePlanLegs(animator))
            {
                // 일부만 찾은 다리 본을 남기면 무보정 재생의 굽힘 방향 측정이 빈 본을 읽으므로 비움.
                ClearClipFootPlan();
                // 하체 보정을 꺼서 건너뛴 준비는 실패가 아님.
                _isClipFootPlanPreparationFailed = _isGroundResponseEnabled;
                // 이 경로는 자세를 다시 평가하지 않으므로, 다음 탐색·재생 전에도 화면이 실패를 알 수 있게 바로 적음.
                if (_isClipFootPlanPreparationFailed)
                    LastGroundingStatus = HumanoidFootGroundingStatus.PreparationFailed;
                Debug.LogWarning("클립 전체 발 계획을 준비할 수 없어 하체 접지를 보정하지 않고 재생합니다(준비 상태·접지 반응·발가락을 포함한 다리 본 확인).");
                return;
            }

            float savedTime = CurrentTimeSeconds;
            var soles = new HumanoidFootSoleSampler[2];
            try
            {
                ClipFootSolveInput input = RecordClipFootInput(animator, soles, out _isClipFootPlanGroundMissing);
                if (input == null)
                {
                    _isClipFootPlanPreparationFailed = !_isClipFootPlanGroundMissing;
                    Debug.LogWarning("클립 전체 발 계획용 자세·밑창 측정에 실패했거나 지면이 없어 하체 접지를 보정하지 않고 재생합니다.");
                    return;
                }
                _clipFootPlan = ClipFootSolver.Solve(input);
                _clipFootPlanCacheIdentity = HashClipFootPlan(_clipFootPlan);
            }
            finally
            {
                foreach (HumanoidFootSoleSampler sole in soles) sole?.Dispose();
                Seek(savedTime);
            }
        }

        private bool TryResolvePlanLegs(Animator animator)
        {
            _planRoot = animator.transform;
            _planHips = animator.GetBoneTransform(HumanBodyBones.Hips);
            _planLegs = new[]
            {
                ResolvePlanLeg(animator, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg,
                    HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes),
                ResolvePlanLeg(animator, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg,
                    HumanBodyBones.RightFoot, HumanBodyBones.RightToes),
            };
            if (_planHips == null || _planLegs[0] == null || _planLegs[1] == null)
                return false;
            if (HumanoidLegBendCalibration.TryCapture(animator, out Vector3 leftReference, out Vector3 rightReference))
            {
                _planLegs[0].BendReference = leftReference;
                _planLegs[1].BendReference = rightReference;
            }
            else
                Debug.LogWarning("무릎 기준 굽힘 방향을 구하지 못해 클립 전체 발 계획이 자세에서 구한 방향만 씁니다(뒤로 꺾인 무릎이 보정되지 않을 수 있음).");
            return true;
        }

        private static PlanLeg ResolvePlanLeg(Animator animator, HumanBodyBones upper, HumanBodyBones lower,
            HumanBodyBones foot, HumanBodyBones toes)
        {
            var leg = new PlanLeg
            {
                Upper = animator.GetBoneTransform(upper), Lower = animator.GetBoneTransform(lower),
                Foot = animator.GetBoneTransform(foot), Toes = animator.GetBoneTransform(toes),
            };
            bool isComplete = leg.Upper != null && leg.Lower != null && leg.Foot != null && leg.Toes != null;
            if (!isComplete)
                return null;
            leg.Length = Vector3.Distance(leg.Upper.position, leg.Lower.position) +
                Vector3.Distance(leg.Lower.position, leg.Foot.position);
            return leg;
        }

        // 한 프레임이라도 자세 평가나 밑창 측정에 실패하거나 지면이 전혀 없으면 null을 돌려 계획 없이(보정 없이) 재생하게 함.
        private ClipFootSolveInput RecordClipFootInput(Animator animator, HumanoidFootSoleSampler[] soles,
            out bool isGroundMissing)
        {
            isGroundMissing = false;
            int count = LastFrameIndex + 1;
            var input = new ClipFootSolveInput
            {
                UpperLegs = new[] { new Vector3[count], new Vector3[count] },
                Ankles = new[] { new Vector3[count], new Vector3[count] },
                Toes = new[] { new Vector3[count], new Vector3[count] },
                SoleHeights = new[] { new float[count], new float[count] },
                LegLengths = new float[2],
                FrameRate = ClipFrameRate,
                BodyScale = animator.humanScale,
            };
            SkinnedMeshRenderer[] renderers = animator.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            // 원본 모델 없이 준비한 재생은 원본 발끝이 없어 대상 자세로 접지를 판정하고 신발 각도 바꾸지 않음.
            if (_poseReferencePlayer.IsInitialized && !TryPrepareSourceContact(animator, renderers, input))
                return null;
            // 지면 탐색이 캐릭터 본 이동을 따라가도록 물리 변환을 한 번 맞춤(지면은 정지해 있음).
            Physics.SyncTransforms();
            bool hasAnyGround = false;
            for (int frame = 0; frame < count; frame++)
            {
                if (!TryEvaluatePlanFrame(frame))
                    return null;
                for (int side = 0; side < 2; side++)
                {
                    PlanLeg leg = _planLegs[side];
                    if (frame == 0)
                    {
                        // 고른 밑창 정점은 클립 내내 씀. 신발 모양을 읽지 못한 발은 첫 프레임 자세에서 고름.
                        bool hasSole = leg.Roll != null ? leg.Roll.TryCreateSole(renderers, out soles[side])
                            : HumanoidFootSoleSampler.TryCreate(leg.Foot, leg.Toes, renderers, Vector3.up, out soles[side]);
                        if (!hasSole) return null;
                    }
                    leg.Roll?.Apply(frame, frame, 0f);
                    leg.Roll?.RecordTip(frame);
                    if (!TryMeasureSoleHeight(soles[side], out input.SoleHeights[side][frame], out bool hasGround))
                        return null;
                    hasAnyGround |= hasGround;
                    input.UpperLegs[side][frame] = leg.Upper.position;
                    input.Ankles[side][frame] = leg.Foot.position;
                    input.Toes[side][frame] = leg.Toes.position;
                    input.LegLengths[side] = leg.Length;
                }
            }
            for (int side = 0; side < 2; side++)
                if (_planLegs[side].Roll != null)
                    input.Toes[side] = _planLegs[side].Roll.BuildGripPath(input.Toes[side]);
            // 지면이 한 번도 잡히지 않은 씬에서는 계획이 할 일이 없으므로 만들지 않음.
            isGroundMissing = !hasAnyGround;
            return hasAnyGround ? input : null;
        }

        private bool TryEvaluatePlanFrame(int frame)
        {
            CurrentTimeSeconds = HumanoidMotionFrameCalculator.CalculateTimeSeconds(frame, ClipLengthSeconds, ClipFrameRate);
            return EvaluateCurrentPoseWithCorrection(applyFootStabilization: false);
        }

        // 클립을 먼저 한 번 훑어 원본 발끝으로 접지 판정 입력을 만들고, 앞꿈치로 디딘 신발에 더할 각을 정함. 자세 평가에 실패하면 false.
        // 밑창 높이는 그 각을 더한 자세에서 재야 하므로 기록과 한 번에 훑을 수 없음.
        private bool TryPrepareSourceContact(Animator animator, SkinnedMeshRenderer[] renderers, ClipFootSolveInput input)
        {
            int count = input.FrameCount;
            Vector3[][] toes = { new Vector3[count], new Vector3[count] };
            float[][] heights = { new float[count], new float[count] };
            ClipFootRollPose[] rolls =
            {
                ClipFootRollPose.TryCreate(HumanoidShoeVertices.Collect(animator, renderers, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes), count),
                ClipFootRollPose.TryCreate(HumanoidShoeVertices.Collect(animator, renderers, HumanBodyBones.RightFoot, HumanBodyBones.RightToes), count),
            };
            for (int frame = 0; frame < count; frame++)
            {
                if (!TryEvaluatePlanFrame(frame))
                    return false;
                if (_poseReferencePlayer.SourceHumanScale <= 0f || !RecordSourceToes(frame, toes, heights))
                {
                    Debug.LogWarning("원본 뼈대의 발끝을 읽지 못해 대상 자세로 접지를 판정합니다(원본 모델의 발가락 본 누락 또는 유한하지 않은 발끝 위치). 발 길이 비율이 다른 모델은 디딘 발이 뜰 수 있습니다.");
                    return true;
                }
                foreach (ClipFootRollPose roll in rolls) roll?.RecordPitch(frame);
            }
            AttachSourceContact(input, toes, heights);
            for (int side = 0; side < 2; side++)
            {
                if (rolls[side] == null)
                    Debug.LogWarning($"{(side == 0 ? "왼발" : "오른발")}의 신발 정점이나 앞코를 찾지 못해 신발 각을 바꾸지 않고 재생합니다. 뒤꿈치를 들고 버틸 때 발볼이 크게 꺾여 보일 수 있습니다.");
                rolls[side]?.Solve(input, side);
                _planLegs[side].Roll = rolls[side];
            }
            return true;
        }

        private bool RecordSourceToes(int frame, Vector3[][] toes, float[][] heights)
        {
            if (!_poseReferencePlayer.TryEvaluateToesAt(CurrentTimeSeconds, out toes[0][frame], out toes[1][frame],
                    out Vector2 frameHeights))
                return false;
            heights[0][frame] = frameHeights.x;
            heights[1][frame] = frameHeights.y;
            return true;
        }

        // 원본 발끝 높이를 원본 바닥 기준으로 바꿔 접지 판정 입력으로 넘김.
        private void AttachSourceContact(ClipFootSolveInput input, Vector3[][] toes, float[][] heights)
        {
            float floor = ClipFootContactLabeler.ResolveSourceFloorHeight(heights[0], heights[1]);
            foreach (float[] sideHeights in heights)
                for (int frame = 0; frame < sideHeights.Length; frame++)
                    sideHeights[frame] -= floor;
            input.SourceToes = toes;
            input.SourceToeHeights = heights;
            input.SourceBodyScale = _poseReferencePlayer.SourceHumanScale;
        }

        // 가장 낮은 밑창 점이 그 아래 지면에서 떨어진 높이(m). 음수면 관통.
        private bool TryMeasureSoleHeight(HumanoidFootSoleSampler sole, out float height, out bool hasGround)
        {
            hasGround = false;
            // 지면 탐색 거리 밖까지 든 발은 접지도 관통도 아니므로 공중 높이로 기록함.
            height = AirborneSoleHeightMeters;
            if (!sole.TrySample() || !sole.TrySelectContact(false, Vector3.up, out _, out Vector3 rear) ||
                !sole.TrySelectContact(true, Vector3.up, out _, out Vector3 front))
                return false;
            Vector3 lowest = rear.y <= front.y ? rear : front;
            hasGround = _groundResponse.TryFindGround(lowest, out RaycastHit ground);
            if (hasGround)
                height = Vector3.Dot(lowest - ground.point, ground.normal);
            return true;
        }

        // 신발 각을 더한 뒤, 보정 전 자세의 발목에 계획된 이동량을 더한 곳으로 다리를 풂. 다리를 푸는 동안 발 회전은 그대로 둠.
        private void ApplyClipFootPlan(Vector3 leftBendNormal, Vector3 rightBendNormal)
        {
            float frame = CurrentTimeSeconds * ClipFrameRate;
            int last = _clipFootPlan.PelvisDrop.Length - 1;
            int before = Mathf.Clamp(Mathf.FloorToInt(frame), 0, last), after = Mathf.Min(before + 1, last);
            float blend = Mathf.Clamp01(frame - before);
            foreach (PlanLeg leg in _planLegs) leg.Roll?.Apply(before, after, blend);
            // 골반을 내리기 전의 발목 위치가 목표의 기준임.
            Vector3 leftTarget = _planLegs[0].Foot.position + Vector3.Lerp(
                _clipFootPlan.FootOffsets[0][before], _clipFootPlan.FootOffsets[0][after], blend);
            Vector3 rightTarget = _planLegs[1].Foot.position + Vector3.Lerp(
                _clipFootPlan.FootOffsets[1][before], _clipFootPlan.FootOffsets[1][after], blend);
            _planHipsLocalPositionBeforeDrop = _planHips.localPosition;
            _planHips.position += Vector3.down *
                Mathf.Lerp(_clipFootPlan.PelvisDrop[before], _clipFootPlan.PelvisDrop[after], blend);
            MovePlanFoot(_planLegs[0], leftTarget, leftBendNormal);
            MovePlanFoot(_planLegs[1], rightTarget, rightBendNormal);
            LastGroundingStatus = HumanoidFootGroundingStatus.Applied;
        }

        // 원본 평가 직후의 굽힘면 법선(허벅지×정강이). 거의 펴진 다리에서 풀이 방향의 폴백으로 씀.
        private static Vector3 CapturePlanBendNormal(PlanLeg leg) =>
            Vector3.Cross(leg.Lower.position - leg.Upper.position, leg.Foot.position - leg.Lower.position);

        private static bool IsFinite(Vector3 value) =>
            float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        private void MovePlanFoot(PlanLeg leg, Vector3 target, Vector3 capturedBendNormal)
        {
            Vector3 upper = leg.Lower.position - leg.Upper.position, lower = leg.Foot.position - leg.Lower.position;
            Vector3 bendNormal = Vector3.Cross(upper, lower);
            bool isPoseNormalStable = bendNormal.magnitude >= upper.magnitude * lower.magnitude * MinimumStablePlanBendSine;
            // 거의 펴진 다리는 원본 평가 직후 잡아 둔 굽힘 방향을, 그것도 없으면 캐릭터 오른쪽 축을 씀.
            if (!isPoseNormalStable)
                bendNormal = capturedBendNormal.sqrMagnitude > 0.00000001f ? capturedBendNormal : _planRoot.right;
            // 골반 하강 상한 때문에 닿지 않는 목표는 다리가 닿는 데까지만 가고 남는 거리는 발 미끄럼으로 둠.
            // 원본보다 더 펴지 않아 무릎이 완전히 펴지며 튀는 것을 막음.
            Vector3 toTarget = target - leg.Upper.position;
            float reach = Mathf.Max(ClipFootSolver.MaximumLegExtension * leg.Length,
                (leg.Foot.position - leg.Upper.position).magnitude);
            if (toTarget.magnitude > reach)
                target = leg.Upper.position + toTarget.normalized * reach;
            // 보정 전 자세의 무릎이 뒤로 꺾여 있으면(발 IK를 끈 YYB/satisfaction_2 f870~894 오른쪽) 그 방향 그대로 풀 때 발을 올릴수록
            // 더 뒤로 꺾이므로, 해부학 기준 정합으로 굽힘면을 무릎 앞쪽에 맞춤.
            Vector3 alignedBendNormal = Vector3.zero;
            bool isAligned = leg.BendReference != Vector3.zero && HumanoidLegPoseSolver.TryCalculateBendNormal(
                upper, lower, target - leg.Upper.position, leg.Upper.rotation * leg.BendReference,
                out alignedBendNormal, out _);
            if (isAligned)
                bendNormal = alignedBendNormal;
            Quaternion footRotation = leg.Foot.rotation;
            leg.LocalRotationsBeforeSolve = new[] { leg.Upper.localRotation, leg.Lower.localRotation, leg.Foot.localRotation };
            IKSolverTrigonometric.Solve(leg.Upper, leg.Lower, leg.Foot, target, bendNormal, 1f);
            leg.Foot.rotation = footRotation;
        }

        // 표면 보정 캐시가 다른 하체 자세의 결과를 재사용하지 않도록 계획 내용을 키에 넣음.
        // 계획을 적용하지 않는 동안은 다리가 보정 전 자세이므로 계획으로 구운 결과와 섞이지 않게 따로 표시함.
        private string GetClipFootPlanCacheIdentity() =>
            IsClipFootPlanActive ? _clipFootPlanCacheIdentity : UncorrectedLegsCacheIdentity;

        // 표면 보정 캐시 키에 넣는 자세 식별자. 같은 클립이라도 하체 계획·손·소매 보정·프레임 편집이 다르면 자세가 달라짐.
        internal string GetNativePoseCacheIdentity()
        {
            string identity = GetHandPushoutCacheIdentity() + GetSleeveFlapCacheIdentity() + GetClipFootPlanCacheIdentity();
            // 발 계획을 쓰지 않거나 이동량이 같아도 발 IK를 켜면 다리 자세가 다르므로, 끄고 구운 결과와 섞이지 않게 함.
            if (_player.IsFootIkEnabled) identity += FootIkCacheIdentity;
            // 발 계획은 프레임 편집 중에도 같은 식별자를 내므로, 편집 전이나 다른 편집으로 구운 결과와 섞이지 않게 편집 내용을 키에 넣음.
            bool hasFrameEdits = _poseCorrectionDocument != null && _poseCorrectionDocument.FrameCount > 0;
            return hasFrameEdits ? identity + FrameEditsCacheIdentityPrefix + JsonUtility.ToJson(_poseCorrectionDocument) : identity;
        }

        private string HashClipFootPlan(ClipFootPlan plan)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            foreach (float drop in plan.PelvisDrop) writer.Write(drop);
            foreach (Vector3[] offsets in plan.FootOffsets)
                foreach (Vector3 offset in offsets)
                {
                    writer.Write(offset.x);
                    writer.Write(offset.y);
                    writer.Write(offset.z);
                }
            foreach (PlanLeg leg in _planLegs) leg.Roll?.WriteCacheIdentity(writer);
            writer.Flush();
            stream.Position = 0;
            using var hash = SHA256.Create();
            // 계획 값이 같아도 다리 풀이 방식이 바뀌면 하체 자세가 달라지므로 적용 방식 판 번호를 함께 넣음
            // (2: 해부학 기준 굽힘 정합, 3: 골반 하강 누적 방지, 4: 굽힘 기준을 근육 중립 자세에서 취득,
            // 5: 앞꿈치로 디딘 신발 각을 더함 — 이전 발 자세로 구운 캐시를 버림).
            return "\nclip-foot-plan:5:" + BitConverter.ToString(hash.ComputeHash(stream));
        }

        // 재생기가 값이 바뀌지 않은 본을 다시 쓰지 않는 모델(testPrefab)에서는 계획이 옮긴 골반·다리·신발이 남아
        // 평가마다 누적되므로, 다음 평가 전에 계획 적용 전 자세로 되돌림.
        private void RestoreClipFootPlanPose()
        {
            if (_planHips != null && _planHipsLocalPositionBeforeDrop.HasValue)
                _planHips.localPosition = _planHipsLocalPositionBeforeDrop.Value;
            _planHipsLocalPositionBeforeDrop = null;
            if (_planLegs == null)
                return;
            foreach (PlanLeg leg in _planLegs)
            {
                bool canRestore = leg?.LocalRotationsBeforeSolve != null && leg.Upper != null && leg.Lower != null && leg.Foot != null;
                if (canRestore)
                {
                    leg.Upper.localRotation = leg.LocalRotationsBeforeSolve[0];
                    leg.Lower.localRotation = leg.LocalRotationsBeforeSolve[1];
                    leg.Foot.localRotation = leg.LocalRotationsBeforeSolve[2];
                }
                if (leg == null)
                    continue;
                leg.LocalRotationsBeforeSolve = null;
                // 신발 각은 다리를 풀기 전에 더했으므로 다리를 되돌린 다음에 되돌림.
                leg.Roll?.Restore();
            }
        }

        private void ClearClipFootPlan()
        {
            RestoreClipFootPlanPose();
            _clipFootPlan = null;
            _clipFootPlanCacheIdentity = string.Empty;
            _isClipFootPlanGroundMissing = false;
            _isClipFootPlanPreparationFailed = false;
            _planLegs = null;
            _planRoot = _planHips = null;
        }
    }
}
