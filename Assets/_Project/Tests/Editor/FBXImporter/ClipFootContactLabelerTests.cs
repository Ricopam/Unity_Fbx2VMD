using System.Linq;
using Fbx2Vmd.FBXImporter;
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
