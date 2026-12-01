using System.Collections.Generic;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// 팔뚝에 매달린 소매 날개 본(물리 없이 팔꿈치를 따라 굳은 채 움직임)이 몸통·머리 속으로 들어가면
    /// 날개 본만 뿌리 기준으로 돌려 표면 밖으로 빼는 회전을 잼. 팔 동작은 건드리지 않음.
    /// 2026-12-01 YYB 계측: 소매 관통 정점의 대부분이 날개 본(joint_*suri^bu1~5) 지배, 10프레임 표본 중 1~2.4%.
    /// 팔 교차로 반대쪽 팔·소매 속에 들어간 날개도 뺌. 양쪽을 서로 쉬는 자세 기준으로 동시에 재면 둘 다 돌아 다시 겹쳐
    /// (관통 프레임 34→30) 왼쪽을 먼저 돌린 뒤 오른쪽을 그 돌린 왼쪽 기준으로 잼.
    /// </summary>
    internal sealed class HumanoidSleeveFlapField
    {
        // 밀어낸 뒤 표면과 남길 간격.
        internal const float ClearanceMeters = 0.003f;
        private const int MinimumPenetratingSamples = 3;
        // 날개 하나의 표본 수. 끝단까지 고르게 남기면서 준비 시간을 줄임(64개는 프레임당 3.6ms로 준비 +42초).
        private const int MaximumSamplesPerFlap = 32;
        /// <summary>몇 프레임마다 잴지. 궤적은 앞뒤 팽창·가우시안으로 펴므로 사이 프레임은 이웃 보간으로 충분함.</summary>
        internal const int MeasureFrameStride = 2;
        // 이보다 큰 회전이 필요하면 반대편 면을 잡은 오측정이거나 팔 자체가 몸에 묻힌 경우라 보정하지 않음.
        internal const float MaximumFlapRadians = 60f * Mathf.Deg2Rad;
        // 회전 축과 거의 나란해 돌려도 법선 쪽으로 거의 안 움직이는 점은 각도 계산에서 뺌(뿌리에서의 거리 대비 비율).
        private const float MinimumLeverRatio = 0.2f;
        // 이보다 짧은 날개 본은 끝 이동 거리로 각도를 되돌릴 때 오차가 커서 다루지 않음.
        private const float MinimumFlapLengthMeters = 0.01f;

        internal readonly struct Hit
        {
            internal Hit(Vector3 point, float depth, Vector3 normal)
            {
                Point = point;
                Depth = depth;
                Normal = normal;
            }

            internal Vector3 Point { get; }
            internal float Depth { get; }
            internal Vector3 Normal { get; }
        }

        private sealed class Flap
        {
            internal Transform Bone;
            internal Quaternion RestLocalRotation;
            internal float Length;
            internal bool IsRight;
            internal Vector3[] Points;
            internal Vector3[] WorldPoints;
        }

        private readonly List<Flap> _flaps;
        private readonly HumanoidContactSurface _body;
        private readonly HumanoidContactSurface _leftArm;
        private readonly HumanoidContactSurface _rightArm;
        private readonly List<Hit> _hits = new();

        private HumanoidSleeveFlapField(List<Flap> flaps, HumanoidContactSurface body,
            HumanoidContactSurface leftArm, HumanoidContactSurface rightArm)
        {
            _flaps = flaps;
            _body = body;
            _leftArm = leftArm;
            _rightArm = rightArm;
        }

        internal int FlapCount => _flaps.Count;

        /// <summary>날개 본과 몸통·머리 표면이 있을 때만 만듦. 날개가 없는 모델은 null로 기능이 꺼짐.</summary>
        internal static HumanoidSleeveFlapField TryCreate(Animator animator, HumanoidContactVertices vertices)
        {
            if (animator == null || !animator.isHuman || vertices == null)
                return null;
            var flaps = new List<Flap>();
            CollectFlaps(animator, vertices, false, flaps);
            CollectFlaps(animator, vertices, true, flaps);
            HumanoidContactSurface body = HumanoidHandContactField.CreateBodySurface(vertices);
            if (flaps.Count == 0 || body == null)
                return null;
            return new HumanoidSleeveFlapField(flaps, body, CreateArmSurface(animator, vertices, false), CreateArmSurface(animator, vertices, true));
        }

        // 날개 본: 팔뚝 아래(손 아래 제외) Humanoid가 아닌 본 중 자식(끝 본)이 있고 정점을 지배하는 본.
        // 팔뚝 비틀림 보조 본은 자식이 없어 빠짐(YYB HandTwist 0~3 확인). 손을 자식으로 둔 비틀림 본(MMD 손목 비틀림)도 빼야 손이 같이 돌지 않음.
        // 날개 본끼리 사슬이면 뿌리 날개만 둠(부모 회전 위에 자식 회전이 겹쳐 이중으로 밀리지 않게).
        private static void CollectFlaps(Animator animator, HumanoidContactVertices vertices, bool isRight, List<Flap> flaps)
        {
            Transform lower = animator.GetBoneTransform(isRight ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
            Transform hand = animator.GetBoneTransform(isRight ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            if (lower == null || hand == null) return;
            var candidates = new List<HumanoidContactVertices.BoneVertices>();
            foreach (HumanoidContactVertices.BoneVertices bone in vertices.Bones)
            {
                Transform t = bone.Bone;
                bool isCandidate = bone.IsHelper && t != lower && t.IsChildOf(lower) && !t.IsChildOf(hand) && !hand.IsChildOf(t) &&
                    t.childCount > 0 && bone.Points.Count >= MinimumPenetratingSamples;
                if (isCandidate && !candidates.Exists(other => other.Bone == t)) candidates.Add(bone);
            }
            foreach (HumanoidContactVertices.BoneVertices bone in candidates)
            {
                Transform t = bone.Bone;
                bool hasFlapAncestor = candidates.Exists(other => other.Bone != t && t.IsChildOf(other.Bone));
                float length = hasFlapAncestor ? 0f : Vector3.Distance(t.position, t.GetChild(0).position);
                if (length < MinimumFlapLengthMeters) continue;
                flaps.Add(new Flap
                {
                    Bone = t, RestLocalRotation = t.localRotation, Length = length, IsRight = isRight,
                    Points = Sample(bone.Points), WorldPoints = new Vector3[Mathf.Min(bone.Points.Count, MaximumSamplesPerFlap)],
                });
            }
        }

        // 반대쪽 날개가 닿는 팔 표면: 위팔부터 손까지(소매·날개 포함).
        private static HumanoidContactSurface CreateArmSurface(Animator animator, HumanoidContactVertices vertices, bool isRight)
        {
            Transform upper = animator.GetBoneTransform(isRight ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
            return upper == null ? null : HumanoidContactSurface.Create(vertices, bone => bone.Bone.IsChildOf(upper));
        }

        private static Vector3[] Sample(List<Vector3> points)
        {
            int count = Mathf.Min(points.Count, MaximumSamplesPerFlap);
            var samples = new Vector3[count];
            for (int i = 0; i < count; i++) samples[i] = points[(int)((long)i * points.Count / count)];
            return samples;
        }

        /// <summary>날개를 쉬는 회전으로 되돌림. 날개는 Humanoid 재생이 쓰지 않는 본이라 매 프레임 직접 되돌려야 누적되지 않음.</summary>
        internal void ResetToRest()
        {
            foreach (Flap flap in _flaps)
                if (flap.Bone != null) flap.Bone.localRotation = flap.RestLocalRotation;
        }

        /// <summary>
        /// 현재 자세에서 날개별로 밖으로 뺄 회전을 잼. 값 = 부모(팔뚝) 공간 회전축 × 날개 끝 이동 거리(m).
        /// 끝 이동 거리로 두면 손 밀어내기와 같은 궤적 평활(프레임당 8mm)을 그대로 쓸 수 있음. 측정 뒤 날개는 쉬는 회전으로 돌아감.
        /// </summary>
        internal void Measure(Vector3[] result)
        {
            ResetToRest();
            System.Array.Clear(result, 0, result.Length);
            MeasureSide(false, result, _rightArm);
            for (int i = 0; i < _flaps.Count; i++)
                if (!_flaps[i].IsRight) Apply(i, result[i]);
            MeasureSide(true, result, _leftArm);
            ResetToRest();
        }

        /// <summary>
        /// 재지 않은 사이 프레임을 앞뒤로 잰 값의 선형 보간으로 채움. 마지막 잰 프레임 뒤는 그 값을 이어 씀.
        /// </summary>
        internal static void FillSkippedFrames(Vector3[] raw)
        {
            for (int frame = 0; frame < raw.Length; frame++)
            {
                if (frame % MeasureFrameStride == 0) continue;
                int previous = frame - frame % MeasureFrameStride;
                int next = previous + MeasureFrameStride;
                float t = (float)(frame - previous) / MeasureFrameStride;
                raw[frame] = next < raw.Length ? Vector3.Lerp(raw[previous], raw[next], t) : raw[previous];
            }
        }

        /// <summary>표본 회전값을 날개에 적용함. 0이면 쉬는 회전.</summary>
        internal void Apply(int index, Vector3 parentSpaceArc)
        {
            Flap flap = _flaps[index];
            if (flap.Bone == null) return;
            flap.Bone.localRotation = flap.RestLocalRotation;
            float arc = parentSpaceArc.magnitude;
            if (arc <= 0f || flap.Bone.parent == null) return;
            Rotate(flap.Bone, flap.Bone.parent.TransformDirection(parentSpaceArc / arc) * (arc / flap.Length));
        }

        private void MeasureSide(bool isRight, Vector3[] result, HumanoidContactSurface otherArm)
        {
            Bounds? bounds = null;
            foreach (Flap flap in _flaps)
                if (flap.IsRight == isRight) bounds = Encapsulate(bounds, UpdateWorldPoints(flap));
            if (bounds == null) return;
            _body.Gather(bounds.Value);
            otherArm?.Gather(bounds.Value);
            HumanoidContactSurface other = otherArm != null && otherArm.HasCandidates ? otherArm : null;
            if (!_body.HasCandidates && other == null) return;
            for (int i = 0; i < _flaps.Count; i++)
                if (_flaps[i].IsRight == isRight) result[i] = MeasureFlap(_flaps[i], other);
        }

        // 한 번 돌려 본 뒤 남은 깊이를 더 재서 깊은 관통도 표면까지 빼냄.
        private Vector3 MeasureFlap(Flap flap, HumanoidContactSurface other)
        {
            Vector3 rotation = SolveRotation(flap.Bone.position, FindHits(flap, other));
            if (rotation == Vector3.zero) return Vector3.zero;
            Quaternion measured = flap.Bone.localRotation;
            Rotate(flap.Bone, rotation);
            UpdateWorldPoints(flap);
            rotation += SolveRotation(flap.Bone.position, FindHits(flap, other));
            flap.Bone.localRotation = measured;
            float angle = rotation.magnitude;
            if (angle > MaximumFlapRadians || flap.Bone.parent == null) return Vector3.zero;
            return flap.Bone.parent.InverseTransformDirection(rotation / angle) * (angle * flap.Length);
        }

        // 날개 표본 중 몸통·머리 또는 반대쪽 팔 속으로 들어간 점. 둘 다 걸리면 더 깊은 쪽.
        private List<Hit> FindHits(Flap flap, HumanoidContactSurface other)
        {
            _hits.Clear();
            foreach (Vector3 point in flap.WorldPoints)
            {
                float depth = HumanoidContactSurface.MinimumDepthMeters;
                Vector3 normal = Vector3.zero;
                if (_body.HasCandidates && _body.TryFindDepth(point, out float bodyDepth, out Vector3 bodyNormal) && bodyDepth > depth)
                    (depth, normal) = (bodyDepth, bodyNormal);
                if (other != null && other.TryFindDepth(point, out float armDepth, out Vector3 armNormal) && armDepth > depth)
                    (depth, normal) = (armDepth, armNormal);
                if (normal != Vector3.zero) _hits.Add(new Hit(point, depth, normal));
            }
            return _hits;
        }

        /// <summary>
        /// 뿌리 기준 회전(월드 축 × 라디안)으로 관통 점을 법선 밖으로 빼냄. 관통 점이 적으면 0.
        /// 축 = 깊이 가중 (뿌리→점 × 법선) 합 방향. 각도 = 관통 점마다 (깊이 + 간격) ÷ 법선 방향 이동률의 최대값.
        /// </summary>
        internal static Vector3 SolveRotation(Vector3 pivot, IReadOnlyList<Hit> hits)
        {
            if (hits == null || hits.Count < MinimumPenetratingSamples) return Vector3.zero;
            Vector3 axisSum = Vector3.zero;
            foreach (Hit hit in hits)
            {
                Vector3 lever = hit.Point - pivot;
                float length = lever.magnitude;
                if (length > 1e-6f) axisSum += Vector3.Cross(lever, hit.Normal) * (hit.Depth / length);
            }
            if (axisSum.sqrMagnitude < 1e-12f) return Vector3.zero;
            Vector3 axis = axisSum.normalized;
            float angle = 0f;
            foreach (Hit hit in hits)
            {
                Vector3 lever = hit.Point - pivot;
                float rate = Vector3.Dot(Vector3.Cross(axis, lever), hit.Normal);
                if (rate > MinimumLeverRatio * lever.magnitude)
                    angle = Mathf.Max(angle, (hit.Depth + ClearanceMeters) / rate);
            }
            return axis * angle;
        }

        private static void Rotate(Transform bone, Vector3 worldRotation)
        {
            float angle = worldRotation.magnitude;
            if (angle > 0f) bone.rotation = Quaternion.AngleAxis(angle * Mathf.Rad2Deg, worldRotation / angle) * bone.rotation;
        }

        private static Bounds UpdateWorldPoints(Flap flap)
        {
            Matrix4x4 toWorld = flap.Bone.localToWorldMatrix;
            for (int i = 0; i < flap.Points.Length; i++) flap.WorldPoints[i] = toWorld.MultiplyPoint3x4(flap.Points[i]);
            var bounds = new Bounds(flap.WorldPoints[0], Vector3.zero);
            foreach (Vector3 point in flap.WorldPoints) bounds.Encapsulate(point);
            return bounds;
        }

        private static Bounds Encapsulate(Bounds? bounds, Bounds next)
        {
            if (bounds == null) return next;
            Bounds merged = bounds.Value;
            merged.Encapsulate(next);
            return merged;
        }
    }
}
