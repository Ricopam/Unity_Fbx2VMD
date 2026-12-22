using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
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
    /// 칸은 고정 크기 배열에 두고(칸 번호를 축마다 접어 씀), 이미 찾은 거리보다 먼 칸은 정점을 보지 않고 건너뜀.
    /// 촘촘한 메시는 한 칸에 정점이 수십 개라 껍질 칸을 전부 훑으면 질의당 수백~천 개를 비교함(2026-12-09 계측, 정점당 약 10ns).
    /// </summary>
    internal sealed class HumanoidContactSurfaceGrid
    {
        private const float CellMeters = 0.02f;
        // 칸 경계 계산의 반올림 오차로 가까운 정점을 놓치지 않게 칸까지 거리를 이만큼 짧게 봄.
        private const float CellGapMarginMeters = 0.0001f;
        // 칸 번호를 축마다 64칸(1.28m) 주기로 접어 배열 자리로 씀. 같은 자리를 쓰는 다른 칸의 정점은 주기만큼 멀어
        // 탐색 거리 안에 들 수 없으므로 결과에 섞이지 않음. 모델 크기나 후보 범위와 무관하게 메모리가 고정됨.
        private const int AxisBits = 6;
        private const int AxisMask = (1 << AxisBits) - 1;
        private const int SlotCount = 1 << (AxisBits * 3);
        private readonly float _reachMeters;
        private readonly int _maximumRing;
        private readonly List<Vector3> _points = new();
        private readonly List<Vector3> _normals = new();
        // 칸 순서로 다시 늘어놓은 정점. 한 칸 안에서는 넣은 순서를 지켜 위치가 같은 정점은 먼저 넣은 쪽이 뽑힘.
        private Vector3[] _cellPoints = new Vector3[0];
        private Vector3[] _cellNormals = new Vector3[0];
        private int[] _pointCells = new int[0];
        // 쓴 자리만 되돌리므로 그 밖은 늘 개수 0.
        private readonly int[] _cellStarts = new int[SlotCount];
        private readonly int[] _cellCounts = new int[SlotCount];
        private readonly List<int> _usedCells = new();
        private bool _isBuilt;

        internal HumanoidContactSurfaceGrid(float reachMeters)
        {
            _reachMeters = reachMeters;
            _maximumRing = Mathf.CeilToInt(reachMeters / CellMeters);
            // 한 번의 껍질 탐색이 같은 자리를 두 번 지나지 않고, 접힌 다른 칸이 탐색 거리 밖에 있으려면 주기가 충분히 커야 함.
            if (_maximumRing * 4 + 2 > AxisMask)
                throw new System.ArgumentOutOfRangeException(nameof(reachMeters), reachMeters, "탐색 거리가 격자 주기에 비해 너무 큼");
        }

        internal int Count => _points.Count;

        internal void Clear()
        {
            _points.Clear();
            _normals.Clear();
            ReleaseCells();
        }

        internal void Add(Vector3 point, Vector3 normal)
        {
            ReleaseCells();
            _points.Add(point);
            _normals.Add(normal);
        }

        // 탐색 거리 안 최근접 정점과 법선. 격자를 안쪽 껍질부터 넓혀 가며, 찾은 거리보다 다음 껍질이 멀면 멈춤.
        internal bool TryFindNearest(Vector3 point, out HumanoidContactHit hit)
        {
            hit = default;
            if (_points.Count == 0) return false;
            if (!_isBuilt) BuildCells();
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
            hit = new HumanoidContactHit(_cellPoints[best], _cellNormals[best], bestDistance);
            return true;
        }

        // 넣은 정점을 칸별로 묶음. 첫 질의 때 한 번만 함.
        private void BuildCells()
        {
            int count = _points.Count;
            if (_pointCells.Length < count)
            {
                int capacity = Mathf.NextPowerOfTwo(count);
                _pointCells = new int[capacity];
                _cellPoints = new Vector3[capacity];
                _cellNormals = new Vector3[capacity];
            }
            for (int i = 0; i < count; i++)
            {
                Vector3Int cell = CellOf(_points[i]);
                int index = SlotOf(cell.x, cell.y, cell.z);
                _pointCells[i] = index;
                if (_cellCounts[index]++ == 0) _usedCells.Add(index);
            }
            int start = 0;
            foreach (int index in _usedCells)
            {
                _cellStarts[index] = start;
                start += _cellCounts[index];
                _cellCounts[index] = 0;
            }
            // 넣은 순서대로 칸의 다음 자리에 놓아 칸 안 순서를 지킴.
            for (int i = 0; i < count; i++)
            {
                int index = _pointCells[i];
                int slot = _cellStarts[index] + _cellCounts[index]++;
                _cellPoints[slot] = _points[i];
                _cellNormals[slot] = _normals[i];
            }
            _isBuilt = true;
        }

        // 쓴 자리의 개수만 0으로 되돌려 배열을 통째로 지우지 않음.
        private void ReleaseCells()
        {
            if (!_isBuilt) return;
            foreach (int index in _usedCells) _cellCounts[index] = 0;
            _usedCells.Clear();
            _isBuilt = false;
        }

        // 중심 칸에서 체비쇼프 거리가 ring인 껍질 칸만 x, y, z 오름차순으로 훑음. 찾은 거리보다 먼 칸은 건너뜀.
        // 건너뛴 칸에는 더 가까운 정점이 있을 수 없으므로 전부 훑을 때와 같은 정점이 뽑힘.
        private void ScanRing(Vector3 point, Vector3Int center, int ring, ref int best, ref float bestDistance)
        {
            for (int x = -ring; x <= ring; x++)
            {
                float gapX = CellGap(x, center.x, point.x);
                for (int y = -ring; y <= ring; y++)
                {
                    float gapY = CellGap(y, center.y, point.y);
                    float rowGap = gapX * gapX + gapY * gapY;
                    if (rowGap >= bestDistance) continue;
                    bool isShellRow = Mathf.Abs(x) == ring || Mathf.Abs(y) == ring;
                    // 껍질 면 위의 줄은 z 전체, 안쪽 줄은 z 양 끝 칸만 껍질에 속함.
                    int step = isShellRow ? 1 : 2 * ring;
                    for (int z = -ring; z <= ring; z += step)
                    {
                        float gapZ = CellGap(z, center.z, point.z);
                        if (rowGap + gapZ * gapZ >= bestDistance) continue;
                        int index = SlotOf(center.x + x, center.y + y, center.z + z);
                        int end = _cellStarts[index] + _cellCounts[index];
                        for (int i = _cellStarts[index]; i < end; i++)
                        {
                            float distance = (_cellPoints[i] - point).sqrMagnitude;
                            if (distance < bestDistance) { bestDistance = distance; best = i; }
                        }
                    }
                }
            }
        }

        private static int SlotOf(int x, int y, int z) =>
            ((x & AxisMask) << (AxisBits * 2)) | ((y & AxisMask) << AxisBits) | (z & AxisMask);

        // 한 축에서 점과 offset칸 떨어진 칸 사이의 최소 거리(같은 칸이면 0). 실제보다 길게 나오지 않게 여유를 뺌.
        private static float CellGap(int offset, int queryCell, float coordinate)
        {
            if (offset == 0) return 0f;
            float gap = offset > 0
                ? (queryCell + offset) * CellMeters - coordinate
                : coordinate - (queryCell + offset + 1) * CellMeters;
            return Mathf.Max(gap - CellGapMarginMeters, 0f);
        }

        private static Vector3Int CellOf(Vector3 point) => Vector3Int.FloorToInt(point / CellMeters);
    }
}
