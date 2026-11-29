using System.Collections.Generic;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// 신발 가중치 혼합 띠가 넓은 모델의 발가락 위로 젖힘 한계를 줄인 런타임 Avatar를 대상에 적용하고 복원함.
    /// 리타깃 근육값이 한계에 비례해 각도로 바뀌므로 매 프레임 보정 없이 이후 단계가 같은 발가락 각도를 봄.
    /// </summary>
    internal sealed class HumanoidToeFlexLimit
    {
        // Unity Humanoid 발가락 위아래 근육 기본 범위(도).
        internal const float DefaultUpLimitDeg = 50f;
        // 사람 신발이 접히는 영역 폭(발 길이 대비). 이보다 넓게 섞이는 모델만 한계를 줄임.
        internal const float ReferenceBandWidth = 0.14f;
        // 30도는 앞꿈치가 약 23도 비스듬히 닿아 35/40/45 비교 후 사용자 선택(2026-11-29)으로 40도.
        internal const float MinimumUpLimitDeg = 40f;
        private const int BandBinCount = 20;
        private const int MinimumSampleCount = 50;
        private const float BandStartWeight = 0.1f;
        private const float BandEndWeight = 0.9f;
        private const float MinimumFootWeight = 0.95f;

        private Animator _animator;
        private Avatar _originalAvatar;
        private Avatar _limitedAvatar;
        private Avatar _limitedSource;
        private float _limitedLeftDeg;
        private float _limitedRightDeg;

        internal readonly struct Band
        {
            internal readonly bool IsValid;
            internal readonly float Start;
            internal readonly float End;
            internal float Width => End - Start;

            internal Band(float start, float end)
            {
                IsValid = true;
                Start = start;
                End = end;
            }
        }

        // 발 뒤(0)~앞(1) 진행 위치별 발가락 가중치 비율로 혼합 띠를 구함.
        // 완전한 발가락 구간이 없거나 뒤꿈치 쪽 1/4에 발가락 가중치가 있으면 판정 불가로 둠.
        internal static Band MeasureBand(IReadOnlyList<float> progress, IReadOnlyList<float> toeWeights)
        {
            if (progress == null || toeWeights == null || progress.Count != toeWeights.Count ||
                progress.Count < MinimumSampleCount)
                return default;
            float[] means = AverageByBin(progress, toeWeights);
            int start = -1, end = -1;
            for (int bin = 0; bin < BandBinCount && end < 0; bin++)
            {
                float mean = means[bin];
                if (float.IsNaN(mean)) continue;
                bool isHeelQuarter = bin < BandBinCount / 4;
                if (isHeelQuarter && mean >= BandStartWeight) return default;
                if (start < 0 && mean >= BandStartWeight) start = bin;
                if (mean >= BandEndWeight) end = bin;
            }
            if (start < 0 || end < 0) return default;
            return new Band((start + 0.5f) / BandBinCount, (end + 0.5f) / BandBinCount);
        }

        // 진행 위치 구간별 발가락 가중치 평균. 정점이 없는 구간은 NaN.
        private static float[] AverageByBin(IReadOnlyList<float> progress, IReadOnlyList<float> toeWeights)
        {
            var sums = new float[BandBinCount];
            var counts = new int[BandBinCount];
            for (int i = 0; i < progress.Count; i++)
            {
                int bin = Mathf.Clamp((int)(progress[i] * BandBinCount), 0, BandBinCount - 1);
                sums[bin] += toeWeights[i];
                counts[bin]++;
            }
            for (int bin = 0; bin < BandBinCount; bin++)
                sums[bin] = counts[bin] > 0 ? sums[bin] / counts[bin] : float.NaN;
            return sums;
        }

        // 띠가 기준보다 넓을수록 위로 젖힘 한계를 비례로 줄이고, 판정 불가면 기본 한계를 유지함.
        internal static float ResolveUpLimit(Band band)
        {
            if (!band.IsValid || band.Width <= ReferenceBandWidth)
                return DefaultUpLimitDeg;
            return Mathf.Clamp(DefaultUpLimitDeg * ReferenceBandWidth / band.Width,
                MinimumUpLimitDeg, DefaultUpLimitDeg);
        }

        internal float LeftUpLimitDeg { get; private set; } = DefaultUpLimitDeg;
        internal float RightUpLimitDeg { get; private set; } = DefaultUpLimitDeg;

        // 두 발 모두 기본 한계면 Avatar를 바꾸지 않음. 원본 Avatar는 Restore에서 되돌림.
        // 외부 코드가 준비 중 Avatar 참조를 보관했다가 되써도 유효하도록 만든 Avatar는 파괴하지 않고
        // 같은 원본·한계면 재사용하며, 다른 원본으로 바뀔 때만 교체함.
        internal void Apply(Animator animator)
        {
            Restore();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                return;
            Avatar source = animator.avatar == _limitedAvatar ? _limitedSource : animator.avatar;
            LeftUpLimitDeg = ResolveUpLimit(MeasureFoot(animator, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes));
            RightUpLimitDeg = ResolveUpLimit(MeasureFoot(animator, HumanBodyBones.RightFoot, HumanBodyBones.RightToes));
            bool isUnchanged = LeftUpLimitDeg >= DefaultUpLimitDeg && RightUpLimitDeg >= DefaultUpLimitDeg;
            if (isUnchanged)
            {
                if (animator.avatar != source) SwapAvatarPreservingPose(animator, source);
                return;
            }
            if (!TryPrepareLimitedAvatar(animator, source))
            {
                LeftUpLimitDeg = RightUpLimitDeg = DefaultUpLimitDeg;
                Debug.LogWarning("[HumanoidToeFlexLimit] 발가락 한계 Avatar를 만들지 못해 원본 Avatar를 유지합니다.");
                return;
            }
            _animator = animator;
            _originalAvatar = source;
            SwapAvatarPreservingPose(animator, _limitedAvatar);
        }

        internal void Restore()
        {
            if (_animator != null && _animator.avatar == _limitedAvatar)
                SwapAvatarPreservingPose(_animator, _originalAvatar);
            _animator = null;
            _originalAvatar = null;
            LeftUpLimitDeg = RightUpLimitDeg = DefaultUpLimitDeg;
        }

        private bool TryPrepareLimitedAvatar(Animator animator, Avatar source)
        {
            bool canReuse = _limitedAvatar != null && _limitedSource == source &&
                _limitedLeftDeg == LeftUpLimitDeg && _limitedRightDeg == RightUpLimitDeg;
            if (canReuse) return true;
            Avatar limited = BuildLimitedAvatar(animator, source, LeftUpLimitDeg, RightUpLimitDeg);
            if (limited == null || !limited.isValid || !limited.isHuman)
            {
                DestroyAvatar(limited);
                return false;
            }
            limited.name = source.name + "_ToeFlex";
            DestroyAvatar(_limitedAvatar);
            _limitedAvatar = limited;
            _limitedSource = source;
            _limitedLeftDeg = LeftUpLimitDeg;
            _limitedRightDeg = RightUpLimitDeg;
            return true;
        }

        // 원본 Avatar 설정을 복사해 양쪽 발가락 한계만 바꾼 Avatar를 만듦(원본 에셋 불변).
        private static Avatar BuildLimitedAvatar(Animator animator, Avatar source,
            float leftUpLimitDeg, float rightUpLimitDeg)
        {
            HumanDescription description = source.humanDescription;
            HumanBone[] bones = (HumanBone[])description.human.Clone();
            for (int i = 0; i < bones.Length; i++)
            {
                if (bones[i].humanName == "LeftToes") bones[i].limit = LimitToeUp(bones[i].limit, leftUpLimitDeg);
                else if (bones[i].humanName == "RightToes") bones[i].limit = LimitToeUp(bones[i].limit, rightUpLimitDeg);
            }
            description.human = bones;
            return AvatarBuilder.BuildHumanAvatar(animator.gameObject, description);
        }

        // 근육값 음수가 발가락 위로이므로 min.z만 줄이고, 모델이 정한 나머지 한계는 유지함.
        private static HumanLimit LimitToeUp(HumanLimit limit, float upLimitDeg)
        {
            if (limit.useDefaultValues)
            {
                limit.min = new Vector3(0f, 0f, -DefaultUpLimitDeg);
                limit.max = new Vector3(0f, 0f, DefaultUpLimitDeg);
                limit.center = Vector3.zero;
                limit.useDefaultValues = false;
            }
            Vector3 min = limit.min;
            min.z = Mathf.Max(min.z, -upLimitDeg);
            limit.min = min;
            return limit;
        }

        // 바인드 자세 메시 정점을 쓰므로 준비 시점의 재생 자세와 무관하게 같은 결과를 냄.
        private static Band MeasureFoot(Animator animator, HumanBodyBones footBone, HumanBodyBones toesBone)
        {
            Transform foot = animator.GetBoneTransform(footBone);
            Transform toes = animator.GetBoneTransform(toesBone);
            if (foot == null || toes == null || !toes.IsChildOf(foot)) return default;
            var positions = new List<float>();
            var toeWeights = new List<float>();
            foreach (SkinnedMeshRenderer renderer in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                CollectFootSamples(renderer, foot, toes, animator.transform.up, positions, toeWeights);
            if (positions.Count == 0) return default;
            float back = float.PositiveInfinity, front = float.NegativeInfinity;
            foreach (float value in positions) { back = Mathf.Min(back, value); front = Mathf.Max(front, value); }
            float length = front - back;
            if (length <= 0.000001f) return default;
            for (int i = 0; i < positions.Count; i++) positions[i] = (positions[i] - back) / length;
            return MeasureBand(positions, toeWeights);
        }

        // 렌더러별 바인드 포즈에서 발→발가락 방향(지면 투영)의 진행 위치와 발가락 가중치 비율을 모음.
        private static void CollectFootSamples(SkinnedMeshRenderer renderer, Transform foot, Transform toes,
            Vector3 up, List<float> positions, List<float> toeWeights)
        {
            Mesh mesh = renderer != null ? renderer.sharedMesh : null;
            Transform[] bones = renderer != null ? renderer.bones : null;
            if (mesh == null || bones == null) return;
            int footIndex = System.Array.IndexOf(bones, foot);
            int toesIndex = System.Array.IndexOf(bones, toes);
            // 빌드에서 Read/Write가 꺼진 메시는 읽을 수 없어 오류 로그 없이 건너뜀(Editor는 읽기 가능).
            bool canRead = mesh.isReadable || Application.isEditor;
            if (footIndex < 0 || toesIndex < 0 || !canRead) return;
            Matrix4x4[] bindposes = mesh.bindposes;
            BoneWeight[] weights = mesh.boneWeights;
            if (footIndex < 0 || toesIndex < 0 || bindposes.Length != bones.Length ||
                weights.Length != mesh.vertexCount) return;
            Matrix4x4 meshToWorld = renderer.transform.localToWorldMatrix;
            Vector3 footBind = meshToWorld.MultiplyPoint3x4(bindposes[footIndex].inverse.GetColumn(3));
            Vector3 toesBind = meshToWorld.MultiplyPoint3x4(bindposes[toesIndex].inverse.GetColumn(3));
            Vector3 forward = Vector3.ProjectOnPlane(toesBind - footBind, up);
            if (forward.sqrMagnitude < 0.00000001f) return;
            forward.Normalize();
            Vector3[] vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                SplitFootWeight(bones, weights[i], foot, toes, out float footOnly, out float toe);
                float total = footOnly + toe;
                if (total < MinimumFootWeight) continue;
                Vector3 world = meshToWorld.MultiplyPoint3x4(vertices[i]);
                positions.Add(Vector3.Dot(world - footBind, forward));
                toeWeights.Add(toe / total);
            }
        }

        // 정점 가중치를 발 본(발가락 제외)과 발가락 본 이하로 나눠 합산함.
        private static void SplitFootWeight(Transform[] bones, BoneWeight w, Transform foot, Transform toes,
            out float footWeight, out float toeWeight)
        {
            footWeight = 0f;
            toeWeight = 0f;
            Accumulate(bones, w.boneIndex0, w.weight0, foot, toes, ref footWeight, ref toeWeight);
            Accumulate(bones, w.boneIndex1, w.weight1, foot, toes, ref footWeight, ref toeWeight);
            Accumulate(bones, w.boneIndex2, w.weight2, foot, toes, ref footWeight, ref toeWeight);
            Accumulate(bones, w.boneIndex3, w.weight3, foot, toes, ref footWeight, ref toeWeight);
        }

        private static void Accumulate(Transform[] bones, int index, float weight, Transform foot, Transform toes,
            ref float footWeight, ref float toeWeight)
        {
            if (weight <= 0f || index < 0 || index >= bones.Length || bones[index] == null) return;
            Transform bone = bones[index];
            if (bone == toes || bone.IsChildOf(toes)) toeWeight += weight;
            else if (bone == foot || bone.IsChildOf(foot)) footWeight += weight;
        }

        // Avatar 교체는 Animator 재바인딩으로 골반 등 본 자세를 초기화하므로 교체 전 로컬 자세를 되씀.
        private static void SwapAvatarPreservingPose(Animator animator, Avatar avatar)
        {
            Transform[] transforms = animator.GetComponentsInChildren<Transform>(true);
            var positions = new Vector3[transforms.Length];
            var rotations = new Quaternion[transforms.Length];
            var scales = new Vector3[transforms.Length];
            for (int i = 0; i < transforms.Length; i++)
            {
                positions[i] = transforms[i].localPosition;
                rotations[i] = transforms[i].localRotation;
                scales[i] = transforms[i].localScale;
            }
            animator.avatar = avatar;
            for (int i = 0; i < transforms.Length; i++)
            {
                transforms[i].localPosition = positions[i];
                transforms[i].localRotation = rotations[i];
                transforms[i].localScale = scales[i];
            }
        }

        private static void DestroyAvatar(Avatar avatar)
        {
            if (avatar == null) return;
            if (Application.isPlaying) Object.Destroy(avatar);
            else Object.DestroyImmediate(avatar);
        }
    }
}
