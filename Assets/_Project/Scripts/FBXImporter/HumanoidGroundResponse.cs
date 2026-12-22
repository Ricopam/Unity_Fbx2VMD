using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 캐릭터 발밑의 실제 지면(Collider)을 찾음.
    /// </summary>
    internal sealed class HumanoidGroundResponse
    {
        private readonly RaycastHit[] _hits = new RaycastHit[16];
        private Transform _root;
        private float _probeDistance;

        internal void Initialize(Animator animator)
        {
            Clear();
            _root = animator.transform;
            _probeDistance = Mathf.Max(animator.humanScale, 0.01f);
        }

        internal void Clear()
        {
            _root = null;
            _probeDistance = 0f;
        }

        internal bool TryFindGround(Vector3 footPosition, out RaycastHit ground)
        {
            ground = default;
            if (_root == null)
                return false;
            var ray = new Ray(footPosition + Vector3.up * (_probeDistance * 0.5f), Vector3.down);
            int count = Physics.RaycastNonAlloc(ray, _hits, _probeDistance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            RaycastHit[] hits = _hits;
            // 버퍼 포화 시 누락된 가까운 지면을 임의로 무시하지 않음.
            if (count == _hits.Length)
            {
                hits = Physics.RaycastAll(ray, _probeDistance,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                count = hits.Length;
            }

            float nearest = float.PositiveInfinity;
            for (int index = 0; index < count; index++)
            {
                RaycastHit hit = hits[index];
                if (hit.transform == null || hit.transform.IsChildOf(_root) ||
                    _root.IsChildOf(hit.transform) || hit.normal.y < 0.5f ||
                    hit.distance >= nearest)
                    continue;

                nearest = hit.distance;
                ground = hit;
            }
            return !float.IsPositiveInfinity(nearest);
        }
    }
}
