using System.Linq;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class ClipFootSolverTests
    {
        private const float FrameRate = 60f;
        private const float LegLength = 0.8f;
        private const int FrameCount = 240;

        // 골반 관절은 제자리, 양발은 프레임별 함수로 주는 입력. 오른발은 왼발에서 0.2m 옆.
        private static ClipFootSolveInput Input(System.Func<int, Vector3> toe, System.Func<int, float> soleHeight,
            float ankleDepth = 0.7f)
        {
            var input = new ClipFootSolveInput
            {
                UpperLegs = new Vector3[2][], Ankles = new Vector3[2][], Toes = new Vector3[2][],
                SoleHeights = new float[2][], LegLengths = new[] { LegLength, LegLength },
                FrameRate = FrameRate, BodyScale = 1f,
            };
            for (int side = 0; side < 2; side++)
            {
                Vector3 shift = Vector3.right * (side * 0.2f);
                input.UpperLegs[side] = Enumerable.Repeat(shift + Vector3.up * 0.8f, FrameCount).ToArray();
                input.Toes[side] = Enumerable.Range(0, FrameCount).Select(frame => toe(frame) + shift).ToArray();
                input.Ankles[side] = input.Toes[side]
                    .Select(point => new Vector3(point.x, 0.8f - ankleDepth + point.y, point.z)).ToArray();
                input.SoleHeights[side] = Enumerable.Range(0, FrameCount).Select(soleHeight).ToArray();
            }
            return input;
        }

        private static float SolvedToeTravel(ClipFootSolveInput input, ClipFootPlan plan, int from, int to)
        {
            Vector3 start = input.Toes[0][from] + plan.FootOffsets[0][from];
            Vector3 end = input.Toes[0][to] + plan.FootOffsets[0][to];
            return new Vector2(end.x - start.x, end.z - start.z).magnitude;
        }

        [Test]
        public void Given_SourceToeDriftsWhilePlanted_When_Solving_Then_SolvedToeStaysInPlace()
        {
            // 접지 판정 속도(0.25m/s)보다 느린 프레임당 1mm 미끄럼이 100프레임 이어지는 원본.
            ClipFootSolveInput input = Input(
                frame => Vector3.forward * (Mathf.Clamp(frame, 70, 170) - 70) * 0.001f, _ => 0f);

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            Assert.That(plan.Contact[0][120], Is.True);
            Assert.That(SolvedToeTravel(input, plan, 80, 160), Is.LessThan(0.005f), "원본은 같은 구간에서 80mm 미끄러짐");
        }

        [Test]
        public void Given_StillSoleHoversJustAboveLimitThenSettles_When_Solving_Then_SoleIsOnFloorFromArrival()
        {
            // 6cm에 떠 있다가 120번 프레임부터 4cm로 내려오는 멈춘 발 — 도착한 때부터 바닥에 닿아야 함.
            ClipFootSolveInput input = Input(_ => Vector3.zero, frame => frame < 120 ? 0.06f : 0.04f);

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            Assert.That(input.SoleHeights[0][60] + plan.FootOffsets[0][60].y, Is.LessThan(0.002f));
            Assert.That(Mathf.Abs(plan.FootOffsets[0][110].y - plan.FootOffsets[0][90].y), Is.LessThan(0.002f),
                "접지 시작 직전에 발이 뒤늦게 가라앉으면 안 됨");
        }

        [Test]
        public void Given_FootNeverPlants_When_Solving_Then_LeavesSourceUnchanged()
        {
            ClipFootSolveInput input = Input(frame => new Vector3(0f, 0.3f, frame * 0.02f), _ => 0.3f);

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            Assert.That(plan.Contact[0].Any(isContact => isContact), Is.False);
            Assert.That(plan.FootOffsets[0].Max(offset => offset.magnitude), Is.LessThan(0.0001f));
            Assert.That(plan.PelvisDrop.Max(), Is.LessThan(0.0001f));
        }

        [Test]
        public void Given_PlantedSoleFloats_When_Solving_Then_LowersSoleToFloor()
        {
            ClipFootSolveInput input = Input(_ => Vector3.zero, _ => 0.02f);

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            Assert.That(plan.FootOffsets[0][120].y, Is.EqualTo(-0.02f).Within(0.001f));
        }

        [Test]
        public void Given_SwingingSoleBelowFloor_When_Solving_Then_LiftsSoleToFloor()
        {
            // 빠르게 움직여 접지가 아닌데 밑창이 바닥 아래 1cm인 원본.
            ClipFootSolveInput input = Input(frame => Vector3.forward * frame * 0.02f, _ => -0.01f);

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            Assert.That(plan.Contact[0].Any(isContact => isContact), Is.False);
            Assert.That(plan.FootOffsets[0].Min(offset => offset.y), Is.GreaterThanOrEqualTo(0.01f - 0.00001f));
        }

        [Test]
        public void Given_PlantedFootReleases_When_Solving_Then_OffsetReturnsWithoutSnap()
        {
            // 100프레임 동안 80mm 미끄러진 뒤 빠르게 떠나는 원본. 쌓인 이동량이 해제 프레임에 한꺼번에 풀리면 안 됨.
            ClipFootSolveInput input = Input(frame => frame <= 170
                ? Vector3.forward * (Mathf.Clamp(frame, 70, 170) - 70) * 0.001f
                : new Vector3(0f, 0.2f, 0.1f + (frame - 170) * 0.02f),
                frame => frame <= 170 ? 0f : 0.2f);

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            float largestOffset = plan.FootOffsets[0].Max(offset => offset.magnitude);
            float largestStep = Enumerable.Range(1, FrameCount - 1)
                .Max(frame => (plan.FootOffsets[0][frame] - plan.FootOffsets[0][frame - 1]).magnitude);
            Assert.That(largestOffset, Is.GreaterThan(0.02f), "접지 고정으로 이동량이 쌓여야 함");
            Assert.That(largestStep, Is.LessThan(largestOffset * 0.1f));
        }

        [Test]
        public void Given_TargetBeyondLegReach_When_Solving_Then_DropsPelvisWithinLimit()
        {
            // 다리를 거의 편 채(0.795m) 도착한 밑창이 바닥 위 7cm에 떠 있다 4cm로 내려와, 내리려면 다리 길이와 골반 상한을 넘음.
            ClipFootSolveInput input = Input(_ => Vector3.zero, frame => frame < 120 ? 0.07f : 0.04f, ankleDepth: 0.795f);

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            float limit = ClipFootSolver.PelvisDropLimitPerBodyScale;
            Assert.That(plan.PelvisDrop[120], Is.GreaterThan(0.01f));
            Assert.That(plan.PelvisDrop.Max(), Is.LessThanOrEqualTo(limit + 0.0001f));
            Assert.That(plan.PelvisCappedFrames, Is.GreaterThan(0));
        }

        [Test]
        public void Given_PlantedRunWithBrieflyLiftedSole_When_Solving_Then_DoesNotPullLiftedFramesToFloor()
        {
            // 발끝은 멈춰 있어 다수결이 접지로 채우지만 밑창은 두 프레임 동안 7cm 떠 있는 원본(이착지 경계·지면 탐색 실패).
            ClipFootSolveInput input = Input(_ => Vector3.zero, frame => frame == 100 || frame == 101 ? 0.07f : 0f);

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            Assert.That(plan.Contact[0][100], Is.True);
            Assert.That(plan.FootOffsets[0][100].y, Is.GreaterThan(-0.005f));
        }

        // 원본 뼈대의 발끝 궤적을 양쪽에 같은 값으로 붙임. 원본 체형 배율은 1.
        private static ClipFootSolveInput WithSource(ClipFootSolveInput input, System.Func<int, Vector3> sourceToe,
            System.Func<int, float> sourceToeHeight)
        {
            Vector3[] toes = Enumerable.Range(0, FrameCount).Select(sourceToe).ToArray();
            float[] heights = Enumerable.Range(0, FrameCount).Select(sourceToeHeight).ToArray();
            input.SourceToes = new[] { toes, toes };
            input.SourceToeHeights = new[] { heights, heights };
            input.SourceBodyScale = 1f;
            return input;
        }

        [Test]
        public void Given_SourceToePlantedWhileTargetToeMovesAndFloats_When_Solving_Then_TargetSoleIsOnFloor()
        {
            // 원본은 뒤꿈치를 든 채 발끝으로 디뎠는데, 발이 짧은 대상은 발끝이 0.36m/s로 움직이며 7cm 떠 있는 경우.
            // 대상 자세만으로는 속도·높이 기준을 모두 넘어 접지에서 빠지고 발이 뜬 채 남음.
            ClipFootSolveInput targetOnly = Input(frame => Vector3.forward * frame * 0.006f, _ => 0.07f);
            ClipFootSolveInput withSource = WithSource(
                Input(frame => Vector3.forward * frame * 0.006f, _ => 0.07f), _ => Vector3.zero, _ => 0f);

            ClipFootPlan before = ClipFootSolver.Solve(targetOnly), after = ClipFootSolver.Solve(withSource);

            Assert.That(before.Contact[0][120], Is.False, "대상 자세만으로는 놓치는 접지");
            Assert.That(after.Contact[0][120], Is.True);
            Assert.That(withSource.SoleHeights[0][120] + after.FootOffsets[0][120].y, Is.LessThan(0.002f));
        }

        [Test]
        public void Given_SourceToeLiftedWhileTargetToeIsStillAndLow_When_Solving_Then_FootIsNotPlanted()
        {
            // 원본이 든 발은 대상 자세에서 낮고 멈춰 보여도 붙잡지 않음.
            ClipFootSolveInput input = WithSource(Input(_ => Vector3.zero, _ => 0.03f), _ => Vector3.zero, _ => 0.2f);

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            Assert.That(plan.Contact[0].Any(isContact => isContact), Is.False);
            Assert.That(plan.FootOffsets[0].Max(offset => offset.magnitude), Is.LessThan(0.0001f));
        }

        [Test]
        public void Given_SmallSourceBodyWithToeMovingAtItsScale_When_Solving_Then_SourceScaleDecidesContact()
        {
            // 원본 발끝 0.18m/s는 사람 크기 원본에서는 접지, 절반 크기 원본에서는 이동. 대상 배율(1)로 재면 둘 다 접지가 됨.
            ClipFootSolveInput input = WithSource(Input(_ => Vector3.zero, _ => 0f),
                frame => Vector3.forward * frame * 0.003f, _ => 0f);
            Assert.That(ClipFootSolver.Solve(input).Contact[0][120], Is.True);

            input.SourceBodyScale = 0.5f;

            Assert.That(ClipFootSolver.Solve(input).Contact[0].Any(isContact => isContact), Is.False);
        }

        [Test]
        public void Given_SourceToePlantedButTargetSoleFarAboveFloor_When_Solving_Then_SoleIsNotPulledDown()
        {
            // 지면을 찾지 못해 공중 높이로 기록된 밑창은 원본이 접지여도 끌어내리지 않음.
            ClipFootSolveInput input = WithSource(Input(_ => Vector3.zero, _ => 10f), _ => Vector3.zero, _ => 0f);

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            Assert.That(plan.Contact[0][120], Is.True);
            Assert.That(plan.FootOffsets[0].Min(offset => offset.y), Is.GreaterThan(-0.001f));
        }

        [Test]
        public void Given_FootSettlesFlatAfterToeLands_When_Solving_Then_SoleStaysNearFloorFromFirstContactFrame()
        {
            // 원본 발끝은 120번 프레임에 닿고, 대상 밑창은 그때 23mm 위에서 여섯 프레임에 걸쳐 내려앉는 착지(춤에서 가장 흔한 모양).
            // 이동량이 늦게 따라가면 닿은 뒤 1~2프레임 동안 신발이 바닥에서 떠 보임.
            ClipFootSolveInput input = WithSource(
                Input(_ => Vector3.zero, frame => frame < 120
                    ? 0.023f + (120 - frame) * 0.007f
                    : Mathf.Max(0f, 0.023f - (frame - 120) * 0.004f)),
                frame => Vector3.forward * (Mathf.Min(frame, 120) * 0.02f), frame => frame < 120 ? 0.2f : 0f);

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            int landing = System.Array.IndexOf(plan.Contact[0], true);
            Assert.That(landing, Is.EqualTo(120).Within(1));
            float highest = Enumerable.Range(landing, 20)
                .Max(frame => input.SoleHeights[0][frame] + plan.FootOffsets[0][frame].y);
            Assert.That(highest, Is.LessThan(0.005f));
        }

        [Test]
        public void Given_CoupledFrames_When_SolvingOffsets_Then_MatchesHandSolvedMinimum()
        {
            // d0² + (d1−3)² + (d1−d0)² 의 최소: 2d0−d1=0, 2d1−d0=3 → d0=1, d1=2.
            double[] solved = ClipFootSolver.SolveOffsets(new[] { 0d, 1d }, new[] { 0d, 0d }, new[] { 1d, 1d }, new[] { 0d, 3d });

            Assert.That(solved, Is.EqualTo(new[] { 1d, 2d }).Within(1e-12));
        }

        [Test]
        public void Given_MovedAnkleBeyondReach_When_CalculatingPelvisDrop_Then_ReturnsShortfall()
        {
            // 다리를 다 편 0.8m에서 발목을 10cm 더 내리면 골반이 10cm 내려와야 닿음. 닿는 목표는 0.
            double drop = ClipFootSolver.RequiredPelvisDrop(Vector3.up, new Vector3(0f, 0.2f, 0f), Vector3.down * 0.1f, 0.8f);
            double none = ClipFootSolver.RequiredPelvisDrop(Vector3.up, new Vector3(0f, 0.4f, 0f), Vector3.down * 0.1f, 0.8f);

            Assert.That(drop, Is.EqualTo(0.1d).Within(1e-6));
            Assert.That(none, Is.EqualTo(0d));
        }

        [Test]
        public void Given_HipRisesBrieflyWhileLegIsAlmostStraight_When_Solving_Then_PlantedFootStaysWithinReach()
        {
            // 다리를 거의 편 채(0.785m) 디딘 발을 2cm 내려야 하는데 골반이 세 프레임만 8mm 솟는 원본.
            // 골반 곡선은 부드럽게 이어져 그 순간 필요한 만큼을 다 내려가지 못하므로, 다리에 남긴 여유로 닿아야 함.
            ClipFootSolveInput input = Input(_ => Vector3.zero, _ => 0.02f, ankleDepth: 0.785f);
            for (int frame = 119; frame <= 121; frame++)
                for (int side = 0; side < 2; side++)
                    input.UpperLegs[side][frame] += Vector3.up * 0.008f;

            ClipFootPlan plan = ClipFootSolver.Solve(input);

            Assert.That(plan.Contact[0][120], Is.True);
            Assert.That(plan.FootOffsets[0][120].y, Is.LessThan(-0.018f));
            float longest = Enumerable.Range(110, 21).Max(frame => Vector3.Distance(
                input.UpperLegs[0][frame] + Vector3.down * plan.PelvisDrop[frame],
                input.Ankles[0][frame] + plan.FootOffsets[0][frame]));
            Assert.That(longest, Is.LessThanOrEqualTo(ClipFootSolver.MaximumLegExtension * LegLength + 0.0001f));
        }

        [Test]
        public void Given_OnlyPointGoals_When_SolvingOffsets_Then_ReturnsGoals()
        {
            double[] zero = new double[4], one = { 1d, 1d, 1d, 1d }, goals = { 3d, -1d, 2d, 5d };

            double[] solved = ClipFootSolver.SolveOffsets(zero, zero, one, goals);

            Assert.That(solved, Is.EqualTo(goals).Within(1e-12));
        }

        [Test]
        public void Given_GoalsChangeAtSteadySpeed_When_SolvingSmoothCurve_Then_ReturnsGoals()
        {
            double[] weights = Enumerable.Repeat(0.5d, 12).ToArray();
            double[] goals = Enumerable.Range(0, 12).Select(frame => 4d - frame * 3d).ToArray();

            Assert.That(ClipFootSolver.SolveSmoothCurve(8d, weights, goals), Is.EqualTo(goals).Within(1e-9));
        }

        [Test]
        public void Given_UnevenGoals_When_SolvingSmoothCurve_Then_NoSingleFrameChangeLowersCost()
        {
            double[] weights = { 1d, 0.5d, 2d, 1d, 0.02d, 0.02d, 1d, 1d }, goals = { 0d, 3d, -1d, 4d, 0d, 0d, -2d, 5d };
            const double curveWeight = 8d;
            double Cost(double[] curve) =>
                Enumerable.Range(0, curve.Length).Sum(f => weights[f] * System.Math.Pow(curve[f] - goals[f], 2)) +
                Enumerable.Range(1, curve.Length - 2)
                    .Sum(f => curveWeight * System.Math.Pow(curve[f - 1] - 2d * curve[f] + curve[f + 1], 2));

            double[] solved = ClipFootSolver.SolveSmoothCurve(curveWeight, weights, goals);

            foreach (double change in new[] { -0.0001d, 0.0001d })
                for (int frame = 0; frame < solved.Length; frame++)
                {
                    double[] changed = (double[])solved.Clone();
                    changed[frame] += change;
                    Assert.That(Cost(changed), Is.GreaterThan(Cost(solved)), $"{frame}번 프레임");
                }
        }
    }
}
