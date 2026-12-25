using System.IO;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 한쪽 신발이 클립 내내 숙인 각을 기록해 더할 각을 정하고, 재생할 때 발·발가락 뼈에 더했다가 되돌림.
    /// </summary>
    internal sealed class ClipFootRollPose
    {
        // 발가락 뼈만 따라 움직이는 정점으로 볼 최소 발가락 비율. 앞코 끝은 이 정점들에서 고름.
        private const float RigidToeShare = 0.95f;
        // 바닥에 닿는 두 점(발볼, 앞코) 사이 거리 ÷ 발가락 뼈에서 신발 앞 끝까지 길이(굽 있는 신발에서 잰 값).
        private const float BallToTipRatio = 0.61f;

        private readonly Transform _foot, _toes;
        // 신발이 만들어진 자세에서 앞과 위를 향하던 방향, 앞코 끝점. 각 뼈의 로컬 좌표임.
        private readonly Vector3 _footForward, _footUp, _toesForward, _toesUp, _tip;
        private readonly float _ballToTipMeters;
        private readonly float[] _footPitch, _toePitch;
        private readonly Vector3[] _tipPath;
        private ClipFootRoll _roll;
        // 각을 더하기 전의 로컬 회전. 더한 적이 없으면 null.
        private (Quaternion Foot, Quaternion Toes)? _rotationsBeforeRoll;

        private ClipFootRollPose(HumanoidShoeVertices shoe, Vector3 tip, float toeLength, int frameCount)
        {
            _foot = shoe.Foot;
            _toes = shoe.Toes;
            Matrix4x4 worldToFoot = shoe.FootBind.inverse, worldToToes = shoe.ToesBind.inverse;
            _footForward = worldToFoot.MultiplyVector(shoe.Forward);
            _footUp = worldToFoot.MultiplyVector(shoe.Up);
            _toesForward = worldToToes.MultiplyVector(shoe.Forward);
            _toesUp = worldToToes.MultiplyVector(shoe.Up);
            _tip = worldToToes.MultiplyPoint3x4(tip);
            _ballToTipMeters = toeLength * BallToTipRatio;
            _footPitch = new float[frameCount];
            _toePitch = new float[frameCount];
            _tipPath = new Vector3[frameCount];
        }

        /// <summary>신발 정점이나 앞코를 찾지 못하면 null. 그 발은 신발 각을 바꾸지 않고 재생함.</summary>
        internal static ClipFootRollPose TryCreate(HumanoidShoeVertices shoe, int frameCount)
        {
            if (shoe == null) return null;
            // 앞코 끝은 발끝으로 섰을 때 가장 아래로 가는 점임.
            float tiptoe = ClipFootRollSolver.HeelPitchLimitDegrees * Mathf.Deg2Rad;
            Vector3 down = shoe.Forward * Mathf.Sin(tiptoe) - shoe.Up * Mathf.Cos(tiptoe), tip = Vector3.zero;
            float lowest = float.NegativeInfinity, front = float.NegativeInfinity;
            for (int i = 0; i < shoe.Worlds.Count; i++)
            {
                front = Mathf.Max(front, Vector3.Dot(shoe.Worlds[i] - shoe.ToesBind.GetPosition(), shoe.Forward));
                float depth = Vector3.Dot(shoe.Worlds[i], down);
                if (shoe.ToeShares[i] < RigidToeShare || depth <= lowest) continue;
                lowest = depth;
                tip = shoe.Worlds[i];
            }
            bool hasTip = !float.IsNegativeInfinity(lowest) && front > 0f;
            return hasTip ? new ClipFootRollPose(shoe, tip, front, frameCount) : null;
        }

        // 밑창 점을 신발이 만들어진 모양에서 고름. 클립의 첫 자세에서 고르면 그때 들려 있던 뒤꿈치가 빠져,
        // 뒤꿈치부터 딛는 장면에서 신발이 바닥에 박힘.
        internal bool TryCreateSole(SkinnedMeshRenderer[] renderers, out HumanoidFootSoleSampler sole)
        {
            Quaternion posedToes = _toes.localRotation;
            Vector3 up = ToWorldDirection(_foot, _footUp);
            Quaternion foot = Quaternion.LookRotation(ToWorldDirection(_foot, _footForward), up);
            Quaternion toes = Quaternion.LookRotation(ToWorldDirection(_toes, _toesForward), ToWorldDirection(_toes, _toesUp));
            _toes.rotation = foot * Quaternion.Inverse(toes) * _toes.rotation;
            bool isCreated = HumanoidFootSoleSampler.TryCreate(_foot, _toes, renderers, up, out sole);
            _toes.localRotation = posedToes;
            return isCreated;
        }

        // 각을 더하기 전 자세에서 신발의 발 쪽과 발가락 쪽이 숙인 각을 기록함.
        internal void RecordPitch(int frame)
        {
            _footPitch[frame] = MeasurePitch(_foot, _footForward, _footUp);
            _toePitch[frame] = MeasurePitch(_toes, _toesForward, _toesUp);
        }

        // 기록한 각과 원본 발끝 움직임으로 프레임마다 더할 각을 정함.
        internal void Solve(ClipFootSolveInput source, int side)
        {
            _roll = ClipFootRollSolver.Solve(new ClipFootRollInput
            {
                FootPitch = _footPitch, ToePitch = _toePitch,
                SourceToes = source.SourceToes[side], SourceToeHeights = source.SourceToeHeights[side],
                SourceBodyScale = source.SourceBodyScale, BodyScale = source.BodyScale,
                FrameRate = source.FrameRate, BallToTipMeters = _ballToTipMeters,
            });
        }

        // 두 프레임 사이를 섞은 각을 현재 자세의 발과 발가락에 더함. 다음 평가 전에 Restore로 되돌려야 쌓이지 않음.
        internal void Apply(int before, int after, float blend)
        {
            _rotationsBeforeRoll = (_foot.localRotation, _toes.localRotation);
            float footDegrees = Mathf.Lerp(_roll.FootDegrees[before], _roll.FootDegrees[after], blend);
            float bendDegrees = Mathf.Lerp(_roll.BendDegrees[before], _roll.BendDegrees[after], blend);
            // 신발의 옆 방향 축. 양의 회전이 신발 앞을 아래로 숙임.
            Vector3 lateral = Vector3.Cross(ToWorldDirection(_foot, _footUp), ToWorldDirection(_foot, _footForward));
            _foot.rotation = Quaternion.AngleAxis(footDegrees, lateral) * _foot.rotation;
            _toes.rotation = Quaternion.AngleAxis(-bendDegrees, lateral) * _toes.rotation;
        }

        internal void Restore()
        {
            if (_rotationsBeforeRoll.HasValue && _foot != null && _toes != null)
            {
                _foot.localRotation = _rotationsBeforeRoll.Value.Foot;
                _toes.localRotation = _rotationsBeforeRoll.Value.Toes;
            }
            _rotationsBeforeRoll = null;
        }

        // 각을 더한 자세의 앞코 끝 위치를 기록함.
        internal void RecordTip(int frame) => _tipPath[frame] = _toes.TransformPoint(_tip);

        // 접지 중 제자리에 붙들 점의 궤적. 평소에는 발가락 뼈, 신발을 곧게 세운 동안에는 앞코 끝을 따라감.
        internal Vector3[] BuildGripPath(Vector3[] toes) =>
            ClipFootRollSolver.BuildGripPath(toes, _tipPath, _roll.Straightness);

        // 표면 보정 캐시가 다른 신발 각으로 구운 결과를 재사용하지 않게 키에 넣을 값을 씀.
        internal void WriteCacheIdentity(BinaryWriter writer)
        {
            foreach (float degrees in _roll.FootDegrees) writer.Write(degrees);
            foreach (float degrees in _roll.BendDegrees) writer.Write(degrees);
        }

        private static float MeasurePitch(Transform bone, Vector3 forward, Vector3 up) =>
            Mathf.Atan2(-ToWorldDirection(bone, forward).y, ToWorldDirection(bone, up).y) * Mathf.Rad2Deg;

        private static Vector3 ToWorldDirection(Transform bone, Vector3 local) =>
            bone.localToWorldMatrix.MultiplyVector(local).normalized;
    }
}
