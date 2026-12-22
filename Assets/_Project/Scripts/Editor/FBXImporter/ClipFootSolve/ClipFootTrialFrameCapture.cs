using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 지정한 프레임 구간에서 하체를 비추는 임시 카메라로 현재 자세를 PNG로 저장함.
    /// 조준점을 프레임마다 바꾸면 따라가는 구도, 구간 내내 같게 주면 고정 구도가 됨.
    /// 발이 바닥에서 미끄러지는지 보이도록 바닥 높이에 격자를 함께 그림.
    /// 현재 제품과 시제품을 같은 구도로 찍어 좌우 비교 영상의 재료로 씀. 씬에는 아무것도 남기지 않음.
    /// </summary>
    internal sealed class ClipFootTrialFrameCapture : IDisposable
    {
        private const int ImageSize = 720;
        // 제품 카메라가 직교 투영이라 같은 투영으로 찍음. 바닥 아래 조금부터 골반 위까지 들어오는 화면 절반 높이(체형 배율 1 기준).
        private const float HalfViewHeightPerBodyScale = 0.7f;
        private const float DistancePerBodyScale = 2.5f;
        private const float AimHeightPerBodyScale = 0.5f;
        // 씬 바닥과 그 위의 그림자가 보이도록 카메라를 조준점보다 조금 높이 둠.
        private const float CameraRisePerBodyScale = 0.45f;
        // 바닥 격자: 원점 기준 고정이라 캐릭터가 움직여도 격자는 제자리에 있음. 1m마다 진한 선.
        // 씬 바닥(y=0)과 같은 높이에 두면 깊이가 겹쳐 선이 사라지므로 조금 띄움.
        private const float GridHeight = 0.003f;
        private const float GridSpacing = 0.25f;
        private const int GridHalfLineCount = 40;
        private const int StrongLineInterval = 4;
        // 씬 바닥이 흰색이라 어두운 선으로 그림.
        private static readonly Color GridColor = new Color(0.72f, 0.72f, 0.76f);
        private static readonly Color StrongGridColor = new Color(0.4f, 0.4f, 0.46f);

        private readonly List<Vector2Int> _ranges = new List<Vector2Int>();
        private readonly string _directory;
        private readonly float _bodyScale;
        private readonly Vector3 _viewDirection;
        private readonly Camera _camera;
        private readonly RenderTexture _target;
        private readonly Texture2D _buffer;
        private readonly MeshRenderer _grid;
        private readonly Mesh _gridMesh;
        private readonly Material _gridMaterial;

        /// <summary>ranges는 "300-660,2200-2560"처럼 시작-끝 프레임을 쉼표로 이은 문자열임.</summary>
        internal ClipFootTrialFrameCapture(string ranges, string directory, float bodyScale)
        {
            if (!TryParseRanges(ranges, _ranges, out string error))
                throw new ArgumentException(error);
            Camera source = Camera.main != null ? Camera.main : UnityEngine.Object.FindFirstObjectByType<Camera>();
            if (source == null) throw new InvalidOperationException("구도를 가져올 카메라가 씬에 없습니다.");
            _directory = directory;
            _bodyScale = bodyScale;
            Vector3 forward = Vector3.ProjectOnPlane(source.transform.forward, Vector3.up);
            _viewDirection = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
            Directory.CreateDirectory(directory);
            _target = new RenderTexture(ImageSize, ImageSize, 24);
            _buffer = new Texture2D(ImageSize, ImageSize, TextureFormat.RGB24, false);
            var holder = new GameObject("ClipFootTrialCamera") { hideFlags = HideFlags.HideAndDontSave };
            _camera = holder.AddComponent<Camera>();
            _camera.CopyFrom(source);
            _camera.enabled = false;
            _camera.orthographic = true;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.12f, 0.12f, 0.14f);
            _camera.targetTexture = _target;
            _gridMesh = BuildGridMesh();
            _gridMaterial = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            var gridHolder = new GameObject("ClipFootTrialFloorGrid") { hideFlags = HideFlags.HideAndDontSave };
            gridHolder.AddComponent<MeshFilter>().sharedMesh = _gridMesh;
            _grid = gridHolder.AddComponent<MeshRenderer>();
            _grid.sharedMaterial = _gridMaterial;
            // 제품 화면에는 보이지 않게 꺼 두고 찍는 순간에만 켬.
            _grid.enabled = false;
        }

        private static Mesh BuildGridMesh()
        {
            var vertices = new List<Vector3>();
            var colors = new List<Color>();
            float extent = GridHalfLineCount * GridSpacing;
            for (int line = -GridHalfLineCount; line <= GridHalfLineCount; line++)
            {
                float offset = line * GridSpacing;
                vertices.Add(new Vector3(offset, GridHeight, -extent));
                vertices.Add(new Vector3(offset, GridHeight, extent));
                vertices.Add(new Vector3(-extent, GridHeight, offset));
                vertices.Add(new Vector3(extent, GridHeight, offset));
                Color color = line % StrongLineInterval == 0 ? StrongGridColor : GridColor;
                for (int i = 0; i < 4; i++) colors.Add(color);
            }
            var indices = new int[vertices.Count];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetIndices(indices, MeshTopology.Lines, 0);
            return mesh;
        }

        internal IReadOnlyList<Vector2Int> Ranges => _ranges;

        /// <summary>"300-660,2200-2560" 형식을 (시작, 끝) 목록으로 바꿈. 형식이 틀리거나 구간이 없으면 false와 이유를 돌려줌.</summary>
        internal static bool TryParseRanges(string ranges, List<Vector2Int> parsed, out string error)
        {
            error = null;
            foreach (string range in (ranges ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] ends = range.Split('-');
                bool isValid = ends.Length == 2 && int.TryParse(ends[0], out int start) &&
                    int.TryParse(ends[1], out int end) && start >= 0 && end >= start;
                if (!isValid)
                {
                    error = $"프레임 구간 형식이 잘못되었습니다: {range}";
                    return false;
                }
                parsed.Add(new Vector2Int(int.Parse(ends[0]), int.Parse(ends[1])));
            }
            if (parsed.Count == 0) error = "캡처할 프레임 구간이 없습니다.";
            return parsed.Count > 0;
        }

        internal bool Includes(int frame)
        {
            foreach (Vector2Int range in _ranges)
                if (frame >= range.x && frame <= range.y) return true;
            return false;
        }

        // floorAim의 수평 위치를 화면 가운데에 둠. 두 방식의 구도가 같도록 호출자는 보정 전 골반 위치에서 구한 값을 넘김.
        // extraHalfView는 고정 구도에서 캐릭터가 조준점에서 벗어나는 만큼 화면을 넓히는 값(미터). 그만큼 카메라도 물러나 가까운 쪽이 잘리지 않게 함.
        internal void Save(string name, Vector3 floorAim, float extraHalfView = 0f)
        {
            _camera.orthographicSize = HalfViewHeightPerBodyScale * _bodyScale + extraHalfView;
            Vector3 aim = new Vector3(floorAim.x, AimHeightPerBodyScale * _bodyScale, floorAim.z);
            _camera.transform.position = aim - _viewDirection * (DistancePerBodyScale * _bodyScale + extraHalfView) +
                Vector3.up * CameraRisePerBodyScale * _bodyScale;
            _camera.transform.rotation = Quaternion.LookRotation(aim - _camera.transform.position, Vector3.up);
            _grid.enabled = true;
            _camera.Render();
            _grid.enabled = false;
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = _target;
            _buffer.ReadPixels(new Rect(0, 0, ImageSize, ImageSize), 0, 0);
            RenderTexture.active = previous;
            File.WriteAllBytes(Path.Combine(_directory, name), _buffer.EncodeToPNG());
        }

        public void Dispose()
        {
            if (_camera != null) UnityEngine.Object.DestroyImmediate(_camera.gameObject);
            if (_grid != null) UnityEngine.Object.DestroyImmediate(_grid.gameObject);
            if (_gridMesh != null) UnityEngine.Object.DestroyImmediate(_gridMesh);
            if (_gridMaterial != null) UnityEngine.Object.DestroyImmediate(_gridMaterial);
            if (_target != null) { _target.Release(); UnityEngine.Object.DestroyImmediate(_target); }
            if (_buffer != null) UnityEngine.Object.DestroyImmediate(_buffer);
        }
    }
}
