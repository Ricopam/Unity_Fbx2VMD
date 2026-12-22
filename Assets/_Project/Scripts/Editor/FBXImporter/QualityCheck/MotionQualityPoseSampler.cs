using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 현재 캐릭터 자세에서 품질 검사용 값(본 월드 회전·근육·발목·발가락 위치)을 복사해 읽음.
    /// </summary>
    internal sealed class MotionQualityPoseSampler : IDisposable
    {
        private readonly Transform[] _bones;
        private readonly Transform[] _ankles;
        private readonly Transform[] _toes;
        private readonly HumanPoseHandler _poseHandler;
        private readonly int[] _bodyMuscles;
        private HumanPose _pose;

        internal MotionQualityPoseSampler(Animator animator, IReadOnlyList<HumanBodyBones> bones)
        {
            if (animator == null || !animator.isHuman || animator.avatar == null || !animator.avatar.isValid)
                throw new InvalidOperationException("Humanoid 아바타가 있는 캐릭터가 필요합니다.");
            var resolved = new List<Transform>();
            var names = new List<string>();
            foreach (HumanBodyBones bone in bones)
            {
                Transform mapped = animator.GetBoneTransform(bone);
                if (mapped == null) continue;
                resolved.Add(mapped);
                names.Add(bone.ToString());
            }
            _bones = resolved.ToArray();
            BoneNames = names.ToArray();
            _ankles = RequiredPair(animator, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot);
            _toes = RequiredPair(animator, HumanBodyBones.LeftToes, HumanBodyBones.RightToes);
            _poseHandler = new HumanPoseHandler(animator.avatar, animator.transform);
            _bodyMuscles = BodyMuscleIndices();
            MuscleNames = Array.ConvertAll(_bodyMuscles, index => HumanTrait.MuscleName[index]);
        }

        internal string[] BoneNames { get; }
        internal string[] MuscleNames { get; }

        internal MotionQualityPose Capture()
        {
            var rotations = new Quaternion[_bones.Length];
            for (int index = 0; index < _bones.Length; index++) rotations[index] = _bones[index].rotation;
            _poseHandler.GetHumanPose(ref _pose);
            float[] muscles = Array.ConvertAll(_bodyMuscles, index => _pose.muscles[index]);
            return new MotionQualityPose(rotations, muscles,
                new[] { _ankles[0].position, _ankles[1].position },
                new[] { _toes[0].position, _toes[1].position });
        }

        // 제품 재생 컨트롤러는 파이프라인 내부 필드라 기존 측정 도구와 같은 방식으로 읽음.
        internal static HumanoidMotionPlaybackController FindController(FBXMotionPipeline pipeline) =>
            (HumanoidMotionPlaybackController)typeof(FBXMotionPipeline)
                .GetField("_humanoidMotionPlaybackController", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(pipeline);

        internal static HumanoidMotionPlaybackController ReadController(FBXMotionPipeline pipeline) =>
            FindController(pipeline) ?? throw new InvalidOperationException("재생 컨트롤러를 찾지 못했습니다.");

        // 손가락 근육은 정상 클립에서도 범위를 자주 넘어(벌림 1.1~1.5, 엄지 펴기 2.9) 몸통·팔다리·머리 근육만 검사함.
        private static int[] BodyMuscleIndices()
        {
            var indices = new List<int>();
            for (int index = 0; index < HumanTrait.MuscleCount; index++)
                if (HumanTrait.BoneFromMuscle(index) < (int)HumanBodyBones.LeftThumbProximal) indices.Add(index);
            return indices.ToArray();
        }

        private static Transform[] RequiredPair(Animator animator, HumanBodyBones left, HumanBodyBones right)
        {
            Transform leftBone = animator.GetBoneTransform(left), rightBone = animator.GetBoneTransform(right);
            if (leftBone == null || rightBone == null)
                throw new InvalidOperationException($"{left}/{right} 본이 매핑되지 않았습니다.");
            return new[] { leftBone, rightBone };
        }

        public void Dispose() => _poseHandler?.Dispose();
    }
}
