using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 재생 그래프에 Unity 발 IK를 켜서, 모델의 다리 비율이 원본과 달라도 발이 원본 모션의 위치에 놓이게 함.
    /// 발 IK만 켜면 곧게 편 다리의 무릎이 뒤로 꺾이고 다리가 늘어나므로 두 가지를 함께 막음.
    /// </summary>
    internal sealed class HumanoidFootIk
    {
        // 발 IK에 넣는 무릎 펴짐 근육값의 상한. 1이 곧게 편 다리이고, 기본 근육 범위에서 이 값은 10도쯤 굽은 다리임.
        private const float MaximumKneeStretch = 0.875f;

        // 발 IK가 먼 목표에 닿으려고 밀어 다리를 늘이는 본(Avatar의 다리 늘임 설정).
        private static readonly HumanBodyBones[] StretchedBones =
        {
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot
        };

        private static readonly MuscleHandle LeftKnee = new MuscleHandle(HumanPartDof.LeftLeg, LegDof.LegCloseOpen);
        private static readonly MuscleHandle RightKnee = new MuscleHandle(HumanPartDof.RightLeg, LegDof.LegCloseOpen);

        // 늘어나는 본과 늘어나기 전 로컬 위치. 발 IK를 켜지 않으면 비어 있음.
        private readonly List<(Transform Bone, Vector3 LocalPosition)> _unstretchedBones =
            new List<(Transform, Vector3)>();

        /// <summary>
        /// 클립에 발 목표 곡선이 있으면 발 IK를 켬. 없으면 두 발이 몸 한가운데로 끌려가므로 켜지 않음.
        /// 켜는 동안 모델을 클립의 지금 시각 자세로 한 번 움직임.
        /// </summary>
        internal void Enable(PlayableGraph graph, AnimationClipPlayable clipPlayable, Animator animator)
        {
            if (!HumanoidFootGoalCurves.ExistIn(clipPlayable.GetAnimationClip()))
                return;
            // 발 IK를 끈 채 한 번 평가하면 다리가 모델 길이로 놓이므로, 그 위치를 기억한 뒤 켬.
            graph.Evaluate(0f);
            foreach (HumanBodyBones humanBone in StretchedBones)
            {
                Transform bone = animator.GetBoneTransform(humanBone);
                if (bone != null)
                    _unstretchedBones.Add((bone, bone.localPosition));
            }
            var kneeBendJob = new KneeBendJob
            {
                Hips = animator.BindStreamTransform(animator.GetBoneTransform(HumanBodyBones.Hips))
            };
            AnimationScriptPlayable kneeBend = AnimationScriptPlayable.Create(graph, kneeBendJob, 1);
            kneeBend.ConnectInput(0, clipPlayable, 0, 1f);
            graph.GetOutput(0).SetSourcePlayable(kneeBend);
            clipPlayable.SetApplyFootIK(true);
        }

        /// <summary>
        /// 평가할 때마다 불러 다리 방향은 발 IK 결과를 그대로 두고 길이만 되돌림.
        /// 늘어났던 만큼(지금 모션은 2cm 이하) 발이 목표에 못 미침.
        /// </summary>
        internal void RestoreLegLengths()
        {
            foreach ((Transform bone, Vector3 localPosition) in _unstretchedBones)
                bone.localPosition = localPosition;
        }

        internal void Clear() => _unstretchedBones.Clear();

        // 발 IK는 들어온 무릎이 굽은 쪽으로 다리를 더 굽힘. 곧게 편 원본 다리는 무릎이 뒤로 조금 넘어가 있어(근육값 1.28까지 확인)
        // 그대로 넣으면 무릎이 뒤로 20도 넘게 꺾였다가 몇 프레임 만에 앞으로 돎. 발 위치는 발 IK가 다시 정하므로 바뀌지 않음.
        private struct KneeBendJob : IAnimationJob
        {
            internal TransformStreamHandle Hips;

            public void ProcessRootMotion(AnimationStream stream) { }

            public void ProcessAnimation(AnimationStream stream)
            {
                AnimationHumanStream human = stream.AsHuman();
                Vector3 hips = Hips.GetPosition(stream);
                human.SetMuscle(LeftKnee, Mathf.Min(human.GetMuscle(LeftKnee), MaximumKneeStretch));
                human.SetMuscle(RightKnee, Mathf.Min(human.GetMuscle(RightKnee), MaximumKneeStretch));
                // Unity는 무릎이 굽은 만큼 무게중심을 맞추려고 골반을 옮기므로(14mm까지 확인) 원래 자리로 되돌림.
                human.bodyPosition += hips - Hips.GetPosition(stream);
            }
        }
    }
}
