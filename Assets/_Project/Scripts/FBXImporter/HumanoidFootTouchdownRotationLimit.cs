using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    // 착지 램프 중 목표 발 회전의 프레임당 변화 상한 — 기본값이 "이력 없음" 상태임.
    internal struct HumanoidFootTouchdownRotationLimit
    {
        private const float MaximumDegreesPerFrame = 2.5f;
        private Quaternion _previousRotation;
        private float _previousSupport;
        private bool _hasPrevious;
        // 현재 프레임의 제한 기준(직전 프레임 상태) — 같은 프레임 재평가(접지 전 계측 등)도
        // 같은 기준으로 다시 제한해, 제한이 풀린 회전이 남거나 다음 프레임 기준이 틀어지지 않게 함.
        private float _baseFrame;
        private bool _hasBaseFrame;
        private Quaternion _baseRotation;
        private float _baseSupport;
        private bool _hasBase;

        internal Quaternion Apply(float frame, float support, Quaternion target)
        {
            if (!_hasBaseFrame || frame != _baseFrame)
            {
                _baseFrame = frame;
                _hasBaseFrame = true;
                _hasBase = _hasPrevious;
                _baseRotation = _previousRotation;
                _baseSupport = _previousSupport;
            }
            // 지지가 상승하는 부분 지지 구간에만 적용해 완전 지지·해제·슬라이드의
            // 정상 회전을 방해하지 않음.
            bool isRisingPartialSupport = support < 0.999f && support > _baseSupport + 0.0001f;
            if (_hasBase && isRisingPartialSupport)
                target = Quaternion.RotateTowards(_baseRotation, target, MaximumDegreesPerFrame);
            _previousRotation = target;
            _previousSupport = support;
            _hasPrevious = true;
            return target;
        }
    }
}
