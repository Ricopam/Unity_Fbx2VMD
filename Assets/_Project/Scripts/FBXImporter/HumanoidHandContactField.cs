using System.Collections.Generic;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// 손 표본점이 몸통·머리 표면 안쪽으로 들어간 깊이를 재고 밀어낼 벡터를 돌려줌.
    /// 정점은 지배 본의 쉬는 자세 로컬 좌표로 한 번만 모아(HumanoidContactVertices) 매 프레임 본 행렬로 옮김.
    /// </summary>
    internal sealed class HumanoidHandContactField
    {
        // 밀어낸 뒤 표면과 남길 간격. 접촉은 유지하고 관통만 뺌.
        internal const float SurfaceClearanceMeters = 0.003f;
        private const int MinimumPenetratingSamples = 3;
        // 손등·손가락 끝까지 고르게 남기면서 준비 시간을 줄이는 표본 수.
        private const int MaximumSamplesPerHand = 256;

        private sealed class HandSamples
        {
            internal Transform[] Bones;
            internal Vector3[] Points;
            internal Vector3[] WorldPoints;
        }

        private readonly HumanoidContactSurface _body;
        private readonly HandSamples _left;
        private readonly HandSamples _right;

        private HumanoidHandContactField(HumanoidContactSurface body, HandSamples left, HandSamples right)
        {
            _body = body;
            _left = left;
            _right = right;
        }

        /// <summary>몸통·머리 정점과 양손 표본이 모두 있을 때만 만듦. 본 구성이 다른 모델은 null로 기능이 꺼짐.</summary>
        internal static HumanoidHandContactField TryCreate(Animator animator) =>
            TryCreate(HumanoidContactVertices.Collect(animator));

        internal static HumanoidHandContactField TryCreate(HumanoidContactVertices vertices)
        {
            HumanoidContactSurface body = HumanoidContactSurface.Create(vertices, IsHandObstacle);
            HandSamples left = CreateHandSamples(vertices.LeftHand), right = CreateHandSamples(vertices.RightHand);
            return body != null && left != null && right != null ? new HumanoidHandContactField(body, left, right) : null;
        }

        // 손이 빠져나와야 할 표면: 몸통·머리와 다리(허벅지에 손을 짚을 때 파묻힘, 2026-11-30 손-허벅지 관통 정점 29,678).
        private static bool IsHandObstacle(HumanoidContactVertices.BoneVertices bone) =>
            bone.Part == HumanoidContactPart.Body || bone.Part == HumanoidContactPart.Leg;

        /// <summary>몸통·머리 표면. 소매 날개 판정이 씀(늘어진 소매가 허벅지에 닿는 것은 보정하지 않음).</summary>
        internal static HumanoidContactSurface CreateBodySurface(HumanoidContactVertices vertices) =>
            HumanoidContactSurface.Create(vertices, bone => bone.Part == HumanoidContactPart.Body);

        /// <summary>
        /// 현재 자세에서 한 손의 밀어낼 벡터를 잼. 관통 표본이 적으면 0.
        /// 벡터 = 깊이 가중 평균 법선 방향 × (최대 깊이 + 간격).
        /// </summary>
        internal Vector3 MeasurePush(bool isRight, out float maximumDepth)
        {
            maximumDepth = 0f;
            HandSamples hand = isRight ? _right : _left;
            _body.Gather(UpdateWorldPoints(hand));
            if (!_body.HasCandidates)
                return Vector3.zero;

            int penetrating = 0;
            Vector3 weightedNormal = Vector3.zero;
            foreach (Vector3 point in hand.WorldPoints)
            {
                if (!_body.TryFindDepth(point, out float depth, out Vector3 normal) || depth <= HumanoidContactSurface.MinimumDepthMeters)
                    continue;
                penetrating++;
                maximumDepth = Mathf.Max(maximumDepth, depth);
                weightedNormal += normal * depth;
            }
            bool hasPenetration = penetrating >= MinimumPenetratingSamples && weightedNormal.sqrMagnitude > 1e-12f;
            return hasPenetration ? weightedNormal.normalized * (maximumDepth + SurfaceClearanceMeters) : Vector3.zero;
        }

        // 손 정점을 고르게 솎아 표본 수를 제한함. 손가락 끝까지 남도록 간격 추출.
        private static HandSamples CreateHandSamples(List<(Transform bone, Vector3 point)> vertices)
        {
            if (vertices.Count < MinimumPenetratingSamples) return null;
            int count = Mathf.Min(vertices.Count, MaximumSamplesPerHand);
            var samples = new HandSamples { Bones = new Transform[count], Points = new Vector3[count], WorldPoints = new Vector3[count] };
            for (int i = 0; i < count; i++)
            {
                var vertex = vertices[(int)((long)i * vertices.Count / count)];
                samples.Bones[i] = vertex.bone;
                samples.Points[i] = vertex.point;
            }
            return samples;
        }

        private static Bounds UpdateWorldPoints(HandSamples hand)
        {
            for (int i = 0; i < hand.Points.Length; i++)
                hand.WorldPoints[i] = hand.Bones[i].localToWorldMatrix.MultiplyPoint3x4(hand.Points[i]);
            var bounds = new Bounds(hand.WorldPoints[0], Vector3.zero);
            foreach (Vector3 point in hand.WorldPoints) bounds.Encapsulate(point);
            return bounds;
        }
    }
}
