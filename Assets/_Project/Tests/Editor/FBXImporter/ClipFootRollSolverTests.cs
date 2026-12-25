using System;
using System.Linq;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    /// <summary>
    /// 앞꿈치로 디딘 신발의 각을 정하는 규칙을 합성 동작으로 검증함. 실제 재생 자세에 적용되는지는 ClipFootRollPlaybackTests가 확인함.
    /// </summary>
    public class ClipFootRollSolverTests
    {
        private const float DefaultFrameRate = 60f;
        // 원본 발볼(발가락 뼈)이 평평하게 디뎠을 때의 높이. 규칙이 이 높이를 스스로 찾아 0으로 삼아야 함.
        private const float StandingBallHeight = 0.02f;
        private const float BallToTip = 0.042f;
        private const float TravelSpeed = 0.5f;

        // 시각(초)마다의 발 각, 발가락 각, 바닥에서 뜬 발볼 위치. 모든 동작은 평평하게 서서 시작함.
        private delegate (float Foot, float Toe, Vector3 Ball) Motion(float seconds);

        // 각을 더한 뒤의 발 각과 꺾인 각.
        private sealed class Result
        {
            internal float[] Foot, Bend;
            internal ClipFootRoll Roll;
        }

        // 제자리에서 발볼이 위아래로 조금 흔들려도 버티는 발임.
        [TestCase(0f)]
        [TestCase(0.008f)]
        public void Given_HeelHeldUp_When_Solving_Then_ShoeIsStraightWhileHeld(float bobbing)
        {
            Result result = Solve(t => (45f * Raise(t, 1f, 0.3f, 1f), 0f,
                Vector3.up * (t < 1f ? 0f : bobbing * Mathf.Sin(6f * Mathf.PI * (t - 1f)))));

            foreach (int frame in FramesBetween(1.3f, 2.3f))
            {
                Assert.That(result.Bend[frame], Is.EqualTo(0f).Within(0.01f), $"f{frame} 꺾인 각");
                Assert.That(result.Foot[frame], Is.EqualTo(45f).Within(0.01f), $"f{frame} 뒤꿈치 각은 원본 그대로여야 함");
            }
        }

        [Test]
        public void Given_FootTravelingOnBall_When_Solving_Then_BallBendsUpToLimit()
        {
            Result result = Solve(t => (45f * Raise(t, 1f, 0.3f, 1f), 0f, Vector3.forward * (TravelSpeed * t)));

            foreach (int frame in FramesBetween(1.35f, 2.25f))
                Assert.That(result.Bend[frame], Is.InRange(ClipFootRollSolver.BendSoftStartDegrees, ClipFootRollSolver.BendLimitDegrees),
                    $"f{frame} 옮기는 발은 발볼에서 접혀야 하고 상한을 넘지 않아야 함");
        }

        // 뒤꿈치를 든 채 멈춘 시간과 그동안 발볼이 흐른 속도.
        [TestCase(0.30f, 0.05f, true)]
        [TestCase(0.15f, 0.00f, false)]
        [TestCase(1.00f, 0.15f, false)]
        public void Given_PauseOnBall_When_Solving_Then_OnlyRealHoldsStraighten(float pauseSeconds, float driftSpeed, bool isHold)
        {
            const float pauseStart = 1.6f;
            float Travel(float t) => TravelSpeed * (Mathf.Min(t, pauseStart) + Mathf.Max(t - pauseStart - pauseSeconds, 0f)) +
                driftSpeed * Mathf.Clamp(t - pauseStart, 0f, pauseSeconds);
            Result result = Solve(t => (45f * Raise(t, 1f, 0.3f, 1.5f), 0f, Vector3.forward * Travel(t)));

            float bend = result.Bend[FrameAt(pauseStart + pauseSeconds * 0.5f)];
            Assert.That(bend, isHold ? Is.EqualTo(0f).Within(0.01f) : Is.GreaterThan(ClipFootRollSolver.BendSoftStartDegrees));
        }

        // 움직이는 중이라도 발끝으로 오래 서면 곧게 세우고, 발을 떼며 스치듯 세운 것은 접은 채 둠.
        [TestCase(0.40f, true)]
        [TestCase(0.02f, false)]
        public void Given_FootTravelingOnTiptoe_When_Solving_Then_OnlySustainedTiptoeStraightens(float tiptoeSeconds, bool isStraight)
        {
            Result result = Solve(t => (58f * Raise(t, 1f, 0.3f, tiptoeSeconds), 0f, Vector3.forward * (TravelSpeed * t)));

            float bend = result.Bend[FrameAt(1.3f + tiptoeSeconds * 0.5f)];
            Assert.That(bend, isStraight ? Is.EqualTo(0f).Within(0.01f) : Is.GreaterThan(ClipFootRollSolver.BendSoftStartDegrees));
        }

        [Test]
        public void Given_HeelDipsBrieflyOnTiptoe_When_Solving_Then_ShoeStaysStraight()
        {
            // 발끝으로 옮기는 도중에 뒤꿈치가 58도에서 36도로 잠깐 낮아졌다 다시 오름.
            // 그때마다 신발이 납작해졌다 다시 서면 발목이 한 프레임에 튐.
            Result result = Solve(t => (58f * Raise(t, 1f, 0.3f, 1f) - 22f * Raise(t, 1.65f, 0.1f, 0.1f), 0f, Vector3.forward * (TravelSpeed * t)));

            foreach (int frame in FramesBetween(1.4f, 2.2f))
                Assert.That(result.Bend[frame], Is.EqualTo(0f).Within(0.01f), $"f{frame} 꺾인 각");
        }

        [TestCase(1f, 60f)]
        [TestCase(0.5f, 60f)]
        [TestCase(0.5f, 30f)]
        public void Given_HeelLoweredForLongBetweenTiptoes_When_Solving_Then_ShoeStaysBentMeanwhile(float loweredSeconds, float frameRate)
        {
            // 발끝으로 섰다가 38도로 낮춰 옮긴 뒤 다시 발끝으로 섬. 앞뒤가 발끝이어도 오래 낮춘 동안은 옮기는 발처럼 접혀 있어야 하고, 도중에 폈다 접지 않아야 함.
            Result result = Solve(t => (58f * Raise(t, 1f, 0.3f, 1.6f) - 20f * Raise(t, 1.5f, 0.05f, loweredSeconds), 0f,
                Vector3.forward * (TravelSpeed * t)), frameRate);

            int last = Mathf.RoundToInt((1.45f + loweredSeconds) * frameRate);
            for (int frame = Mathf.RoundToInt(1.65f * frameRate); frame <= last; frame++)
                Assert.That(result.Bend[frame], Is.GreaterThan(15f), $"f{frame} 꺾인 각");
        }

        [Test]
        public void Given_HeelDroppedQuickly_When_Solving_Then_ToesNeverCurlTowardFloor()
        {
            // 45도로 버티던 뒤꿈치를 0.05초 만에 내림. 신발을 펴는 값이 이미 평평해진 프레임까지 번지면 발가락이 바닥 쪽으로 굽어 발이 들림.
            Result result = Solve(t => (45f * Raise(t, 1f, 0.05f, 0.5f), 0f, Vector3.zero));

            Assert.That(result.Bend.Min(), Is.GreaterThan(-0.01f));
        }

        // 바닥에 한 번도 닿지 않은 발(0초)과, 바닥보다 공중에서 더 오래 평평하게 멈춘 발(1초)을 높이나 낮게 뜬 채 움직임.
        // 든 높이를 바닥으로 삼으면 공중에서 신발을 접거나 폄.
        [TestCase(0f, 0.4f)]
        [TestCase(1f, 0.4f)]
        [TestCase(0f, 0.06f)]
        [TestCase(1f, 0.06f)]
        public void Given_FootRestedInAir_When_Solving_Then_SourceAnglesRemain(float floorSeconds, float swingHeight)
        {
            Result result = Solve(t =>
            {
                float raise = Raise(t, 3.2f, 0.3f, 0.5f);
                return (40f * raise, 20f * raise, Vector3.up * (t < floorSeconds ? 0f : t < 3f ? 0.4f : swingHeight));
            });

            foreach (int frame in FramesBetween(3.5f, 4f))
            {
                Assert.That(result.Foot[frame], Is.EqualTo(40f).Within(0.01f), $"f{frame} 발 각");
                Assert.That(result.Bend[frame], Is.EqualTo(20f).Within(0.01f), $"f{frame} 꺾인 각");
            }
        }

        // 디딘 발만 60도로 낮추고, 공중에 뜬 발과 바닥에 눕힌 발은 그대로 둠.
        [TestCase(80f, 0f, 60f)]
        [TestCase(80f, 0.3f, 80f)]
        [TestCase(110f, 0f, 110f)]
        public void Given_HeelAboveLimit_When_Solving_Then_OnlyPlantedHeelIsLowered(float pitch, float ballLift, float expected)
        {
            Result result = Solve(t => (pitch * Raise(t, 1f, 0.5f, 1f), 0f, Vector3.up * (ballLift * Raise(t, 1f, 0.5f, 1f))));

            Assert.That(result.Foot[FrameAt(2f)], Is.EqualTo(expected).Within(0.01f));
        }

        [Test]
        public void Given_FootRestedLongerInAirThanOnFloor_When_Planted_Then_HeelIsStillLowered()
        {
            // 바닥에 0.6초 서고 공중에 2.4초 머문 뒤 다시 디뎌 뒤꿈치를 80도로 듦. 공중에 머문 높이에 밀려 디딘 높이를 놓치면 든 발로 보여 낮추지 못함.
            Result result = Solve(t => (80f * Raise(t, 3.1f, 0.3f, 0.5f), 0f, Vector3.up * (t > 0.6f && t < 3f ? 0.4f : 0f)));

            Assert.That(result.Foot[FrameAt(3.6f)], Is.EqualTo(ClipFootRollSolver.HeelPitchLimitDegrees).Within(0.01f));
        }

        [TestCase(2f, 1f, 0f)]
        [TestCase(40f, 20f, 0.3f)]
        [TestCase(10f, 25f, 0.3f)]
        public void Given_FlatOrAirborneFoot_When_Solving_Then_SourceAnglesRemain(float foot, float toe, float ballLift)
        {
            Result result = Solve(t =>
            {
                float raise = Raise(t, 1f, 0.5f, 1f);
                return (foot * raise, toe * raise, Vector3.up * (ballLift * raise));
            });

            Assert.That(result.Foot[FrameAt(2f)], Is.EqualTo(foot).Within(0.01f));
            Assert.That(result.Bend[FrameAt(2f)], Is.EqualTo(foot - toe).Within(0.01f));
        }

        [Test]
        public void Given_BallLiftedWhileToesPointDown_When_Solving_Then_ToesTiltTowardFloor()
        {
            // 발볼이 1.2cm 떠도 앞코가 바닥에 남도록 발가락 쪽을 더 숙임. 원본이 숙인 30도보다 더 숙이지는 않음.
            Result Lifted(float lift) => Solve(t =>
            {
                float raise = Raise(t, 1f, 0.5f, 1f);
                return (35f * raise, 30f * raise, new Vector3(0f, lift * raise, TravelSpeed * t));
            });
            int frame = FrameAt(2f);
            Result planted = Lifted(0f), lifted = Lifted(0.012f), high = Lifted(0.028f);

            Assert.That(lifted.Foot[frame] - lifted.Bend[frame], Is.GreaterThan(planted.Foot[frame] - planted.Bend[frame] + 3f));
            Assert.That(high.Foot[frame] - high.Bend[frame], Is.EqualTo(30f).Within(0.5f));
        }

        [Test]
        public void Given_PlantEndsAbruptly_When_Solving_Then_AddedAnglesFadeWithinRateLimit()
        {
            // 80도로 세운 발의 발볼이 한 프레임 만에 30cm 떠도, 더한 각은 정해진 빠르기로만 줄어야 함.
            ClipFootRoll roll = Solve(t => (80f * Raise(t, 1f, 1f, 1f), 10f * Raise(t, 1f, 1f, 1f), Vector3.up * (t > 2.5f ? 0.3f : 0f))).Roll;

            Assert.That(LargestStep(roll.FootDegrees), Is.GreaterThan(1f).And.LessThan(ClipFootRollSolver.FootDegreesPerSecond / DefaultFrameRate + 0.001f));
            Assert.That(LargestStep(roll.BendDegrees), Is.GreaterThan(1f).And.LessThan(ClipFootRollSolver.BendDegreesPerSecond / DefaultFrameRate + 0.001f));
        }

        [TestCase(30f, 1f)]
        [TestCase(120f, 1f)]
        [TestCase(60f, 0.5f)]
        public void Given_OtherFrameRateOrBodySize_When_Solving_Then_ShoeAnglesMatch(float frameRate, float sourceScale)
        {
            // 한 번은 옮기며 접고, 한 번은 멈춰 곧게 세우는 동작.
            Motion motion = t => (45f * Raise(t, 1f, 0.3f, 0.5f) + 70f * Raise(t, 2.6f, 0.4f, 0.6f), 0f, Vector3.forward * (TravelSpeed * Mathf.Min(t, 2.4f)));
            Result expected = Solve(motion), actual = Solve(motion, frameRate, sourceScale);

            for (float seconds = 0.5f; seconds < 4f; seconds += 0.1f)
            {
                int expectedFrame = FrameAt(seconds), actualFrame = Mathf.RoundToInt(seconds * frameRate);
                Assert.That(actual.Foot[actualFrame], Is.EqualTo(expected.Foot[expectedFrame]).Within(2f), $"{seconds:F1}초 발 각");
                Assert.That(actual.Bend[actualFrame], Is.EqualTo(expected.Bend[expectedFrame]).Within(3f), $"{seconds:F1}초 꺾인 각");
            }
        }

        [Test]
        public void Given_SourceLyingInWorld_When_Solving_Then_TravelIsMeasuredAlongSourceFloor()
        {
            // 원본의 위쪽 축이 월드 z를 향한 모델. 월드 y를 높이로 보고 빼면, 앞으로 옮기는 발이 멈춘 것으로 보여 곧게 펴짐.
            ClipFootRollInput input = BuildInput(t => (45f * Raise(t, 1f, 0.3f, 1f), 0f, Vector3.forward * (TravelSpeed * t)), DefaultFrameRate, 1f);
            input.SourceToes = input.SourceToes.Select(point => new Vector3(point.x, point.z, point.y)).ToArray();

            int frame = FrameAt(1.8f);
            float bend = input.FootPitch[frame] - input.ToePitch[frame] + ClipFootRollSolver.Solve(input).BendDegrees[frame];
            Assert.That(bend, Is.GreaterThan(ClipFootRollSolver.BendSoftStartDegrees), "옮기는 발은 발볼에서 접혀야 함");
        }

        [Test]
        public void Given_ShoeStraightensMidway_When_BuildingGripPath_Then_FollowsTipOnlyWhileStraight()
        {
            // 발가락 뼈는 장마다 1, 앞코 끝은 장마다 10씩 움직임. 앞뒤 프레임 중 하나라도 곧게 세웠으면 앞코 끝을 따라감.
            Vector3[] toes = Enumerable.Range(0, 5).Select(i => Vector3.right * i).ToArray();
            Vector3[] tips = Enumerable.Range(0, 5).Select(i => Vector3.right * (100f + 10f * i)).ToArray();

            Vector3[] path = ClipFootRollSolver.BuildGripPath(toes, tips, new[] { 0f, 0f, 0.5f, 0f, 0f });

            Assert.That(path.Select(point => point.x), Is.EqualTo(new[] { 0f, 1f, 11f, 21f, 22f }).Within(0.0001f));
        }

        [Test]
        public void Given_MismatchedOrEmptyInput_When_Solving_Then_Throws()
        {
            ClipFootRollInput input = BuildInput(t => (0f, 0f, Vector3.zero), DefaultFrameRate, 1f);
            input.ToePitch = new float[1];
            Assert.Throws<ArgumentException>(() => ClipFootRollSolver.Solve(input));
            Assert.Throws<ArgumentNullException>(() => ClipFootRollSolver.Solve(null));
            input = BuildInput(t => (0f, 0f, Vector3.zero), DefaultFrameRate, 1f);
            input.BallToTipMeters = 0f;
            Assert.Throws<ArgumentOutOfRangeException>(() => ClipFootRollSolver.Solve(input));
        }

        private static Result Solve(Motion motion, float frameRate = DefaultFrameRate, float sourceScale = 1f)
        {
            ClipFootRollInput input = BuildInput(motion, frameRate, sourceScale);
            ClipFootRoll roll = ClipFootRollSolver.Solve(input);
            return new Result
            {
                Foot = input.FootPitch.Zip(roll.FootDegrees, (pitch, added) => pitch + added).ToArray(),
                Bend = Enumerable.Range(0, input.FrameCount)
                    .Select(i => input.FootPitch[i] - input.ToePitch[i] + roll.BendDegrees[i]).ToArray(),
                Roll = roll,
            };
        }

        private static ClipFootRollInput BuildInput(Motion motion, float frameRate, float sourceScale)
        {
            var samples = Enumerable.Range(0, Mathf.RoundToInt(4.5f * frameRate) + 1).Select(i => motion(i / frameRate)).ToArray();
            return new ClipFootRollInput
            {
                FootPitch = samples.Select(sample => sample.Foot).ToArray(),
                ToePitch = samples.Select(sample => sample.Toe).ToArray(),
                SourceToes = samples.Select(sample => (sample.Ball + Vector3.up * StandingBallHeight) * sourceScale).ToArray(),
                SourceToeHeights = samples.Select(sample => (sample.Ball.y + StandingBallHeight) * sourceScale).ToArray(),
                SourceBodyScale = sourceScale, BodyScale = 1f, FrameRate = frameRate, BallToTipMeters = BallToTip,
            };
        }

        // start초부터 ramp초 동안 0에서 1로 오르고, hold초 머문 뒤 같은 시간 동안 내려옴.
        private static float Raise(float seconds, float start, float ramp, float hold) =>
            Mathf.Clamp01(Mathf.Min(seconds - start, start + 2f * ramp + hold - seconds) / ramp);

        private static int FrameAt(float seconds) => Mathf.RoundToInt(seconds * DefaultFrameRate);

        private static int[] FramesBetween(float from, float to) =>
            Enumerable.Range(FrameAt(from), FrameAt(to) - FrameAt(from) + 1).ToArray();

        private static float LargestStep(float[] values) =>
            Enumerable.Range(1, values.Length - 1).Max(i => Mathf.Abs(values[i] - values[i - 1]));
    }
}
