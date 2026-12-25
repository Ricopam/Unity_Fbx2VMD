using System;
using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>한쪽 신발이 클립 내내 숙인 각과 원본 발끝 움직임. 각은 도 단위이며 신발 앞이 아래로 숙을수록 커짐.</summary>
    internal sealed class ClipFootRollInput
    {
        // 대상 신발의 발 쪽과 발가락 쪽이 숙인 각. 둘의 차이(발 - 발가락)가 발볼에서 꺾인 각임.
        internal float[] FootPitch;
        internal float[] ToePitch;
        // 원본 뼈대의 발끝(발볼에 있는 발가락 뼈) 궤적과 높이(m), 원본 체형 배율.
        internal Vector3[] SourceToes;
        internal float[] SourceToeHeights;
        internal float SourceBodyScale;
        internal float BodyScale;
        internal float FrameRate;
        // 대상 신발이 바닥에 닿는 두 점(발볼, 앞코) 사이 거리(m).
        internal float BallToTipMeters;

        internal int FrameCount => FootPitch.Length;
    }

    /// <summary>프레임별로 신발에 더할 각(도).</summary>
    internal sealed class ClipFootRoll
    {
        // 발이 숙인 각에 더하는 값.
        internal float[] FootDegrees;
        // 발볼이 꺾인 각에 더하는 값.
        internal float[] BendDegrees;
        // 신발을 곧게 세워 앞코로 서는 정도(0~1). 0보다 크면 발가락 뼈 대신 앞코 끝을 바닥에 붙듦.
        internal float[] Straightness;
    }

    /// <summary>
    /// 앞꿈치로 디딘 신발의 모양을 클립 전체에서 한 번에 정함(순수 계산). 버티는 동안에는 신발을 곧게 세우고, 옮기는 동안에는 발볼을 상한까지만 접음.
    /// 프레임 순서에 따른 상태가 없어 어느 프레임을 먼저 봐도 결과가 같음.
    /// </summary>
    internal static class ClipFootRollSolver
    {
        // 발볼로 디딘 발의 뒤꿈치는 이 각까지만 듦. 50도는 뒤로 눕는 것처럼 보여 60도로 정함(2026-11-30 화면 판정).
        internal const float HeelPitchLimitDegrees = 60f;
        // 이보다 더 숙은 발은 앞꿈치로 디딘 발이 아니라 눕거나 뒤로 찬 발이라 디딤에서 뺌.
        private const float PlantedPitchLimitDegrees = 95f;
        // 꺾인 각은 시작 각부터 서서히 눌러 상한을 넘지 않게 함. 33도부터 발이 부러진 것처럼 보임(2026-12-25 화면 판정).
        internal const float BendSoftStartDegrees = 24f;
        internal const float BendLimitDegrees = 30f;
        // 발 쪽을 0도부터 10도씩 숙일 때 발볼과 앞코가 함께 바닥에 닿는 발가락 쪽 각(굽 있는 신발에서 잰 값).
        // ponytail: 앞코가 들려 있지 않은 평평한 신발은 발볼이 몇 mm 뜰 수 있음. 그런 모델이 눈에 띄면 밑창 모양에서 직접 구함.
        private const float RestingPitchStepDegrees = 10f;
        private static readonly float[] RestingToePitches = { 2.5f, 5f, 6.4f, 7.2f, 7.6f, 7.5f, 6.8f, 5.8f };
        // 뒤꿈치가 이만큼 들리는 동안 꺾임 조절을 0에서 1까지 켬. 평평하게 디딘 발은 원본 그대로 둠.
        private const float RaisedStartDegrees = 3f;
        private const float RaisedFullDegrees = 8f;
        // 더하는 각이 변하는 빠르기 상한(60fps에서 한 프레임에 발 2도, 꺾임 5도).
        internal const float FootDegreesPerSecond = 120f;
        internal const float BendDegreesPerSecond = 300f;

        // 아래 높이와 속도는 원본 뼈대에서 재므로 원본 체형 배율을 곱함. 화면으로 고른 원본(배율 0.90)에서 1cm, 3cm, 3mm, 15cm/s, 10cm/s가 되는 값임.
        private const float BallDownHeightPerBodyScale = 0.0111f;
        private const float NearFloorHeightPerBodyScale = 0.0332f;
        // 이보다 짧고 낮게 뜬 사이는 디딤이 이어진 것으로 봄.
        private const float ShortHopSeconds = 0.35f;
        // 발볼 높이의 흔들림으로 앞코가 들썩이지 않게, 이만큼 뜬 것은 디딘 것으로 봄.
        private const float LiftDeadZonePerBodyScale = 0.0033f;
        // 발볼 높이의 0점은 평평하게 디뎌 거의 멈춘 프레임의 중앙값. 그런 프레임이 모자라면 가장 낮은 5% 높이를 씀.
        // 원본 바닥에서 접지 높이 상한보다 높이 멈춘 발은 디딘 발이 아니라 든 발이므로 0점으로 삼지 않음.
        private const float FlatFootPitchDegrees = 5f;
        private const float FlatToePitchDegrees = 6f;
        private const float FlatSpeedPerBodyScale = 0.166f;
        private const float MinimumFlatSeconds = 0.5f;
        private const float FallbackFloorPercentile = 0.05f;

        // 뒤꿈치를 든 채 발볼이 이 시간 넘게 멈추면 버티는 구간으로 봄. 더 길게 잡으면 짧게 멈춘 발이 휜 채 남음.
        private const float StillSeconds = 0.2f;
        private const float StillSpeedPerBodyScale = 0.111f;
        private const float StillPitchDegrees = 25f;
        // 버티는 구간에서 신발을 펴기 시작하고 다 펴는 뒤꿈치 각. 더 높은 각에서 펴면 앞코가 갑자기 들림.
        private const float HoldStartDegrees = 10f;
        private const float HoldFullDegrees = 20f;
        // 발끝으로 선 구간: 디딘 채 이 각을 넘긴 시간이 TiptoeSeconds 이상이면 움직이는 중에도 신발을 곧게 세움.
        private const float TiptoeStartDegrees = 30f;
        private const float TiptoeFullDegrees = 50f;
        private const float TiptoeSeconds = 0.15f;

        internal static ClipFootRoll Solve(ClipFootRollInput input)
        {
            Validate(input);
            float[] lifts = MeasureBallLifts(input);
            bool[] isNearFloor = FindFramesBelow(input, lifts, NearFloorHeightPerBodyScale);
            float[] foot = LimitHeelPitch(input, lifts, isNearFloor);
            float[] straightness = new float[input.FrameCount];
            StraightenHeldStance(input, isNearFloor, straightness);
            StraightenTiptoeStance(input, isNearFloor, foot, straightness);
            return new ClipFootRoll
            {
                FootDegrees = foot,
                BendDegrees = SolveBend(input, lifts, isNearFloor, foot, straightness),
                Straightness = straightness,
            };
        }

        /// <summary>
        /// 접지 중 제자리에 붙들 점의 궤적. 평소에는 발가락 뼈, 신발을 곧게 세운 프레임에서는 앞코 끝이 움직인 만큼을 이어 더함.
        /// 몸을 돌리는 디딤은 원본처럼 발볼을 축으로 돌고, 신발을 세울 때는 앞코 끝이 미끄러지지 않음.
        /// </summary>
        internal static Vector3[] BuildGripPath(Vector3[] toes, Vector3[] tips, float[] straightness)
        {
            if (toes.Length != tips.Length || toes.Length != straightness.Length)
                throw new ArgumentException("발가락 뼈와 앞코 끝의 프레임 수가 다릅니다.");
            var path = new Vector3[toes.Length];
            for (int frame = 0; frame < path.Length; frame++)
            {
                if (frame == 0) { path[0] = toes[0]; continue; }
                bool isOnTip = Mathf.Max(straightness[frame], straightness[frame - 1]) > 0f;
                Vector3[] grip = isOnTip ? tips : toes;
                path[frame] = path[frame - 1] + grip[frame] - grip[frame - 1];
            }
            return path;
        }

        private static void Validate(ClipFootRollInput input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            int count = input.FrameCount;
            bool isSameLength = input.ToePitch.Length == count && input.SourceToes.Length == count &&
                input.SourceToeHeights.Length == count;
            if (count == 0 || !isSameLength) throw new ArgumentException("신발 각과 원본 발끝의 프레임 수가 다르거나 비어 있습니다.");
            bool isPositive = input.FrameRate > 0f && input.SourceBodyScale > 0f && input.BodyScale > 0f && input.BallToTipMeters > 0f;
            if (!isPositive) throw new ArgumentOutOfRangeException(nameof(input), "프레임 속도, 체형 배율, 앞코까지 거리는 0보다 커야 합니다.");
        }

        // 발볼로 디딘 동안 뒤꿈치 각을 상한까지 낮추고, 디디지 않은 프레임으로는 정해진 빠르기로 줄여 이음.
        private static float[] LimitHeelPitch(ClipFootRollInput input, float[] lifts, bool[] isNearFloor)
        {
            float step = FootDegreesPerSecond / input.FrameRate;
            bool[] isBallDown = FindFramesBelow(input, lifts, BallDownHeightPerBodyScale);
            BridgeShortHops(isBallDown, isNearFloor, ShortHopSeconds * input.FrameRate);
            // 발을 떼며 뒤꿈치가 빠르게 올라가는 마지막 프레임들은 뺌. 떼기 직전에 발이 한 프레임 멈췄다 튀지 않게 함.
            for (int frame = input.FrameCount - 2; frame > 0; frame--)
            {
                bool isPushOff = !isBallDown[frame + 1] && input.FootPitch[frame] - input.FootPitch[frame - 1] > step;
                if (isPushOff) isBallDown[frame] = false;
            }
            float[] excess = Array.ConvertAll(input.FootPitch, pitch => Mathf.Min(HeelPitchLimitDegrees - pitch, 0f));
            return SpreadToNeighbors(excess, isBallDown, step);
        }

        private static void BridgeShortHops(bool[] isBallDown, bool[] isNearFloor, float maximumFrames)
        {
            foreach ((int start, int end) in FindRuns(isBallDown, false))
            {
                bool isBetweenSteps = start > 0 && end < isBallDown.Length && end - start < maximumFrames;
                if (!isBetweenSteps || Array.IndexOf(isNearFloor, false, start, end - start) >= 0) continue;
                for (int frame = start; frame < end; frame++) isBallDown[frame] = true;
            }
        }

        private static void StraightenHeldStance(ClipFootRollInput input, bool[] isNearFloor, float[] straightness)
        {
            float speedLimit = StillSpeedPerBodyScale * input.SourceBodyScale;
            int minimumFrames = Mathf.RoundToInt(StillSeconds * input.FrameRate);
            var isRaised = new bool[input.FrameCount];
            var isStill = new bool[input.FrameCount];
            for (int frame = 0; frame < isRaised.Length; frame++)
            {
                isRaised[frame] = isNearFloor[frame] && input.FootPitch[frame] > HoldStartDegrees;
                isStill[frame] = isRaised[frame] && input.FootPitch[frame] > StillPitchDegrees &&
                    MeasureBallSpeed(input, frame, ignoresHeight: true) < speedLimit;
            }
            foreach ((int stillStart, int stillEnd) in FindRuns(isStill, true))
            {
                if (stillEnd - stillStart < minimumFrames) continue;
                // 멈춘 사이뿐 아니라 뒤꿈치를 들어 올리고 내리는 동안까지 한 구간으로 폄.
                int start = stillStart, end = stillEnd;
                while (start > 0 && isRaised[start - 1]) start--;
                while (end < isRaised.Length && isRaised[end]) end++;
                RaiseStraightness(straightness, start, end, input.FootPitch, HoldStartDegrees, HoldFullDegrees);
            }
        }

        private static void StraightenTiptoeStance(ClipFootRollInput input, bool[] isNearFloor, float[] foot, float[] straightness)
        {
            int minimumFrames = Mathf.RoundToInt(TiptoeSeconds * input.FrameRate);
            int longestDip = Mathf.RoundToInt(ShortHopSeconds * input.FrameRate);
            var isRaised = Array.ConvertAll(input.FootPitch, pitch => pitch > TiptoeStartDegrees && pitch < PlantedPitchLimitDegrees);
            float[] limitedPitch = new float[input.FrameCount];
            for (int frame = 0; frame < limitedPitch.Length; frame++) limitedPitch[frame] = input.FootPitch[frame] + foot[frame];
            foreach ((int start, int end) in FindRuns(isRaised, true))
            {
                int tiptoeFrames = 0;
                for (int frame = start; frame < end; frame++)
                    if (isNearFloor[frame] && input.FootPitch[frame] > TiptoeFullDegrees) tiptoeFrames++;
                if (tiptoeFrames >= minimumFrames)
                    RaiseStraightness(straightness, start, end, FillShortDips(limitedPitch, start, end, longestDip), TiptoeStartDegrees, TiptoeFullDegrees);
            }
        }

        // 한 구간 안에서 뒤꿈치가 짧게 낮아졌다 다시 오르는 사이를, 그 앞뒤 중 덜 든 쪽의 각까지 메움.
        // 그대로 두면 앞코로 닿은 신발이 한 프레임 만에 납작해졌다 다시 서며 발목이 튐.
        private static float[] FillShortDips(float[] pitch, int start, int end, int longestDip)
        {
            var filled = (float[])pitch.Clone();
            for (int before = start; before < end; before++)
                for (int after = before + 2; after < end && after - before <= longestDip; after++)
                {
                    float level = Mathf.Min(pitch[before], pitch[after]);
                    for (int frame = before + 1; frame < after; frame++) filled[frame] = Mathf.Max(filled[frame], level);
                }
            return filled;
        }

        private static void RaiseStraightness(float[] straightness, int start, int end, float[] pitch, float from, float to)
        {
            for (int frame = start; frame < end; frame++)
                straightness[frame] = Mathf.Max(straightness[frame], Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, pitch[frame])));
        }

        // 디딘 동안에는 발가락 쪽이 바닥에 닿는 각으로 접고, 곧게 세우는 만큼 폄. 공중에서는 원본 꺾임을 상한까지만 둠.
        private static float[] SolveBend(ClipFootRollInput input, float[] lifts, bool[] isNearFloor, float[] foot, float[] straightness)
        {
            int count = input.FrameCount;
            float step = BendDegreesPerSecond / input.FrameRate;
            float[] source = new float[count], limited = new float[count], flatBend = new float[count], change = new float[count];
            for (int frame = 0; frame < count; frame++)
            {
                float footPitch = input.FootPitch[frame] + foot[frame];
                float restingPitch = SampleRestingToePitch(footPitch);
                source[frame] = Mathf.DeltaAngle(input.ToePitch[frame], input.FootPitch[frame]);
                limited[frame] = LimitBend(source[frame]);
                flatBend[frame] = Mathf.Max(LimitBend(footPitch - restingPitch), 0f);
                float floorPitch = ResolveFloorToePitch(input, restingPitch, input.ToePitch[frame], lifts[frame]);
                float goal = Mathf.Max(LimitBend(footPitch - floorPitch), 0f) * (1f - straightness[frame]);
                float raised = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RaisedStartDegrees, RaisedFullDegrees, input.FootPitch[frame]));
                change[frame] = raised * (goal - limited[frame]);
            }
            change = LimitStep(SpreadToNeighbors(change, isNearFloor, step), step);
            var added = new float[count];
            for (int frame = 0; frame < count; frame++)
            {
                float bend = limited[frame] + change[frame];
                // 더 꺾을 때는 그 순간 바닥에 붙는 각까지만 꺾음. 뒤꿈치를 빨리 내릴 때 앞코가 들리지 않게 함.
                if (change[frame] > 0f) bend = Mathf.Min(bend, Mathf.Max(limited[frame], flatBend[frame]));
                // 펼 때는 곧은 신발까지만 폄. 원본에서 이미 바닥 쪽으로 굽은 발가락은 그대로 둠.
                else bend = Mathf.Max(bend, Mathf.Min(limited[frame], 0f));
                added[frame] = Mathf.Min(bend, BendLimitDegrees) - source[frame];
            }
            return added;
        }

        // 발볼이 뜬 만큼 발가락 쪽을 더 숙여 앞코가 바닥에 남게 함. 원본이 숙인 각보다 더 숙이지는 않음.
        private static float ResolveFloorToePitch(ClipFootRollInput input, float restingPitch, float toePitch, float lift)
        {
            float sourceLift = Mathf.Max(lift - LiftDeadZonePerBodyScale * input.SourceBodyScale, 0f);
            float targetLift = sourceLift * input.BodyScale / input.SourceBodyScale;
            float tilt = Mathf.Asin(Mathf.Clamp01(targetLift / input.BallToTipMeters)) * Mathf.Rad2Deg;
            return Mathf.Min(restingPitch + tilt, Mathf.Max(toePitch, restingPitch));
        }

        private static float SampleRestingToePitch(float footPitch)
        {
            int last = RestingToePitches.Length - 1;
            float position = Mathf.Clamp(footPitch / RestingPitchStepDegrees, 0f, last);
            int before = Mathf.FloorToInt(position), after = Mathf.Min(before + 1, last);
            return Mathf.Lerp(RestingToePitches[before], RestingToePitches[after], position - before);
        }

        private static float LimitBend(float degrees)
        {
            if (degrees <= BendSoftStartDegrees) return degrees;
            float room = BendLimitDegrees - BendSoftStartDegrees;
            return BendSoftStartDegrees + room * (float)Math.Tanh((degrees - BendSoftStartDegrees) / room);
        }

        private static float[] MeasureBallLifts(ClipFootRollInput input)
        {
            float speedLimit = FlatSpeedPerBodyScale * input.SourceBodyScale;
            float highestFloor = ClipFootContactLabeler.HeightLimitPerBodyScale * input.SourceBodyScale;
            var flatHeights = new List<float>();
            for (int frame = 0; frame < input.FrameCount; frame++)
            {
                bool isFlatStance = Mathf.Abs(input.FootPitch[frame]) < FlatFootPitchDegrees &&
                    Mathf.Abs(input.ToePitch[frame]) < FlatToePitchDegrees &&
                    input.SourceToeHeights[frame] < highestFloor &&
                    MeasureBallSpeed(input, frame, ignoresHeight: false) < speedLimit;
                if (isFlatStance) flatHeights.Add(input.SourceToeHeights[frame]);
            }
            bool hasFlatStance = flatHeights.Count >= MinimumFlatSeconds * input.FrameRate;
            var heights = hasFlatStance ? flatHeights : new List<float>(input.SourceToeHeights);
            heights.Sort();
            float floor = heights[(int)(heights.Count * (hasFlatStance ? 0.5f : FallbackFloorPercentile))];
            // 거의 바닥에 닿지 않은 발은 디딘 높이를 알 수 없어 원본 바닥을 0점으로 씀.
            if (floor >= highestFloor) floor = 0f;
            return Array.ConvertAll(input.SourceToeHeights, height => height - floor);
        }

        // 앞뒤 한 프레임 사이의 발볼 속도(m/s). 높이는 원본의 위쪽 축으로 잰 값으로 빼서, 원본이 월드에서 기울어 있어도 수평 속도가 맞음.
        private static float MeasureBallSpeed(ClipFootRollInput input, int frame, bool ignoresHeight)
        {
            int before = Mathf.Max(frame - 1, 0), after = Mathf.Min(frame + 1, input.FrameCount - 1);
            if (before == after) return 0f;
            Vector3 travel = input.SourceToes[after] - input.SourceToes[before];
            float climb = ignoresHeight ? input.SourceToeHeights[after] - input.SourceToeHeights[before] : 0f;
            float distance = Mathf.Sqrt(Mathf.Max(travel.sqrMagnitude - climb * climb, 0f));
            return distance / (after - before) * input.FrameRate;
        }

        private static bool[] FindFramesBelow(ClipFootRollInput input, float[] lifts, float heightPerBodyScale)
        {
            float heightLimit = heightPerBodyScale * input.SourceBodyScale;
            var isBelow = new bool[lifts.Length];
            for (int frame = 0; frame < isBelow.Length; frame++)
                isBelow[frame] = lifts[frame] < heightLimit && input.FootPitch[frame] < PlantedPitchLimitDegrees;
            return isBelow;
        }

        // 값이 value로 이어지는 구간들의 [시작, 끝) 번호.
        private static List<(int Start, int End)> FindRuns(bool[] values, bool value)
        {
            var runs = new List<(int, int)>();
            for (int start = 0; start < values.Length; start++)
            {
                if (values[start] != value) continue;
                int end = start + 1;
                while (end < values.Length && values[end] == value) end++;
                runs.Add((start, end));
                start = end;
            }
            return runs;
        }

        // 켜진 프레임의 값은 그대로 두고, 꺼진 프레임으로는 한 프레임에 step씩 줄어들며 이어지게 함.
        private static float[] SpreadToNeighbors(float[] values, bool[] isActive, float step)
        {
            int count = values.Length;
            var spread = new float[count];
            // 더하는 값과 빼는 값이 서로 지우지 않게 부호별로 따로 이음.
            foreach (float sign in new[] { 1f, -1f })
            {
                var envelope = new float[count];
                for (int i = 0; i < count; i++)
                {
                    envelope[i] = isActive[i] ? Mathf.Max(sign * values[i], 0f) : 0f;
                    if (i > 0 && !isActive[i]) envelope[i] = Mathf.Max(envelope[i], envelope[i - 1] - step);
                }
                for (int i = count - 2; i >= 0; i--)
                    if (!isActive[i]) envelope[i] = Mathf.Max(envelope[i], envelope[i + 1] - step);
                for (int i = 0; i < count; i++) spread[i] += sign * envelope[i];
            }
            return spread;
        }

        // 이웃 프레임과의 차이가 step을 넘지 않는 위쪽·아래쪽 포락선의 가운데를 씀.
        private static float[] LimitStep(float[] values, float step)
        {
            int count = values.Length;
            float[] upper = (float[])values.Clone(), lower = (float[])values.Clone();
            for (int i = 1; i < count; i++)
            {
                upper[i] = Mathf.Max(upper[i], upper[i - 1] - step);
                lower[i] = Mathf.Min(lower[i], lower[i - 1] + step);
            }
            for (int i = count - 2; i >= 0; i--)
            {
                upper[i] = Mathf.Max(upper[i], upper[i + 1] - step);
                lower[i] = Mathf.Min(lower[i], lower[i + 1] + step);
            }
            for (int i = 0; i < count; i++) upper[i] = (upper[i] + lower[i]) * 0.5f;
            return upper;
        }
    }
}
