using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 원본 Humanoid 클립에서 몸 위치 글리치 구간을 찾아, 모든 곡선의 그 구간 내부 키를 앞뒤 경계 사이 선형 보간한 사본을 만듦.
    /// 원본 에셋은 바꾸지 않음. 접지가 발을 고정하면 원본의 한 프레임 골반 튐이 무릎 흔들림으로 증폭되므로 보정 전에 제거함.
    /// 손·팔뚝 근육이 사람이 낼 수 없게 급전환하는 구간(팔뚝 비틀림 뒤집힘 등)은 그쪽 팔 곡선만 앞뒤 프레임에 나눠 회전시킴.
    /// 부위별 한 프레임 멈춤(중복 프레임) 뒤 따라잡기는 그 부위 곡선의 멈춘 프레임을 앞뒤 사이로 채움.
    /// 팔뚝 비틀림이 180도를 넘으면 재생기가 아래팔을 뒤집으므로, 170도를 넘는 만큼을 위팔 비틀림으로 옮김.
    /// </summary>
    internal sealed class HumanoidSourceClipCleanup
    {
        private const string RootPositionPrefix = "RootT.";

        // 외부가 준비된 클립 참조를 보관해도 유효하도록, 다른 원본이 들어올 때만 이전 사본을 파괴함.
        private AnimationClip _source;
        private AnimationClip _cleaned;

        internal int RepairedWindowCount { get; private set; }
        // 손·팔뚝 급전환을 앞뒤 프레임에 나눈 창 수(좌우 합).
        internal int RetimedTransitionCount { get; private set; }
        // 부위별 한 프레임 멈춤(중복 프레임)을 앞뒤 사이로 채운 수.
        internal int FrozenFrameCount { get; private set; }
        internal bool IsEnabled { get; set; } = true;

        /// <summary>정리할 구간이 있으면 정리 사본, 꺼져 있거나 없거나 곡선을 읽을 수 없으면 원본을 돌려줌.</summary>
        internal AnimationClip Resolve(AnimationClip source)
        {
            if (source == null || !IsEnabled) return source;
            if (source == _source) return _cleaned != null ? _cleaned : source;
            Release();
            _source = source;
            _cleaned = TryCreateCleaned(source, out int windows, out int retimed, out int frozen);
            RepairedWindowCount = windows;
            RetimedTransitionCount = retimed;
            FrozenFrameCount = frozen;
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
            RepairedWindowCount = RetimedTransitionCount = FrozenFrameCount = 0;
        }

#if UNITY_EDITOR
        private static readonly string[] Sides = { "Left", "Right" };

        // 몸 위치 글리치 창은 모든 곡선에, 손·팔뚝 급전환 창은 그쪽 팔뚝·손·손가락 곡선에만 적용함.
        // 급전환은 몸 위치 보간 뒤의 곡선으로 재서 이미 고친 프레임을 다시 잡지 않음.
        private static AnimationClip TryCreateCleaned(AnimationClip source, out int windowCount, out int retimedCount, out int frozenCount)
        {
            windowCount = retimedCount = frozenCount = 0;
            if (!source.humanMotion || source.frameRate <= 0f) return null;
            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(source);
            var curves = new AnimationCurve[bindings.Length];
            for (int b = 0; b < bindings.Length; b++) curves[b] = AnimationUtility.GetEditorCurve(source, bindings[b]);
            var changed = new bool[bindings.Length];
            if (TrySampleRootPositions(source, bindings, out List<Vector3> positions))
            {
                List<Vector2Int> windows = HumanoidClipSpikeDetector.FindRepairWindows(positions);
                windowCount = windows.Count;
                for (int b = 0; b < curves.Length; b++)
                    changed[b] |= curves[b] != null && RepairWindows(curves[b], windows, source.frameRate);
            }
            foreach (string side in Sides)
                retimedCount += RetimeFastTransitions(source, bindings, curves, changed, side);
            frozenCount = RepairFrozenFrames(source, bindings, curves, changed);
            foreach (string side in Sides)
                MoveExcessForearmTwist(source, bindings, curves, changed, side);
            bool hasChange = System.Array.IndexOf(changed, true) >= 0;
            if (!hasChange) return null;
            AnimationClip cleaned = Object.Instantiate(source);
            cleaned.name = source.name;
            cleaned.hideFlags = HideFlags.DontSave;
            for (int b = 0; b < bindings.Length; b++)
                if (changed[b]) AnimationUtility.SetEditorCurve(cleaned, bindings[b], curves[b]);
            return cleaned;
        }

        // 팔뚝 비틀림·손목은 항상 나누고, 위팔(비틀림·들기)·팔꿈치 굽힘·손가락은 창 안에서 그 곡선도 크게 바뀐 경우만 나눠 실제 움직임을 지우지 않음.
        // 위팔: 다른 클립의 팔꿈치 뒤집힘은 위팔 비틀림(약 1.9)·팔꿈치 굽힘(약 2.0)이 한 프레임에 함께 튀어, 위팔만 남기면 팔꿈치·손목과 어긋나 더 빨리 돎(2026-12-01 juvenile f5338).
        private const float ParticipatingStep = 0.2f;

        private static int RetimeFastTransitions(AnimationClip source, EditorCurveBinding[] bindings, AnimationCurve[] curves,
            bool[] changed, string side)
        {
            SplitTransitionCurves(bindings, curves, side, out List<int> detect, out List<int> optional);
            if (detect.Count == 0) return 0;
            List<Vector2Int> windows = HumanoidFastTransitionDetector.FindRetimeWindows(
                GroupSteps(detect.ConvertAll(b => curves[b]), source));
            int retimed = 0;
            foreach (Vector2Int window in windows)
            {
                var single = new List<Vector2Int> { window };
                bool any = false;
                foreach (int b in detect)
                    any |= RetimeCurve(curves, changed, b, single, source.frameRate);
                foreach (int b in optional)
                    if (MaximumStep(curves[b], window, source.frameRate) >= ParticipatingStep)
                        any |= RetimeCurve(curves, changed, b, single, source.frameRate);
                if (any) retimed++;
            }
            return retimed;
        }

        // 창 경계 프레임에 키가 없으면(키 축소 임포트) 현재 값으로 키를 넣은 뒤 보간함.
        private static bool RetimeCurve(AnimationCurve[] curves, bool[] changed, int b, List<Vector2Int> windows, float frameRate)
        {
            foreach (Vector2Int window in windows)
                foreach (int frame in new[] { window.x, window.y })
                    if (FindKey(curves[b].keys, frame / frameRate, frameRate) < 0)
                        curves[b].AddKey(frame / frameRate, curves[b].Evaluate(frame / frameRate));
            bool repaired = RepairWindows(curves[b], windows, frameRate);
            changed[b] |= repaired;
            return repaired;
        }

        // 앞 단계가 고친 곡선에서 그쪽 팔뚝 비틀림이 한계를 넘은 프레임만 위팔 비틀림과 함께 바꿈.
        private static void MoveExcessForearmTwist(AnimationClip source, EditorCurveBinding[] bindings, AnimationCurve[] curves,
            bool[] changed, string side)
        {
            int forearm = System.Array.FindIndex(bindings, binding => binding.propertyName == side + " Forearm Twist In-Out");
            int arm = System.Array.FindIndex(bindings, binding => binding.propertyName == side + " Arm Twist In-Out");
            bool hasBothCurves = forearm >= 0 && arm >= 0 && curves[forearm] != null && curves[arm] != null;
            if (hasBothCurves && MoveExcessTwist(curves[forearm], curves[arm], source.frameRate))
                changed[forearm] = changed[arm] = true;
        }

        // 부위(좌우 다리·좌우 팔·몸통)별 근육 곡선 최대 변화로 한 프레임 멈춤을 찾아 그 부위 곡선만 앞뒤 사이로 채움.
        // 발 IK는 다리 근육이 아니라 발 목표 곡선으로 발을 놓으므로, 다리가 멈춘 프레임은 그쪽 발 목표도 함께 채움.
        private static int RepairFrozenFrames(AnimationClip source, EditorCurveBinding[] bindings, AnimationCurve[] curves, bool[] changed)
        {
            var groups = new Dictionary<string, List<int>>();
            for (int b = 0; b < bindings.Length; b++)
            {
                string group = MuscleGroupOf(bindings[b].propertyName);
                if (curves[b] == null || group == null) continue;
                if (!groups.TryGetValue(group, out List<int> members)) groups[group] = members = new List<int>();
                members.Add(b);
            }
            int repaired = 0;
            foreach (KeyValuePair<string, List<int>> group in groups)
            {
                List<int> members = group.Value;
                List<int> frozen = HumanoidFrozenFrameDetector.FindFrozenFrames(GroupSteps(members.ConvertAll(b => curves[b]), source));
                for (int b = 0; b < bindings.Length; b++)
                    if (curves[b] != null && HumanoidFootGoalCurves.LegOf(bindings[b].propertyName) == group.Key) members.Add(b);
                foreach (int frame in frozen)
                {
                    var window = new List<Vector2Int> { new Vector2Int(frame - 1, frame + 1) };
                    bool any = false;
                    foreach (int b in members) any |= RetimeCurve(curves, changed, b, window, source.frameRate);
                    if (any) repaired++;
                }
            }
            return repaired;
        }

        // 근육 곡선의 부위 묶음 이름. 몸 위치·IK 목표(RootT.x, LeftFootQ.w 등)는 null로 뺌.
        private static string MuscleGroupOf(string name)
        {
            bool isGoalChannel = name.Length > 2 && name[name.Length - 2] == '.' && "xyzw".IndexOf(name[name.Length - 1]) >= 0;
            if (isGoalChannel) return null;
            foreach (string side in Sides)
            {
                bool isSided = name.StartsWith(side + " ", System.StringComparison.Ordinal) ||
                    name.StartsWith(side + "Hand.", System.StringComparison.Ordinal);
                if (!isSided || name.Contains("Eye")) continue;
                bool isLeg = name.Contains("Leg") || name.Contains("Foot") || name.Contains("Toes");
                return side + (isLeg ? " Leg" : " Arm");
            }
            return "Body";
        }

        // 감지·항상 나눔: 손목·팔뚝 비틀림. 함께 크게 바뀔 때만 나눔: 위팔·팔꿈치 굽힘·손가락.
        private static void SplitTransitionCurves(EditorCurveBinding[] bindings, AnimationCurve[] curves, string side,
            out List<int> detect, out List<int> optional)
        {
            detect = new List<int>();
            optional = new List<int>();
            for (int b = 0; b < bindings.Length; b++)
            {
                string name = bindings[b].propertyName;
                if (curves[b] == null) continue;
                bool isWristOrTwist = name.StartsWith(side + " Hand ", System.StringComparison.Ordinal) ||
                    name.StartsWith(side + " Forearm Twist", System.StringComparison.Ordinal);
                if (isWristOrTwist) detect.Add(b);
                else if (name.StartsWith(side + " Forearm", System.StringComparison.Ordinal) ||
                    name.StartsWith(side + " Arm ", System.StringComparison.Ordinal) ||
                    name.StartsWith(side + "Hand.", System.StringComparison.Ordinal)) optional.Add(b);
            }
        }

        private static float MaximumStep(AnimationCurve curve, Vector2Int window, float frameRate)
        {
            float step = 0f;
            for (int f = window.x + 1; f <= window.y; f++)
                step = Mathf.Max(step, Mathf.Abs(curve.Evaluate(f / frameRate) - curve.Evaluate((f - 1) / frameRate)));
            return step;
        }

        // 프레임마다 곡선 묶음 중 가장 크게 바뀐 값. steps[i] = i-1→i.
        private static List<float> GroupSteps(List<AnimationCurve> curves, AnimationClip clip)
        {
            int frames = Mathf.RoundToInt(clip.length * clip.frameRate) + 1;
            var steps = new List<float>(frames) { 0f };
            for (int f = 1; f < frames; f++)
            {
                float step = 0f;
                foreach (AnimationCurve curve in curves)
                    step = Mathf.Max(step, Mathf.Abs(curve.Evaluate(f / clip.frameRate) - curve.Evaluate((f - 1) / clip.frameRate)));
                steps.Add(step);
            }
            return steps;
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
        private static AnimationClip TryCreateCleaned(AnimationClip source, out int windowCount, out int retimedCount, out int frozenCount)
        {
            windowCount = retimedCount = frozenCount = 0;
            return null;
        }
#endif

        // 재생기는 팔뚝 비틀림이 180도를 넘으면 반대쪽 각도로 읽어 그 절반을 받는 아래팔을 한 프레임에 뒤집음.
        // 프레임 사이 보간도 닿지 않게 10도 앞을 한계로 둠(한계 앞 키의 기울기가 프레임당 67도일 때까지 안전함. 지금 모션은 27도 이하).
        // 근육값 1은 90도임(지금 캐릭터는 모두 기본 범위를 씀).
        private const float MaximumForearmTwist = 170f / 90f;

        /// <summary>
        /// 팔뚝 비틀림이 한계를 넘은 만큼을 위팔 비틀림으로 옮기고, 옮긴 키가 있는지 돌려줌. 두 비틀림의 합은 그대로임.
        /// 이만큼 비틀리는 때는 팔꿈치가 거의 펴져 두 축이 겹치므로 손의 위치와 방향은 거의 바뀌지 않음.
        /// </summary>
        // ponytail: 굽은 팔에서 한계를 넘으면 손 위치도 옮겨짐(지금 모션 10개에는 없음). 그런 모션이 생기면 굽힘에 따라 옮길 몫을 줄임.
        internal static bool MoveExcessTwist(AnimationCurve forearmTwist, AnimationCurve armTwist, float frameRate)
        {
            Keyframe[] forearmKeys = forearmTwist.keys, armKeys = armTwist.keys;
            bool hasMoved = false;
            for (int k = 0; k < forearmKeys.Length; k++)
            {
                float twist = forearmKeys[k].value, limited = Mathf.Clamp(twist, -MaximumForearmTwist, MaximumForearmTwist);
                if (twist == limited) continue;
                int armKey = FindKey(armKeys, forearmKeys[k].time, frameRate);
                // 같은 프레임에 위팔 키가 없으면 합을 지킬 수 없음. 일부만 옮기면 더 자주 뒤집히므로 두 곡선 모두 그대로 둠.
                if (armKey < 0) return false;
                // 값과 기울기를 함께 옮겨 프레임 사이에서도 합을 지키고, 이어서 넘친 구간의 팔뚝은 한계에 머물게 함.
                armKeys[armKey].value += twist - limited;
                armKeys[armKey].inTangent += forearmKeys[k].inTangent;
                armKeys[armKey].outTangent += forearmKeys[k].outTangent;
                forearmKeys[k].value = limited;
                forearmKeys[k].inTangent = forearmKeys[k].outTangent = 0f;
                hasMoved = true;
            }
            if (!hasMoved) return false;
            forearmTwist.keys = forearmKeys;
            armTwist.keys = armKeys;
            return true;
        }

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
