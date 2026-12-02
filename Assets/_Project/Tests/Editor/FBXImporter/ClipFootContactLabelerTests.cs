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
