using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// Humanoid 클립에 든 발 목표 곡선(LeftFootT.x~RightFootQ.w)을 이름으로 구분함.
    /// 원본 모션의 발 위치와 방향이 들어 있으며, 발 IK는 다리 근육 대신 이 곡선으로 발을 놓음.
    /// </summary>
    internal static class HumanoidFootGoalCurves
    {
        private const string LeftLeg = "Left Leg", RightLeg = "Right Leg";

        /// <summary>발 목표 곡선이면 그 발이 속한 다리 이름("Left Leg"·"Right Leg"), 아니면 null을 돌려줌.</summary>
        internal static string LegOf(string propertyName)
        {
            if (IsFootGoal(propertyName, "LeftFoot")) return LeftLeg;
            return IsFootGoal(propertyName, "RightFoot") ? RightLeg : null;
        }

        private static bool IsFootGoal(string propertyName, string foot) =>
            propertyName.StartsWith(foot + "T.", StringComparison.Ordinal) ||
            propertyName.StartsWith(foot + "Q.", StringComparison.Ordinal);

        /// <summary>두 발의 목표 곡선이 모두 있는지 여부. FBX에서 가져온 클립에는 있고 근육 곡선만으로 만든 클립에는 없음.</summary>
        internal static bool ExistIn(AnimationClip clip)
        {
#if UNITY_EDITOR
            bool hasLeft = false, hasRight = false;
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(clip))
            {
                string leg = LegOf(binding.propertyName);
                hasLeft |= leg == LeftLeg;
                hasRight |= leg == RightLeg;
            }
            return hasLeft && hasRight;
#else
            // 빌드에는 곡선 목록을 읽는 API가 없음. 빌드에 드는 Humanoid 클립은 편집기가 FBX에서 가져온 것이라 발 목표가 있음.
            return true;
#endif
        }
    }
}
