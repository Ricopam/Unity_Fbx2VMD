using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// 원본 Humanoid 클립에서 몸 위치 글리치 구간을 찾아, 모든 곡선의 그 구간 내부 키를 앞뒤 경계 사이 선형 보간한 사본을 만듦.
    /// 원본 에셋은 바꾸지 않음. 접지가 발을 고정하면 원본의 한 프레임 골반 튐이 무릎 흔들림으로 증폭되므로 보정 전에 제거함.
    /// </summary>
    internal sealed class HumanoidSourceClipCleanup
    {
        private const string RootPositionPrefix = "RootT.";

        // 외부가 준비된 클립 참조를 보관해도 유효하도록, 다른 원본이 들어올 때만 이전 사본을 파괴함.
        private AnimationClip _source;
        private AnimationClip _cleaned;

        internal int RepairedWindowCount { get; private set; }
        internal bool IsEnabled { get; set; } = true;

        /// <summary>정리할 구간이 있으면 정리 사본, 꺼져 있거나 없거나 곡선을 읽을 수 없으면 원본을 돌려줌.</summary>
        internal AnimationClip Resolve(AnimationClip source)
        {
            if (source == null || !IsEnabled) return source;
            if (source == _source) return _cleaned != null ? _cleaned : source;
            Release();
            _source = source;
            _cleaned = TryCreateCleaned(source, out int windows);
            RepairedWindowCount = windows;
            return _cleaned != null ? _cleaned : source;
        }

        /// <summary>정리 사본이면 원본 에셋 클립, 아니면 그대로 돌려줌. 에셋 경로로 원본 정보를 찾는 경로가 씀.</summary>
        internal AnimationClip AssetOf(AnimationClip clip) => clip != null && clip == _cleaned ? _source : clip;

        internal void Release()
        {
            if (_cleaned != null)
            {
                if (Application.isPlaying) Object.Destroy(_cleaned);
                else Object.DestroyImmediate(_cleaned);
            }
            _source = _cleaned = null;
            RepairedWindowCount = 0;
        }

#if UNITY_EDITOR
        private static AnimationClip TryCreateCleaned(AnimationClip source, out int windowCount)
        {
            windowCount = 0;
            if (!source.humanMotion) return null;
            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(source);
            if (!TrySampleRootPositions(source, bindings, out List<Vector3> positions)) return null;
            List<Vector2Int> windows = HumanoidClipSpikeDetector.FindRepairWindows(positions);
            if (windows.Count == 0) return null;
            AnimationClip cleaned = Object.Instantiate(source);
            cleaned.name = source.name;
            cleaned.hideFlags = HideFlags.DontSave;
            foreach (EditorCurveBinding binding in bindings)
            {
                AnimationCurve curve = AnimationUtility.GetEditorCurve(cleaned, binding);
                if (curve == null || !RepairWindows(curve, windows, source.frameRate)) continue;
                AnimationUtility.SetEditorCurve(cleaned, binding, curve);
            }
            windowCount = windows.Count;
            return cleaned;
        }

        private static bool TrySampleRootPositions(AnimationClip clip, EditorCurveBinding[] bindings, out List<Vector3> positions)
        {
            positions = null;
            var axes = new AnimationCurve[3];
            foreach (EditorCurveBinding binding in bindings)
            {
                int axis = binding.propertyName == RootPositionPrefix + "x" ? 0 : binding.propertyName == RootPositionPrefix + "y" ? 1 :
                    binding.propertyName == RootPositionPrefix + "z" ? 2 : -1;
                if (axis >= 0) axes[axis] = AnimationUtility.GetEditorCurve(clip, binding);
            }
            if (axes[0] == null || axes[1] == null || axes[2] == null || clip.frameRate <= 0f) return false;
            int frames = Mathf.RoundToInt(clip.length * clip.frameRate) + 1;
            positions = new List<Vector3>(frames);
            for (int f = 0; f < frames; f++)
            {
                float t = f / clip.frameRate;
                positions.Add(new Vector3(axes[0].Evaluate(t), axes[1].Evaluate(t), axes[2].Evaluate(t)));
            }
            return true;
        }
#else
        // ponytail: 빌드에는 곡선 편집 API가 없어 원본을 그대로 씀. 빌드 지원 시 임포트 단계 정리로 옮김.
        private static AnimationClip TryCreateCleaned(AnimationClip source, out int windowCount)
        {
            windowCount = 0;
            return null;
        }
#endif

        // 창 경계 프레임 키 사이를 직선으로 잇고 접선도 같은 기울기로 맞춤. 경계 키가 없는 곡선은 건드리지 않음.
        private static bool RepairWindows(AnimationCurve curve, List<Vector2Int> windows, float frameRate)
        {
            Keyframe[] keys = curve.keys;
            bool changed = false;
            foreach (Vector2Int window in windows)
            {
                int start = FindKey(keys, window.x / frameRate, frameRate), end = FindKey(keys, window.y / frameRate, frameRate);
                if (start < 0 || end <= start + 1) continue;
                float slope = (keys[end].value - keys[start].value) / (keys[end].time - keys[start].time);
                for (int k = start + 1; k < end; k++)
                {
                    Keyframe key = keys[k];
                    key.value = keys[start].value + slope * (key.time - keys[start].time);
                    key.inTangent = key.outTangent = slope;
                    keys[k] = key;
                }
                // 경계 키의 창 쪽 접선도 맞춰 프레임 사이 평가에서 곡선이 휘며 튐이 남지 않게 함.
                Keyframe first = keys[start], last = keys[end];
                first.outTangent = slope; last.inTangent = slope;
                keys[start] = first; keys[end] = last;
                changed = true;
            }
            if (changed) curve.keys = keys;
            return changed;
        }

        private static int FindKey(Keyframe[] keys, float time, float frameRate)
        {
            float tolerance = 0.5f / frameRate;
            int low = 0, high = keys.Length - 1;
            while (low <= high)
            {
                int mid = (low + high) / 2;
                if (Mathf.Abs(keys[mid].time - time) <= tolerance) return mid;
                if (keys[mid].time < time) low = mid + 1; else high = mid - 1;
            }
            return -1;
        }
    }
}
