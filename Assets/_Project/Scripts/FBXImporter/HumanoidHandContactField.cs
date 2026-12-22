using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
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
        // 손바닥 추가 밀기의 방향을 정할 때 표면에서 이 거리 안의 표본만 쓰고, 그 수가 적으면 밀지 않음.
        private const float NearSurfaceMeters = 0.02f;
        private const int MinimumNearSamples = 8;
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

        /// <summary>한 손 표본 중 주어진 본과 그 자식 본에 붙은 표본의 번호. 손가락 하나의 표본을 고를 때 씀.</summary>
        internal int[] CollectSamplesUnder(bool isRight, Transform root)
        {
            HandSamples hand = isRight ? _right : _left;
            var indices = new List<int>();
            for (int i = 0; i < hand.Bones.Length; i++)
                if (hand.Bones[i] == root || hand.Bones[i].IsChildOf(root)) indices.Add(i);
            return indices.ToArray();
        }

        /// <summary>한 손 표본 중 주어진 본들에 직접 붙은 표본의 번호. 손바닥(손 본과 손가락 첫 마디) 표본을 고를 때 씀.</summary>
        internal int[] CollectSamplesOn(bool isRight, Transform[] bones)
        {
            HandSamples hand = isRight ? _right : _left;
            var indices = new List<int>();
            for (int i = 0; i < hand.Bones.Length; i++)
                if (System.Array.IndexOf(bones, hand.Bones[i]) >= 0) indices.Add(i);
            return indices.ToArray();
        }

        /// <summary>
        /// 주어진 표본의 가장 깊은 점이 표면 바깥 clearance 거리에 오도록 손을 더 밀 벡터(상한 maximum).
        /// 방향은 손 주변 표면 법선을 깊을수록 크게 반영한 평균(굽은 면에서 먼 쪽 법선이 방향을 틀지 않게 함).
        /// 손이 표면 근처에 충분히 걸쳐 있지 않으면 0.
        /// </summary>
        internal Vector3 MeasureSurfacePush(bool isRight, int[] sampleIndices, float clearanceMeters, float maximumMeters)
        {
            if (!GatherAroundHand(isRight))
                return Vector3.zero;
            HandSamples hand = isRight ? _right : _left;
            Vector3 normalSum = Vector3.zero;
            int nearSamples = 0;
            foreach (Vector3 point in hand.WorldPoints)
            {
                if (!_body.TryFindDepth(point, out float depth, out Vector3 normal) || depth <= -NearSurfaceMeters)
                    continue;
                normalSum += normal * (depth + NearSurfaceMeters);
                nearSamples++;
            }
            if (nearSamples < MinimumNearSamples || normalSum.sqrMagnitude < 1e-8f)
                return Vector3.zero;
            float excess = MaximumDepth(isRight, sampleIndices) + clearanceMeters;
            return excess > 0f ? normalSum.normalized * Mathf.Min(excess, maximumMeters) : Vector3.zero;
        }

        /// <summary>현재 자세의 한 손 주변 표면 후보를 모음. 후보가 없으면 false.</summary>
        internal bool GatherAroundHand(bool isRight)
        {
            _body.Gather(UpdateWorldPoints(isRight ? _right : _left));
            return _body.HasCandidates;
        }

        /// <summary>
        /// 마지막으로 모은 후보 기준, 주어진 표본들의 현재 자세 최대 깊이(안쪽이 양수).
        /// 닿을 거리 안에 표면이 없으면 음의 무한대.
        /// </summary>
        internal float MaximumDepth(bool isRight, int[] sampleIndices)
        {
            HandSamples hand = isRight ? _right : _left;
            float maximum = float.NegativeInfinity;
            foreach (int i in sampleIndices)
            {
                Vector3 point = hand.Bones[i].localToWorldMatrix.MultiplyPoint3x4(hand.Points[i]);
                if (_body.TryFindDepth(point, out float depth, out _) && depth > maximum)
                    maximum = depth;
            }
            return maximum;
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
