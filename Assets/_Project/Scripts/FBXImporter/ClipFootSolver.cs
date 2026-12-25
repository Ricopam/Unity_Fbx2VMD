using System;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>보정 전 자세에서 읽은 클립 전체의 다리 궤적. 배열은 [0=왼쪽, 1=오른쪽][프레임] 순서임.</summary>
    internal sealed class ClipFootSolveInput
    {
        internal Vector3[][] UpperLegs;
        internal Vector3[][] Ankles;
        internal Vector3[][] Toes;
        // 가장 낮은 밑창 점의 바닥 기준 높이(m). 음수면 관통.
        internal float[][] SoleHeights;
        internal float[] LegLengths;
        internal float FrameRate;
        internal float BodyScale;
        // 원본 뼈대의 발끝 궤적과 원본 바닥 기준 발끝 높이(m), 원본 체형 배율. 원본 모델이 없으면 null이며 대상 자세로 접지를 판정함.
        internal Vector3[][] SourceToes;
        internal float[][] SourceToeHeights;
        internal float SourceBodyScale;

        internal int FrameCount => Ankles[0].Length;
        internal bool HasSourceContact => SourceToes != null && SourceToeHeights != null && SourceBodyScale > 0f;
    }

    /// <summary>프레임별 발 이동량과 골반 하강량. 발 회전은 바꾸지 않음.</summary>
    internal sealed class ClipFootPlan
    {
        internal bool[][] Contact;
        internal Vector3[][] FootOffsets;
        internal float[] PelvisDrop;
        // 필요한 골반 하강이 상한을 넘어, 남는 거리를 발 미끄럼으로 흘린 프레임 수.
        internal int PelvisCappedFrames;
    }

    /// <summary>
    /// 클립 전체의 발 이동량을 한 번에 풂. 접지 중에는 발끝이 움직이지 않게, 그 밖에는 원본 움직임과
    /// 원본 궤적을 유지하게 하는 최소제곱 문제이며, 프레임 순서 상태가 없어 어느 프레임을 먼저 봐도 결과가 같음.
    /// </summary>
    internal static class ClipFootSolver
    {
        // 수평: 접지 중 발끝 고정 / 원본 프레임 간 이동 유지 / 원본 위치로 복귀. 비율이 전환 길이를 정함
        // (복귀 sqrt(1/0.001)≈32프레임, 접지 고정 유지 sqrt(1000/0.001)=1000프레임).
        internal const double ContactHoldWeight = 1000d;
        internal const double MotionKeepWeight = 1d;
        internal const double ReturnWeight = 0.001d;
        // 수직: 접지 중 밑창을 바닥에 맞춤 / 오르내리는 속도가 갑자기 바뀌는 것을 억제 / 공중에서는 원본 높이로 복귀.
        // 프레임 간 이동 자체를 누르면 닿는 순간 발이 1~2프레임 늦게 따라와 떠 보여, 속도의 변화만 누름.
        internal const double FloorMatchWeight = 1d;
        internal const double HeightCurveWeight = 8d;
        internal const double HeightReturnWeight = 0.02d;
        // 골반: 원본 자세 우선이라 하강은 이 범위까지만 허용하고 나머지는 다리가 닿는 데까지만 감.
        // 0.03에서는 뻗어 놓은 발끝이 2~9mm 떠서(YYB/satisfaction_2 f4550~4700) 기존 접지 경로의 최대 하강(59mm) 수준으로 올림.
        internal const float PelvisDropLimitPerBodyScale = 0.06f;
        internal const double PelvisSmoothWeight = 2d;
        // 다리를 완전히 펴면 무릎이 튀므로 원본이 더 펴져 있지 않은 한 이 비율까지만 폄.
        internal const float MaximumLegExtension = 0.995f;
        // 골반은 다리를 이 비율까지만 펴도 발이 닿게 내림. 골반 곡선을 부드럽게 만드느라 덜 내려간 프레임은
        // 위 상한까지 남은 길이로 닿으므로, 무릎이 끝까지 펴지며 튀거나 발이 바닥에 못 미치지 않음.
        internal const float PelvisLegExtension = 0.99f;
        // 원본이 접지인 프레임에서 대상 밑창을 바닥까지 내려 맞추는 높이 상한. 발 길이 비율 차이로 생기는 틈은 덮고,
        // 지면을 찾지 못한 프레임이나 원본 바닥 추정이 어긋나 한참 떠 있는 발은 끌어내리지 않음.
        // ponytail: YYB/satisfaction_2에서 원본 접지 프레임의 대상 밑창 높이 최대 81mm(배율 0.981)를 덮는 초기값.
        // 발이 더 짧은 모델에서 접지 프레임이 이 높이를 넘어 뜨면 값을 올림.
        internal const float SourceContactDropLimitPerBodyScale = 0.12f;

        // 원본 뼈대의 발끝 궤적이 있으면 접지를 원본에서 판정함. 대상 모델은 발 길이 비율이 달라 같은 자세에서도
        // 발끝이 뜨거나 더 빨리 움직여(뒤꿈치를 든 자세) 대상 자세만으로는 원본이 디딘 프레임을 놓침.
        internal static ClipFootPlan Solve(ClipFootSolveInput input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var plan = new ClipFootPlan { Contact = new bool[2][], FootOffsets = new Vector3[2][] };
            bool usesSource = input.HasSourceContact;
            bool isSourceLengthMismatched = usesSource && (input.SourceToes[0].Length != input.FrameCount ||
                input.SourceToes[1].Length != input.FrameCount);
            if (isSourceLengthMismatched) throw new ArgumentException("원본 발끝과 대상 자세의 프레임 수가 다릅니다.");
            float contactScale = usesSource ? input.SourceBodyScale : input.BodyScale;
            float dropLimit = usesSource ? SourceContactDropLimitPerBodyScale * input.BodyScale : float.PositiveInfinity;
            for (int side = 0; side < 2; side++)
            {
                Vector3[] contactToes = usesSource ? input.SourceToes[side] : input.Toes[side];
                float[] contactHeights = usesSource ? input.SourceToeHeights[side] : input.SoleHeights[side];
                plan.Contact[side] = ClipFootContactLabeler.Label(contactToes, contactHeights,
                    input.FrameRate, contactScale, out bool[] isArrival);
                bool[] isOnFloor = SelectFloorFrames(plan.Contact[side], isArrival, contactHeights, contactScale,
                    input.SoleHeights[side], dropLimit);
                plan.FootOffsets[side] = SolveFootOffsets(input.Toes[side], input.SoleHeights[side], plan.Contact[side],
                    isOnFloor);
            }
            plan.PelvisDrop = SolvePelvisDrop(input, plan.FootOffsets, out plan.PelvisCappedFrames);
            return plan;
        }

        // 다수결이 이웃 프레임에 맞춰 접지로 채운 프레임은 판정에 쓴 발이 실제로는 떠 있을 수 있어(이착지 경계, 지면 탐색 실패),
        // 접지이면서 판정 높이가 접지 상한 안인 프레임만 바닥에 맞춤. 도착으로 이어 붙인 프레임만 도착 상한까지 넓힘.
        private static bool[] SelectFloorFrames(bool[] contact, bool[] isArrival, float[] contactHeights,
            float contactScale, float[] soleHeights, float dropLimit)
        {
            float heightLimit = ClipFootContactLabeler.HeightLimitPerBodyScale * contactScale;
            float arrivalHeightLimit = ClipFootContactLabeler.ArrivalHeightLimitPerBodyScale * contactScale;
            var isOnFloor = new bool[contact.Length];
            for (int frame = 0; frame < contact.Length; frame++)
                isOnFloor[frame] = contact[frame] && soleHeights[frame] < dropLimit &&
                    contactHeights[frame] < (isArrival[frame] ? arrivalHeightLimit : heightLimit);
            return isOnFloor;
        }

        private static Vector3[] SolveFootOffsets(Vector3[] toes, float[] soleHeights, bool[] contact, bool[] isOnFloor)
        {
            int count = toes.Length;
            double[] x = SolveHorizontal(toes, contact, 0), z = SolveHorizontal(toes, contact, 2);
            double[] y = SolveVertical(soleHeights, isOnFloor);
            var offsets = new Vector3[count];
            for (int frame = 0; frame < count; frame++)
            {
                // 풀이가 부드럽게 만든 높이가 바닥 아래로 내려가면 관통이므로 바닥까지 올림.
                float lift = Mathf.Max((float)y[frame], -soleHeights[frame]);
                offsets[frame] = new Vector3((float)x[frame], lift, (float)z[frame]);
            }
            return offsets;
        }

        private static double[] SolveHorizontal(Vector3[] toes, bool[] contact, int axis)
        {
            int count = toes.Length;
            double[] stepWeights = new double[count], stepGoals = new double[count];
            double[] pointWeights = new double[count], pointGoals = new double[count];
            for (int frame = 0; frame < count; frame++)
            {
                pointWeights[frame] = ReturnWeight;
                bool isHeld = frame > 0 && contact[frame] && contact[frame - 1];
                stepWeights[frame] = isHeld ? ContactHoldWeight : MotionKeepWeight;
                // 접지 중에는 원본이 움직인 만큼 되돌려 발끝이 제자리에 있게 함.
                stepGoals[frame] = isHeld ? -(double)(toes[frame][axis] - toes[frame - 1][axis]) : 0d;
            }
            return SolveOffsets(stepWeights, stepGoals, pointWeights, pointGoals);
        }

        private static double[] SolveVertical(float[] soleHeights, bool[] isOnFloor)
        {
            int count = soleHeights.Length;
            double[] pointWeights = new double[count], pointGoals = new double[count];
            for (int frame = 0; frame < count; frame++)
            {
                pointWeights[frame] = isOnFloor[frame] ? FloorMatchWeight : HeightReturnWeight;
                pointGoals[frame] = isOnFloor[frame] ? -soleHeights[frame] : 0d;
            }
            return SolveSmoothCurve(HeightCurveWeight, pointWeights, pointGoals);
        }

        private static float[] SolvePelvisDrop(ClipFootSolveInput input, Vector3[][] footOffsets, out int cappedFrames)
        {
            int count = input.FrameCount;
            double limit = PelvisDropLimitPerBodyScale * input.BodyScale;
            double[] stepWeights = new double[count], stepGoals = new double[count];
            double[] pointWeights = new double[count], pointGoals = new double[count];
            cappedFrames = 0;
            for (int frame = 0; frame < count; frame++)
            {
                double required = 0d;
                for (int side = 0; side < 2; side++)
                    required = Math.Max(required, RequiredPelvisDrop(input.UpperLegs[side][frame],
                        input.Ankles[side][frame], footOffsets[side][frame], input.LegLengths[side]));
                if (required > limit) cappedFrames++;
                stepWeights[frame] = PelvisSmoothWeight;
                pointWeights[frame] = 1d;
                pointGoals[frame] = Math.Min(required, limit);
            }
            double[] solved = SolveOffsets(stepWeights, stepGoals, pointWeights, pointGoals);
            return Array.ConvertAll(solved, drop => (float)Math.Max(0d, drop));
        }

        // 다리를 PelvisLegExtension까지만 펴고 옮긴 발목에 닿도록 골반을 내려야 하는 최소 거리. 그 안에서 닿으면 0.
        internal static double RequiredPelvisDrop(Vector3 upperLeg, Vector3 ankle, Vector3 footOffset, float legLength)
        {
            Vector3 original = ankle - upperLeg, moved = original + footOffset;
            double reach = Math.Max(PelvisLegExtension * (double)legLength, original.magnitude);
            double horizontalSquared = (double)moved.x * moved.x + (double)moved.z * moved.z;
            double verticalReach = Math.Sqrt(Math.Max(0d, reach * reach - horizontalSquared));
            return Math.Max(0d, -moved.y - verticalReach);
        }

        /// <summary>
        /// Σ stepWeights[f]·(d[f]−d[f−1]−stepGoals[f])² + Σ pointWeights[f]·(d[f]−pointGoals[f])² 를 최소로 하는 d를 구함.
        /// 삼중대각 연립방정식이라 프레임 수에 비례하는 시간에 정확히 풀림. stepWeights[0]은 쓰지 않음.
        /// </summary>
        internal static double[] SolveOffsets(double[] stepWeights, double[] stepGoals,
            double[] pointWeights, double[] pointGoals)
        {
            int count = pointWeights.Length;
            if (stepWeights.Length != count || stepGoals.Length != count || pointGoals.Length != count)
                throw new ArgumentException("가중치와 목표의 프레임 수가 다릅니다.");
            double[] diagonal = new double[count], right = new double[count];
            for (int frame = 0; frame < count; frame++)
            {
                double before = frame > 0 ? stepWeights[frame] : 0d;
                double after = frame < count - 1 ? stepWeights[frame + 1] : 0d;
                diagonal[frame] = pointWeights[frame] + before + after;
                right[frame] = pointWeights[frame] * pointGoals[frame] +
                    (frame > 0 ? before * stepGoals[frame] : 0d) -
                    (frame < count - 1 ? after * stepGoals[frame + 1] : 0d);
                if (diagonal[frame] <= 0d) throw new ArgumentException("모든 프레임에 양수 가중치가 필요합니다.");
            }
            // 전진 소거 뒤 후진 대입. 이웃 프레임 결합 계수는 -stepWeights임.
            for (int frame = 1; frame < count; frame++)
            {
                double factor = -stepWeights[frame] / diagonal[frame - 1];
                diagonal[frame] += factor * stepWeights[frame];
                right[frame] -= factor * right[frame - 1];
            }
            var solution = new double[count];
            for (int frame = count - 1; frame >= 0; frame--)
            {
                double next = frame < count - 1 ? stepWeights[frame + 1] * solution[frame + 1] : 0d;
                solution[frame] = (right[frame] + next) / diagonal[frame];
            }
            return solution;
        }

        /// <summary>
        /// curveWeight·Σ (d[f−1]−2·d[f]+d[f+1])² + Σ pointWeights[f]·(d[f]−pointGoals[f])² 를 최소로 하는 d를 구함.
        /// 일정한 속도로 바뀌는 곡선은 누르지 않음. 대칭 5중 대각 연립방정식이라 프레임 수에 비례하는 시간에 정확히 풀림.
        /// </summary>
        internal static double[] SolveSmoothCurve(double curveWeight, double[] pointWeights, double[] pointGoals)
        {
            int count = pointWeights.Length;
            if (pointGoals.Length != count) throw new ArgumentException("가중치와 목표의 프레임 수가 다릅니다.");
            // previous[f]와 second[f]는 각각 한 프레임 전, 두 프레임 전과의 결합 계수임.
            double[] diagonal = new double[count], previous = new double[count], second = new double[count];
            var solution = new double[count];
            for (int frame = 0; frame < count; frame++)
            {
                if (pointWeights[frame] <= 0d) throw new ArgumentException("모든 프레임에 양수 가중치가 필요합니다.");
                diagonal[frame] = pointWeights[frame];
                solution[frame] = pointWeights[frame] * pointGoals[frame];
            }
            for (int center = 1; center < count - 1; center++)
            {
                diagonal[center - 1] += curveWeight;
                diagonal[center] += 4d * curveWeight;
                diagonal[center + 1] += curveWeight;
                previous[center] -= 2d * curveWeight;
                previous[center + 1] -= 2d * curveWeight;
                second[center + 1] += curveWeight;
            }
            // 전진 소거로 계수를 소거 비율로 바꾼 뒤 후진 대입함.
            for (int frame = 1; frame < count; frame++)
            {
                if (frame > 1)
                {
                    double secondCoupling = second[frame];
                    second[frame] /= diagonal[frame - 2];
                    previous[frame] -= secondCoupling * previous[frame - 1];
                    diagonal[frame] -= second[frame] * secondCoupling;
                    solution[frame] -= second[frame] * solution[frame - 2];
                }
                double previousCoupling = previous[frame];
                previous[frame] /= diagonal[frame - 1];
                diagonal[frame] -= previous[frame] * previousCoupling;
                solution[frame] -= previous[frame] * solution[frame - 1];
            }
            for (int frame = count - 1; frame >= 0; frame--)
            {
                solution[frame] /= diagonal[frame];
                if (frame < count - 1) solution[frame] -= previous[frame + 1] * solution[frame + 1];
                if (frame < count - 2) solution[frame] -= second[frame + 2] * solution[frame + 2];
            }
            return solution;
        }
    }
}
