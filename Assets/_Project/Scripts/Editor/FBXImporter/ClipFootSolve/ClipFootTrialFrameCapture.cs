using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// 지정한 프레임 구간에서 하체를 따라가는 임시 카메라로 현재 자세를 PNG로 저장함.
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

        private readonly List<Vector2Int> _ranges = new List<Vector2Int>();
        private readonly string _directory;
        private readonly float _bodyScale;
        private readonly Vector3 _viewDirection;
        private readonly Camera _camera;
        private readonly RenderTexture _target;
        private readonly Texture2D _buffer;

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
            _camera.orthographicSize = HalfViewHeightPerBodyScale * bodyScale;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.12f, 0.12f, 0.14f);
            _camera.targetTexture = _target;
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

        // 두 방식의 구도가 같도록 보정 전 골반 위치를 기준으로 카메라를 둠.
        internal void Save(string name, Vector3 sourceHips)
        {
            Vector3 aim = new Vector3(sourceHips.x, AimHeightPerBodyScale * _bodyScale, sourceHips.z);
            _camera.transform.position = aim - _viewDirection * DistancePerBodyScale * _bodyScale +
                Vector3.up * CameraRisePerBodyScale * _bodyScale;
            _camera.transform.rotation = Quaternion.LookRotation(aim - _camera.transform.position, Vector3.up);
            _camera.Render();
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = _target;
            _buffer.ReadPixels(new Rect(0, 0, ImageSize, ImageSize), 0, 0);
            RenderTexture.active = previous;
            File.WriteAllBytes(Path.Combine(_directory, name), _buffer.EncodeToPNG());
        }

        public void Dispose()
        {
            if (_camera != null) UnityEngine.Object.DestroyImmediate(_camera.gameObject);
            if (_target != null) { _target.Release(); UnityEngine.Object.DestroyImmediate(_target); }
            if (_buffer != null) UnityEngine.Object.DestroyImmediate(_buffer);
        }
    }
}
