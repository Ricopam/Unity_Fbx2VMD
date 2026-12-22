using System.Linq;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class ClipFootContactLabelerTests
    {
        private const float FrameRate = 60f;

        private static Vector3[] Toes(int count, System.Func<int, float> forward) =>
            Enumerable.Range(0, count).Select(frame => Vector3.forward * forward(frame)).ToArray();

        private static float[] Heights(int count, float height) => Enumerable.Repeat(height, count).ToArray();

        [Test]
        public void Given_StillLowToe_When_Labeling_Then_AllFramesAreContact()
        {
            bool[] contact = ClipFootContactLabeler.Label(Toes(20, _ => 0f), Heights(20, 0f), FrameRate, 1f);

            Assert.That(contact, Is.All.True);
        }

        [Test]
        public void Given_FastToe_When_Labeling_Then_NoFrameIsContact()
        {
            // 프레임당 2cm = 1.2m/s.
            bool[] contact = ClipFootContactLabeler.Label(Toes(20, frame => frame * 0.02f), Heights(20, 0f), FrameRate, 1f);

            Assert.That(contact, Is.All.False);
        }

        [Test]
        public void Given_StillToeHeldInAir_When_Labeling_Then_NoFrameIsContact()
        {
            bool[] contact = ClipFootContactLabeler.Label(Toes(20, _ => 0f), Heights(20, 0.2f), FrameRate, 1f);

            Assert.That(contact, Is.All.False);
        }

        [Test]
        public void Given_OneFrameJumpWhilePlanted_When_Labeling_Then_ContactIsNotSplit()
        {
            // 10번 프레임에서만 2cm 튀었다 돌아오는 원본 — 한 프레임짜리 꺼짐으로 지지를 둘로 쪼개면 안 됨.
            bool[] contact = ClipFootContactLabeler.Label(
                Toes(20, frame => frame == 10 ? 0.02f : 0f), Heights(20, 0f), FrameRate, 1f);

            Assert.That(contact, Is.All.True);
        }

        private static float[] TwoHeights(int count, float first, float second) =>
            Enumerable.Range(0, count).Select(frame => frame < count / 2 ? first : second).ToArray();

        [Test]
        public void Given_StillToeHoversJustAboveLimitThenSettles_When_Labeling_Then_ContactStartsAtArrival()
        {
            // 뻗어 놓고 멈춘 발이 6cm에 떠 있다가 4cm로 내려오는 원본 — 접지가 늦게 시작되면 발이 뒤늦게 가라앉음.
            bool[] contact = ClipFootContactLabeler.Label(Toes(40, _ => 0f), TwoHeights(40, 0.06f, 0.04f), FrameRate, 1f);

            Assert.That(contact, Is.All.True);
        }

        [Test]
        public void Given_StillToeHeldHighThenPlanted_When_Labeling_Then_HighFramesStayOffContact()
        {
            bool[] contact = ClipFootContactLabeler.Label(Toes(40, _ => 0f), TwoHeights(40, 0.1f, 0f), FrameRate, 1f);

            Assert.That(contact.Take(18), Is.All.False);
            Assert.That(contact.Skip(20), Is.All.True);
        }

        [Test]
        public void Given_OneFrameJumpWhileHoveringBeforeContact_When_Labeling_Then_ArrivalIsNotCut()
        {
            // 도착해 떠 있는 동안 10번 프레임에서만 2cm 튀었다 돌아오는 원본 — 거기서 끊기면 그 자리에서 발이 가라앉음.
            bool[] contact = ClipFootContactLabeler.Label(
                Toes(40, frame => frame == 10 ? 0.02f : 0f), TwoHeights(40, 0.06f, 0.04f), FrameRate, 1f);

            Assert.That(contact, Is.All.True);
        }

        [Test]
        public void Given_PlantedToeRisesJustAboveLimit_When_Labeling_Then_ContactIsNotExtendedForward()
        {
            // 떼는 쪽까지 늘리면 든 발을 바닥에 붙잡았다가 놓는 순간 튐.
            bool[] contact = ClipFootContactLabeler.Label(Toes(40, _ => 0f), TwoHeights(40, 0.04f, 0.06f), FrameRate, 1f);

            Assert.That(contact.Take(20), Is.All.True);
            Assert.That(contact.Skip(22), Is.All.False);
        }

        // 프레임당 6mm = 0.36m/s. 접지 속도 상한(0.25)보다 빠르고 미끄럼 상한(0.5)보다 느림.
        private static float SlideBetween(int frame, int start, int end) => (Mathf.Clamp(frame, start, end) - start) * 0.006f;

        [Test]
        public void Given_PlantedToeSlidesSlowlyBetweenStillRuns_When_Labeling_Then_ContactIsNotSplit()
        {
            // 멈춤 → 10프레임 느린 미끄럼 → 멈춤. 미끄럼에서 접지가 끊기면 발이 잡혔다 미끄러지기를 반복함.
            bool[] contact = ClipFootContactLabeler.Label(
                Toes(60, frame => SlideBetween(frame, 20, 30)), Heights(60, 0.02f), FrameRate, 1f);

            Assert.That(contact, Is.All.True);
        }

        [Test]
        public void Given_ToeSlidesSlowlyBeforeFirstStillFrame_When_Labeling_Then_ContactCoversTheSlide()
        {
            bool[] contact = ClipFootContactLabeler.Label(
                Toes(60, frame => SlideBetween(frame, 0, 12)), Heights(60, 0.02f), FrameRate, 1f);

            Assert.That(contact, Is.All.True);
        }

        [Test]
        public void Given_PlantedToeDragsSlowlyForLong_When_Labeling_Then_ContactStopsAtDistanceLimit()
        {
            // 멈춘 뒤 40프레임 동안 240mm를 끄는 원본 — 통째로 고정하면 의도된 발 이동이 사라지므로 100mm까지만 이어 붙임.
            bool[] contact = ClipFootContactLabeler.Label(
                Toes(80, frame => SlideBetween(frame, 20, 60)), Heights(80, 0.02f), FrameRate, 1f);

            // 앞 접지에서 100mm(약 16프레임), 끌기가 끝나는 뒤 접지에서도 거꾸로 100mm가 붙으므로 가운데만 접지에서 빠짐.
            Assert.That(contact.Take(30), Is.All.True);
            Assert.That(contact.Skip(38).Take(5), Is.All.False);
            Assert.That(contact.Skip(50), Is.All.True);
        }

        [Test]
        public void Given_ToeSlidesSlowlyAboveContactHeight_When_Labeling_Then_SlideIsNotAttached()
        {
            // 멈춘 접지 뒤 6cm로 든 채 느리게 움직이는 발은 미끄럼이 아니라 든 발.
            float[] heights = Enumerable.Range(0, 60).Select(frame => frame < 20 ? 0.02f : 0.06f).ToArray();
            bool[] contact = ClipFootContactLabeler.Label(
                Toes(60, frame => SlideBetween(frame, 20, 40)), heights, FrameRate, 1f);

            Assert.That(contact.Take(18), Is.All.True);
            Assert.That(contact.Skip(23).Take(15), Is.All.False);
        }

        [Test]
        public void Given_ToeSlidesSlowlyWithoutEverStopping_When_Labeling_Then_NoFrameIsContact()
        {
            // 멈춘 적이 없는 끌기는 이어 붙일 접지가 없어 원본대로 둠(변경 전에도 통과하는 보호 테스트).
            bool[] contact = ClipFootContactLabeler.Label(
                Toes(60, frame => frame * 0.006f), Heights(60, 0.02f), FrameRate, 1f);

            Assert.That(contact, Is.All.False);
        }

        [Test]
        public void Given_PlantedToeLeavesFasterThanSlideLimit_When_Labeling_Then_ContactEndsAtRelease()
        {
            // 프레임당 10mm = 0.6m/s 는 미끄럼 상한을 넘는 실제 이동(변경 전에도 통과하는 보호 테스트).
            bool[] contact = ClipFootContactLabeler.Label(
                Toes(60, frame => Mathf.Max(frame - 30, 0) * 0.01f), Heights(60, 0.02f), FrameRate, 1f);

            Assert.That(contact.Take(28), Is.All.True);
            Assert.That(contact.Skip(33), Is.All.False);
        }

        [Test]
        public void Given_ToeHeightsWithBriefPenetration_When_ResolvingSourceFloor_Then_ReturnsRestingHeight()
        {
            // 발끝 본이 바닥 위 1.2cm에 놓이는 원본에서 한 프레임만 3cm 파고든 경우 — 그 프레임에 바닥이 끌려 내려가면 안 됨.
            float[] left = Enumerable.Range(0, 200).Select(frame => frame < 100 ? 0.012f : 0.3f).ToArray();
            float[] right = Enumerable.Range(0, 200).Select(frame => frame == 50 ? -0.03f : 0.012f).ToArray();

            float floor = ClipFootContactLabeler.ResolveSourceFloorHeight(left, right);

            Assert.That(floor, Is.EqualTo(0.012f).Within(0.0001f));
        }

        [Test]
        public void Given_SmallerBody_When_Labeling_Then_SpeedLimitScalesDown()
        {
            // 0.18m/s는 사람 크기에서는 접지, 절반 크기 캐릭터에서는 이동.
            Vector3[] toes = Toes(20, frame => frame * 0.003f);

            Assert.That(ClipFootContactLabeler.Label(toes, Heights(20, 0f), FrameRate, 1f), Is.All.True);
            Assert.That(ClipFootContactLabeler.Label(toes, Heights(20, 0f), FrameRate, 0.5f), Is.All.False);
        }
    }
}
