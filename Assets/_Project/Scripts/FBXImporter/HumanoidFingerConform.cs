using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 몸에 닿은 손의 손가락을 표면에 맞게 다시 굽힘.
    /// 손가락마다 굽힘 변화량(도) 하나만 두고, 옷에 잠긴 손가락은 펴고 가까이 뜬 네 손가락은 굽힘. 엄지는 펴기만 함.
    /// </summary>
    internal sealed class HumanoidFingerConform
    {
        internal const int FingerCount = 4;
        // 네 손가락 뒤에 엄지를 둠. 엄지 본이나 표본이 없는 모델은 엄지만 건너뜀.
        internal const int DigitCount = FingerCount + 1;
        internal const int ThumbIndex = FingerCount;
        // 엄지를 손등 쪽으로 펴는 한계. 손바닥 법선 기준으로 36도까지 폈을 때 잠긴 엄지 401개 중 297개가 목표에 닿음(2026-12-11 YYB 시험).
        // ponytail: 엄지는 펴기만 함. 뜬 엄지를 표면 쪽으로 굽히는 것은 시험하지 않아 넣지 않음.
        private const float MaximumThumbExtendDegrees = 36f;
        // 가장 깊은 마디 표본을 계산용 표면 바깥 이 거리에 둠(화면의 옷 표면이 계산용 표면보다 바깥에 있음).
        private const float TargetClearanceMeters = 0.004f;
        // 목표보다 이 거리 이내로 떠 있는 손가락만 표면 쪽으로 굽힘. 더 멀면 원본 손 모양을 그대로 둠.
        private const float MaximumCurlGapMeters = 0.015f;
        // 손 밀어내기(3mm 간격) 뒤에 손바닥을 목표 거리까지 더 빼는 양의 상한.
        internal const float MaximumPalmPushMeters = 0.015f;
        private const float CoarseStepDegrees = 6f;
        // 굽힐 때 거친 한 걸음에 이만큼도 표면에 가까워지지 않으면 멈춤. 펼 때는 가장 얕은 깊이와 이 차이 안이면 같은 효과로 봄.
        private const float MinimumGainPerStepMeters = 0.0005f;
        // 끝까지 펴도 이만큼도 못 빠지면 펴지 않음. 손등·손날이 표면을 향한 손, 뿌리만 잠긴 손가락이 한계 각도까지 돌아가는 것을 막음.
        private const float MinimumExtendGainMeters = 0.001f;
        // 엄지 펴기로 빠지는 깊이가 펴는 크기(각도 × 첫 두 마디 길이)의 이 비율보다 작으면 펴지 않음.
        // 2026-12-12 YYB 실측: 0.1은 잠긴 행 158→166으로 거의 유지하며 켬이 더 깊은 큰 사례(최대 +7mm)를 없앰. 0.2는 308, 0.35는 451로 풀리는 엄지가 크게 줆.
        private const float MinimumGainPerTravel = 0.1f;
        // 탐색 규칙이나 적용 상수를 바꾸면 올려 이전 궤적 기준 캐시를 버리게 함.
        internal const int CacheVersion = 8;
        private const float FineStepDegrees = 1.5f;
        private const float MaximumExtendDegrees = 60f;
        private const float MaximumCurlDegrees = 30f;
        // 네 손가락 변화량이 평균에서 이 각도 넘게 벌어지지 않게 묶어 손가락이 부채꼴로 어긋나지 않게 함.
        private const float MaximumSpreadFromMeanDegrees = 12f;
        // 손등 쪽으로 꺾일 수 있는 첫 마디 한계.
        private const float MaximumBackBendDegrees = 20f;
        // 마디별 굽힘 한계(Lin, Wu & Huang 2000)와 끝 마디 = 둘째 마디의 2/3 연동.
        private static readonly float[] MaximumFlexDegrees = { 90f, 110f, 90f };
        private const float DistalCoupling = 0.67f;
        private const float MinimumAxisSquaredLength = 1e-8f;
        // 펼 때는 첫 마디가, 굽힐 때는 둘째 마디가 주로 움직임.
        private static readonly float[] ExtendWeights = { 1f, 0.6f, 0.4f };
        private static readonly float[] CurlWeights = { 0.5f, 1f, DistalCoupling };

        private static readonly HumanBodyBones[][] LeftFingerBones =
        {
            new[] { HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal },
            new[] { HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal },
            new[] { HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal },
            new[] { HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal },
            new[] { HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal },
        };
        private static readonly HumanBodyBones[][] RightFingerBones =
        {
            new[] { HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal },
            new[] { HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal },
            new[] { HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal },
            new[] { HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal },
            new[] { HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal },
        };

        private readonly HumanoidHandContactField _field;
        private readonly bool _isRight;
        private readonly Transform _hand;
        private readonly Transform[][] _fingers;
        private readonly int[][] _samples;
        private readonly int[] _palmSamples;
        private readonly Quaternion[] _restored = new Quaternion[3];
        private readonly bool[] _isSearched = new bool[FingerCount];
        private readonly Quaternion[] _rotationsBeforeApply = new Quaternion[DigitCount * 3];
        private readonly bool[] _isApplied = new bool[DigitCount];
        private readonly float[] _extendDepths = new float[Mathf.CeilToInt(MaximumExtendDegrees / CoarseStepDegrees)];

        private HumanoidFingerConform(HumanoidHandContactField field, bool isRight, Transform hand, Transform[][] fingers, int[][] samples)
        {
            var palmBones = new Transform[FingerCount + 1];
            palmBones[FingerCount] = hand;
            for (int finger = 0; finger < FingerCount; finger++) palmBones[finger] = fingers[finger][0];
            _palmSamples = field.CollectSamplesOn(isRight, palmBones);
            _field = field;
            _isRight = isRight;
            _hand = hand;
            _fingers = fingers;
            _samples = samples;
        }

        /// <summary>네 손가락의 세 마디와 손가락별 표본이 모두 있을 때만 만듦. 본 구성이 다른 모델은 null로 기능이 꺼짐. 엄지는 없어도 만듦.</summary>
        internal static HumanoidFingerConform TryCreate(Animator animator, bool isRight, HumanoidHandContactField field)
        {
            if (animator == null || field == null)
                return null;
            Transform hand = animator.GetBoneTransform(isRight ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
            if (hand == null)
                return null;
            var fingers = new Transform[DigitCount][];
            var samples = new int[DigitCount][];
            for (int finger = 0; finger < DigitCount; finger++)
            {
                fingers[finger] = FindChain(animator, (isRight ? RightFingerBones : LeftFingerBones)[finger]);
                samples[finger] = fingers[finger] != null ? field.CollectSamplesUnder(isRight, fingers[finger][0]) : null;
                bool isUsable = samples[finger] != null && samples[finger].Length > 0;
                if (isUsable)
                    continue;
                if (finger != ThumbIndex)
                    return null;
                fingers[finger] = null;
            }
            return new HumanoidFingerConform(field, isRight, hand, fingers, samples);
        }

        private static Transform[] FindChain(Animator animator, HumanBodyBones[] bones)
        {
            var chain = new Transform[bones.Length];
            for (int joint = 0; joint < bones.Length; joint++)
            {
                chain[joint] = animator.GetBoneTransform(bones[joint]);
                if (chain[joint] == null)
                    return null;
            }
            return chain;
        }

        /// <summary>
        /// 손바닥과 손가락 첫 마디가 목표 거리보다 깊으면 손 전체를 더 뺄 벡터. 손가락 굽힘으로는 뿌리 쪽 잠김을 못 풀기 때문에 먼저 적용함.
        /// </summary>
        internal Vector3 MeasurePalmPush() =>
            _field.MeasureSurfacePush(_isRight, _palmSamples, TargetClearanceMeters, MaximumPalmPushMeters);

        /// <summary>
        /// 현재 자세에서 손가락별 굽힘 변화량(도, 음수는 펴기)을 잼. 자세는 바꾸지 않음.
        /// 표면 후보가 없는 손가락은 0.
        /// </summary>
        /// <returns>이 자세에서 엄지를 펴도 되는 한계(도, 0 이하). 제한이 없으면 음의 무한대.</returns>
        internal float Measure(float[] curls)
        {
            System.Array.Clear(curls, 0, DigitCount);
            if (!_field.GatherAroundHand(_isRight))
                return float.NegativeInfinity;
            Vector3 palmNormal = PalmNormal(_hand, _fingers[0][0], _fingers[FingerCount - 1][0], _isRight);
            for (int finger = 0; finger < FingerCount; finger++)
                _isSearched[finger] = TryMeasureFinger(finger, palmNormal, out curls[finger]);
            CoupleCurls(curls, _isSearched);
            if (_fingers[ThumbIndex] == null)
                return float.NegativeInfinity;
            // 엄지는 네 손가락과 따로 움직이므로 묶지 않음.
            TryMeasureFinger(ThumbIndex, palmNormal, out curls[ThumbIndex]);
            curls[ThumbIndex] = KeepWorthwhileThumbExtension(palmNormal, curls[ThumbIndex]);
            // 탐색이 고른 펴기는 이 자세에서 깊이를 줄인 각도이므로 한계가 깎지 않음(첫 걸음에 깊이가 잠깐 늘다가 더 펴야 빠지는 자세가 있음).
            return Mathf.Min(MeasureThumbExtendLimit(palmNormal), curls[ThumbIndex]);
        }

        // 고른 펴기로 빠지는 깊이가 펴는 크기에 비해 작으면 펴지 않음. 이웃 프레임에서 번져 온 펴기는 궤적 검증 단계가 깊어질 때만 막음.
        private float KeepWorthwhileThumbExtension(Vector3 palmNormal, float curl)
        {
            if (Mathf.Approximately(curl, 0f))
                return 0f;
            Transform[] chain = _fingers[ThumbIndex];
            for (int joint = 0; joint < 3; joint++) _restored[joint] = chain[joint].localRotation;
            float baseDepth = _field.MaximumDepth(_isRight, _samples[ThumbIndex]);
            float gain = baseDepth - DepthAt(chain, ThumbIndex, palmNormal, curl);
            Restore(chain);
            float length = Vector3.Distance(chain[0].position, chain[1].position) + Vector3.Distance(chain[1].position, chain[2].position);
            return IsExtensionWorthwhile(gain, curl, length) ? curl : 0f;
        }

        /// <summary>
        /// 펴서 빠지는 깊이가 펴는 크기(각도 × 첫 두 마디 길이)의 일정 비율 이상인지. 마디별 가중치와 관절 한계는 반영하지 않은 어림값임.
        /// 펴는 쪽에 몸이 있는 자세는 많이 펴도 조금밖에 안 빠져, 평활된 궤적이 엄지를 벌린 채 몸 쪽으로 두게 됨(2026-12-12 실측: 36도에 2.3mm).
        /// 길이 비율이라 모델 크기와 무관함.
        /// </summary>
        internal static bool IsExtensionWorthwhile(float gainMeters, float curlDegrees, float chainLengthMeters) =>
            gainMeters >= MinimumGainPerTravel * Mathf.Abs(curlDegrees) * Mathf.Deg2Rad * chainLengthMeters;

        /// <summary>
        /// 현재 자세에서 엄지를 주어진 만큼 폈을 때 펴지 않은 것보다 표면 쪽으로 더 들어가는지. 자세는 바꾸지 않음.
        /// 탐색은 프레임마다 고른 각도만 확인하지만 재생은 평활로 생긴 중간 각도를 쓰므로, 만든 궤적을 결과로 확인하는 데 씀.
        /// </summary>
        internal bool DoesThumbCurlDeepen(float curl)
        {
            Transform[] chain = _fingers[ThumbIndex];
            if (chain == null || Mathf.Approximately(curl, 0f) || !_field.GatherAroundHand(_isRight))
                return false;
            Vector3 palmNormal = PalmNormal(_hand, _fingers[0][0], _fingers[FingerCount - 1][0], _isRight);
            for (int joint = 0; joint < 3; joint++) _restored[joint] = chain[joint].localRotation;
            float untouchedDepth = _field.MaximumDepth(_isRight, _samples[ThumbIndex]);
            float depth = DepthAt(chain, ThumbIndex, palmNormal, curl);
            Restore(chain);
            return IsDeeperThanUntouched(untouchedDepth, depth);
        }

        /// <summary>목표 거리보다 바깥에서 조금 가까워지는 것은 문제로 보지 않고, 목표 거리 안에서 손대지 않은 것보다 깊어질 때만 참.</summary>
        internal static bool IsDeeperThanUntouched(float untouchedDepth, float depth) =>
            depth > -TargetClearanceMeters && depth > untouchedDepth + MinimumGainPerStepMeters;

        // 엄지를 펴면 계산용 표면 안으로 들어가거나 이미 들어간 엄지가 더 깊어지기 시작하는 각도 직전까지를 한계로 잼.
        // 표면 밖 여유 구간에서 조금 가까워지는 것까지 막으면 잠긴 엄지를 거의 못 폄(2026-12-11 YYB 실측: 오른손 잠김 388→321에 그침).
        // 엄지는 펴는 쪽에 몸이 있는 자세가 있어, 이웃 프레임에서 번져 온 펴기가 엄지를 몸에 넣는 것을 궤적 단계에서 막는 데 씀(2026-12-11 YYB 실측: 번진 펴기로 최대 36mm 더 잠김).
        private float MeasureThumbExtendLimit(Vector3 palmNormal)
        {
            Transform[] chain = _fingers[ThumbIndex];
            for (int joint = 0; joint < 3; joint++) _restored[joint] = chain[joint].localRotation;
            // 지금은 표면 후보가 없는 엄지도 펴면 닿을 수 있어 그대로 훑음.
            float baseDepth = _field.MaximumDepth(_isRight, _samples[ThumbIndex]);
            float allowedDepth = Mathf.Max(baseDepth, 0f) + MinimumGainPerStepMeters;
            float limit = 0f;
            for (float trial = -CoarseStepDegrees; trial >= -MaximumThumbExtendDegrees; trial -= CoarseStepDegrees)
            {
                if (DepthAt(chain, ThumbIndex, palmNormal, trial) > allowedDepth)
                    break;
                limit = trial;
            }
            Restore(chain);
            return limit;
        }

        /// <summary>현재 자세의 손가락을 변화량만큼 굽힘. 굽히기 전 회전은 <see cref="RestoreApplied"/>가 되돌릴 수 있게 저장함.</summary>
        internal void Apply(float[] curls)
        {
            Vector3 palmNormal = PalmNormal(_hand, _fingers[0][0], _fingers[FingerCount - 1][0], _isRight);
            for (int finger = 0; finger < DigitCount; finger++)
            {
                // 굽히지 않는 손가락은 저장·복원도 하지 않아, 다른 보정(엄지 변형 가드 등)이 그 본에 쓴 값을 덮지 않음.
                _isApplied[finger] = _fingers[finger] != null && !Mathf.Approximately(curls[finger], 0f);
                if (!_isApplied[finger])
                    continue;
                for (int joint = 0; joint < 3; joint++)
                    _rotationsBeforeApply[finger * 3 + joint] = _fingers[finger][joint].localRotation;
                ApplyCurl(_fingers[finger], palmNormal, curls[finger]);
            }
        }

        /// <summary>
        /// 직전 <see cref="Apply"/>가 굽힌 손가락을 굽히기 전 회전으로 되돌림.
        /// 재생기가 값이 바뀌지 않은 본을 다시 쓰지 않는 모델에서 굽힘이 평가마다 누적되는 것을 막음.
        /// </summary>
        internal void RestoreApplied()
        {
            for (int finger = 0; finger < DigitCount; finger++)
            {
                if (!_isApplied[finger])
                    continue;
                _isApplied[finger] = false;
                for (int joint = 0; joint < 3; joint++)
                {
                    // Play 종료나 캐릭터 교체로 모델이 먼저 파괴되면 되돌릴 본이 없음.
                    Transform bone = _fingers[finger][joint];
                    if (bone != null)
                        bone.localRotation = _rotationsBeforeApply[finger * 3 + joint];
                }
            }
        }

        // 잠긴 손가락은 목표 거리에 올 때까지 펴고, 가까이 뜬 손가락은 목표 거리를 넘기 직전까지 굽힘.
        private bool TryMeasureFinger(int finger, Vector3 palmNormal, out float curl)
        {
            curl = 0f;
            Transform[] chain = _fingers[finger];
            for (int joint = 0; joint < 3; joint++) _restored[joint] = chain[joint].localRotation;
            float target = -TargetClearanceMeters;
            float baseDepth = _field.MaximumDepth(_isRight, _samples[finger]);
            bool isNearSurface = !float.IsNegativeInfinity(baseDepth);
            // 거친 간격으로 목표를 넘는 구간을 찾고 그 안만 촘촘히 다시 봄(전 프레임을 촘촘히 훑으면 준비 시간이 4배가 됨).
            bool isLocked = isNearSurface && baseDepth > target;
            bool isThumb = finger == ThumbIndex;
            bool isWithinCurlGap = !isThumb && isNearSurface && !isLocked && baseDepth > target - MaximumCurlGapMeters;
            int maximumSteps = isThumb ? Mathf.CeilToInt(MaximumThumbExtendDegrees / CoarseStepDegrees) : _extendDepths.Length;
            if (isLocked)
            {
                // 첫 걸음은 뿌리 표본에 막혀 효과가 없다가 더 펴야 빠지는 자세가 있어 끝까지 훑고 고름.
                float best = baseDepth;
                bool hasReachedTarget = false;
                int steps = 0;
                for (; steps < maximumSteps && !hasReachedTarget; steps++)
                {
                    _extendDepths[steps] = DepthAt(chain, finger, palmNormal, -CoarseStepDegrees * (steps + 1));
                    best = Mathf.Min(best, _extendDepths[steps]);
                    hasReachedTarget = _extendDepths[steps] <= target;
                }
                if (hasReachedTarget)
                {
                    curl = -CoarseStepDegrees * steps;
                    for (float trial = curl + CoarseStepDegrees - FineStepDegrees; trial > curl; trial -= FineStepDegrees)
                    {
                        if (DepthAt(chain, finger, palmNormal, trial) > target)
                            continue;
                        curl = trial;
                        break;
                    }
                }
                else if (best <= baseDepth - MinimumExtendGainMeters)
                {
                    // 목표에는 못 닿아도 뚜렷이 빠지면, 가장 얕은 깊이와 같은 효과를 내는 가장 작은 각도까지만 폄.
                    int step = 0;
                    while (_extendDepths[step] > best + MinimumGainPerStepMeters) step++;
                    curl = -CoarseStepDegrees * (step + 1);
                }
            }
            else if (isWithinCurlGap)
            {
                float reached = baseDepth;
                for (float trial = CoarseStepDegrees; trial <= MaximumCurlDegrees; trial += CoarseStepDegrees)
                {
                    float depth = DepthAt(chain, finger, palmNormal, trial);
                    if (depth > target || depth < reached + MinimumGainPerStepMeters)
                        break;
                    reached = depth;
                    curl = trial;
                }
                float coarse = curl;
                for (float trial = coarse + FineStepDegrees; trial < coarse + CoarseStepDegrees && trial <= MaximumCurlDegrees; trial += FineStepDegrees)
                {
                    float depth = DepthAt(chain, finger, palmNormal, trial);
                    if (depth > target || depth <= reached)
                        break;
                    reached = depth;
                    curl = trial;
                }
            }
            Restore(chain);
            return isLocked || isWithinCurlGap;
        }

        private float DepthAt(Transform[] chain, int finger, Vector3 palmNormal, float curl)
        {
            Restore(chain);
            ApplyCurl(chain, palmNormal, curl);
            return _field.MaximumDepth(_isRight, _samples[finger]);
        }

        private void Restore(Transform[] chain)
        {
            for (int joint = 0; joint < 3; joint++) chain[joint].localRotation = _restored[joint];
        }

        /// <summary>손바닥이 향하는 방향. 검지·새끼 첫 마디가 만드는 평면의 법선이며 좌우 손에서 부호가 반대임.</summary>
        internal static Vector3 PalmNormal(Transform hand, Transform indexProximal, Transform littleProximal, bool isRight)
        {
            Vector3 normal = Vector3.Cross(indexProximal.position - hand.position, littleProximal.position - hand.position);
            return normal.normalized * (isRight ? -1f : 1f);
        }

        /// <summary>
        /// 손가락 세 마디를 손바닥 쪽(양수) 또는 손등 쪽(음수)으로 굽힘. 세 마디가 같은 굽힘 축(첫 마디 방향 × 손바닥 법선)을 씀.
        /// 마디별 한계를 넘는 몫은 버려 역으로 꺾이거나 과하게 접히지 않게 함.
        /// </summary>
        internal static void ApplyCurl(Transform[] chain, Vector3 palmNormal, float curlDegrees)
        {
            if (Mathf.Approximately(curlDegrees, 0f))
                return;
            Vector3 proximalDirection = (chain[1].position - chain[0].position).normalized;
            Vector3 middleDirection = (chain[2].position - chain[1].position).normalized;
            Vector3 axis = Vector3.Cross(proximalDirection, palmNormal);
            // 첫 마디가 손바닥 법선과 나란한 자세(주먹)는 둘째 마디로 축을 정함. 그래도 못 정하면 그대로 둠.
            if (axis.sqrMagnitude < MinimumAxisSquaredLength) axis = Vector3.Cross(middleDirection, palmNormal);
            if (axis.sqrMagnitude < MinimumAxisSquaredLength)
                return;
            axis.Normalize();
            float proximalFlex = Mathf.Asin(Mathf.Clamp(Vector3.Dot(proximalDirection, palmNormal), -1f, 1f)) * Mathf.Rad2Deg;
            float middleFlex = Vector3.SignedAngle(proximalDirection, middleDirection, axis);
            // 끝 마디는 방향을 알 수 없는 리그가 있어 둘째 마디 굽힘에 연동된 값으로 한계를 잡음.
            float distalFlex = middleFlex * DistalCoupling;
            float[] weights = curlDegrees < 0f ? ExtendWeights : CurlWeights;
            Rotate(chain[0], axis, ClampToJoint(curlDegrees * weights[0], proximalFlex, MaximumBackBendDegrees, MaximumFlexDegrees[0]));
            Rotate(chain[1], axis, ClampToJoint(curlDegrees * weights[1], middleFlex, 0f, MaximumFlexDegrees[1]));
            Rotate(chain[2], axis, ClampToJoint(curlDegrees * weights[2], distalFlex, 0f, MaximumFlexDegrees[2]));
        }

        // 현재 굽힘에서 [-backBend, maximumFlex] 범위를 벗어나지 않는 변화량. 이미 범위 밖인 원본 자세는 더 나빠지지만 않게 함.
        private static float ClampToJoint(float delta, float currentFlex, float backBend, float maximumFlex) =>
            Mathf.Clamp(delta, Mathf.Min(-(currentFlex + backBend), 0f), Mathf.Max(maximumFlex - currentFlex, 0f));

        private static void Rotate(Transform joint, Vector3 axis, float degrees)
        {
            if (!Mathf.Approximately(degrees, 0f))
                joint.rotation = Quaternion.AngleAxis(degrees, axis) * joint.rotation;
        }

        /// <summary>
        /// 탐색 대상(잠겼거나 가까이 뜬) 손가락들의 변화량을 그 평균에서 일정 각도 이내로 묶음. 나머지는 0으로 두고 평균에도 넣지 않아
        /// 한 손가락만 잠긴 손에서 멀리 뜬 손가락이 펴기를 깎지 않게 함.
        /// </summary>
        internal static void CoupleCurls(float[] curls, bool[] isSearched)
        {
            float sum = 0f;
            int count = 0;
            for (int finger = 0; finger < FingerCount; finger++)
            {
                if (!isSearched[finger]) continue;
                sum += curls[finger];
                count++;
            }
            float mean = count > 0 ? sum / count : 0f;
            for (int finger = 0; finger < FingerCount; finger++)
                curls[finger] = isSearched[finger]
                    ? mean + Mathf.Clamp(curls[finger] - mean, -MaximumSpreadFromMeanDegrees, MaximumSpreadFromMeanDegrees)
                    : 0f;
        }
    }
}
