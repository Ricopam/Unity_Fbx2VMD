using System.Collections.Generic;
using MagicaCloth2;
using UnityEngine;

namespace FbxMotion.ClothPhysics
{
    /// <summary>
    /// 손가락 마디마다 가는 캡슐 충돌체를 만듦. 손바닥 구 하나로는 손가락이 치마 천을 그대로 지나감
    /// (2026-12-11 실측: 손이 치마에 5mm 넘게 든 행 241 → 127, 다섯 구간 489프레임).
    /// </summary>
    public static class FingerColliderBuilder
    {
        // ponytail: 반경은 마디 길이 비율로 추정함. 손가락이 유난히 굵거나 가는 모델에서 어긋나면 스키닝 정점 맞춤으로 바꿈.
        const float RadiusPerSegmentLength = 0.3f;
        const float MinimumRadius = 0.004f;
        const float MaximumRadius = 0.012f;
        // 끝마디 본 너머 손끝까지의 길이(가운데 마디 길이 대비).
        const float TipLengthPerMiddleSegment = 0.9f;
        const float TipRadiusScale = 0.8f;

        static readonly HumanBodyBones[] ProximalBones =
        {
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftMiddleProximal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftLittleProximal,
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightLittleProximal,
        };

        const int CapsulesPerFinger = 2;

        /// <summary>
        /// 손가락마다 첫마디, 그리고 가운데 마디~손끝 캡슐을 만듦. 마디 본이 하나라도 없는 손가락은 건너뜀.
        /// maxCount를 넘기지 않으며 손가락 단위로만 만듦.
        /// </summary>
        public static List<ColliderComponent> Build(System.Func<HumanBodyBones, Transform> boneResolver, int maxCount)
        {
            var colliders = new List<ColliderComponent>();
            foreach (HumanBodyBones proximalBone in ProximalBones)
            {
                if (colliders.Count + CapsulesPerFinger > maxCount) break;
                // Humanoid 열거형은 손가락마다 첫마디·가운데·끝마디 순으로 이어짐.
                Transform proximal = boneResolver(proximalBone);
                Transform intermediate = boneResolver(proximalBone + 1);
                Transform distal = boneResolver(proximalBone + 2);
                if (proximal == null || intermediate == null || distal == null) continue;
                Vector3 tip = distal.position + (distal.position - intermediate.position) * TipLengthPerMiddleSegment;
                float baseRadius = RadiusOf(Vector3.Distance(proximal.position, intermediate.position));
                AddCapsule(colliders, proximal, intermediate.position, baseRadius, baseRadius, proximalBone.ToString());
                AddCapsule(colliders, intermediate, tip, baseRadius, baseRadius * TipRadiusScale, (proximalBone + 1).ToString());
            }
            return colliders;
        }

        static float RadiusOf(float segmentLength)
        {
            return Mathf.Clamp(segmentLength * RadiusPerSegmentLength, MinimumRadius, MaximumRadius);
        }

        static void AddCapsule(List<ColliderComponent> colliders, Transform bone, Vector3 endWorld,
            float boneSideRadius, float tipSideRadius, string name)
        {
            Vector3 direction = endWorld - bone.position;
            float length = direction.magnitude;
            float scale = Mathf.Abs(bone.lossyScale.x);
            if (length < 1e-5f || scale < 1e-5f) return;
            var holder = new GameObject(BodyColliderBuilder.AutoNamePrefix + "Finger_" + name);
            holder.transform.SetParent(bone, false);
            holder.transform.SetPositionAndRotation(bone.position + direction * 0.5f,
                Quaternion.FromToRotation(Vector3.up, direction / length));
            var capsule = holder.AddComponent<MagicaCapsuleCollider>();
            capsule.direction = MagicaCapsuleCollider.Direction.Y;
            // 천 물리 도구의 캡슐은 축의 + 방향(여기서는 손끝 쪽)이 시작 반경임.
            capsule.SetSize(tipSideRadius / scale, boneSideRadius / scale, (length + boneSideRadius + tipSideRadius) / scale);
            capsule.UpdateParameters();
            colliders.Add(capsule);
        }
    }
}
