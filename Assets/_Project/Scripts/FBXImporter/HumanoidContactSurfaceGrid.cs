using System.Collections.Generic;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>최근접 표면 정점·법선과 거리 제곱.</summary>
    internal readonly struct HumanoidContactHit
    {
        internal HumanoidContactHit(Vector3 point, Vector3 normal, float squaredDistance)
        {
            Point = point;
            Normal = normal;
            SquaredDistance = squaredDistance;
        }

        internal Vector3 Point { get; }
        internal Vector3 Normal { get; }
        internal float SquaredDistance { get; }

        // 법선 반대쪽으로 들어간 거리. 바깥이면 음수.
        internal float DepthOf(Vector3 point) => -Vector3.Dot(point - Point, Normal);
    }

    /// <summary>
    /// 한 표면 층(피부 또는 옷)의 후보 정점을 격자에 담고, 점에서 가장 가까운 정점과 법선을 찾음.
    /// 전수 탐색은 전 클립 준비가 545초 걸려 20mm 격자 껍질 탐색으로 바꿈.
    /// </summary>
    internal sealed class HumanoidContactSurfaceGrid
    {
        private const float CellMeters = 0.02f;
        private readonly float _reachMeters;
        private readonly int _maximumRing;
        private readonly List<Vector3> _points = new();
        private readonly List<Vector3> _normals = new();
        private readonly Dictionary<Vector3Int, List<int>> _cells = new();
        private readonly Stack<List<int>> _freeCellLists = new();

        internal HumanoidContactSurfaceGrid(float reachMeters)
        {
            _reachMeters = reachMeters;
            _maximumRing = Mathf.CeilToInt(reachMeters / CellMeters);
        }

        internal int Count => _points.Count;

        internal void Clear()
        {
            _points.Clear();
            _normals.Clear();
            foreach (List<int> list in _cells.Values)
            {
                list.Clear();
                _freeCellLists.Push(list);
            }
            _cells.Clear();
        }

        internal void Add(Vector3 point, Vector3 normal)
        {
            Vector3Int cell = CellOf(point);
            if (!_cells.TryGetValue(cell, out List<int> list))
            {
                list = _freeCellLists.Count > 0 ? _freeCellLists.Pop() : new List<int>();
                _cells[cell] = list;
            }
            list.Add(_points.Count);
            _points.Add(point);
            _normals.Add(normal);
        }

        // 탐색 거리 안 최근접 정점과 법선. 격자를 안쪽 껍질부터 넓혀 가며, 찾은 거리보다 다음 껍질이 멀면 멈춤.
        internal bool TryFindNearest(Vector3 point, out HumanoidContactHit hit)
        {
            hit = default;
            if (_points.Count == 0) return false;
            int best = -1;
            float bestDistance = _reachMeters * _reachMeters;
            Vector3Int center = CellOf(point);
            for (int ring = 0; ring <= _maximumRing; ring++)
            {
                float ringDistance = (ring - 1) * CellMeters;
                if (best >= 0 && ring > 0 && ringDistance * ringDistance > bestDistance) break;
                ScanRing(point, center, ring, ref best, ref bestDistance);
            }
            if (best < 0) return false;
            hit = new HumanoidContactHit(_points[best], _normals[best], bestDistance);
            return true;
        }

        // 중심 셀에서 체비쇼프 거리가 ring인 껍질 셀만 훑음.
        private void ScanRing(Vector3 point, Vector3Int center, int ring, ref int best, ref float bestDistance)
        {
            for (int x = -ring; x <= ring; x++)
            for (int y = -ring; y <= ring; y++)
            for (int z = -ring; z <= ring; z++)
            {
                bool isShell = Mathf.Max(Mathf.Abs(x), Mathf.Max(Mathf.Abs(y), Mathf.Abs(z))) == ring;
                if (!isShell || !_cells.TryGetValue(new Vector3Int(center.x + x, center.y + y, center.z + z), out List<int> list))
                    continue;
                foreach (int i in list)
                {
                    float distance = (_points[i] - point).sqrMagnitude;
                    if (distance < bestDistance) { bestDistance = distance; best = i; }
                }
            }
        }

        private static Vector3Int CellOf(Vector3 point) => Vector3Int.FloorToInt(point / CellMeters);
    }
}
