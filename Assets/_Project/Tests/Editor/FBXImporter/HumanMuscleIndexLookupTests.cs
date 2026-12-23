using FbxMotion.FBXImporter;
using NUnit.Framework;
using System;
using System.Reflection;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanMuscleIndexLookupTests
    {
        [TestCase("Left Thumb 1 Stretched", "LeftHand.Thumb.1 Stretched")]
        [TestCase("RightHand.Little.3 Stretched", "Right Little 3 Stretched")]
        [TestCase("Right Forearm Stretch", "Right Forearm Stretch")]
        [TestCase("right_shoulder_front-back", "Right Shoulder Front-Back")]
        public void Given_NameVariants_When_FindingMuscle_Then_ReturnsSameIndex(string first, string second)
        {
            int index = Find(first);

            Assert.That(index, Is.InRange(0, HumanTrait.MuscleCount - 1));
            Assert.That(Find(second), Is.EqualTo(index));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("없는 근육")]
        public void Given_UnknownName_When_FindingMuscle_Then_ReturnsMinusOne(string muscleName)
        {
            Assert.That(Find(muscleName), Is.EqualTo(-1));
        }

        private static int Find(string muscleName)
        {
            Type lookupType = typeof(FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.HumanMuscleIndexLookup",
                throwOnError: true);
            MethodInfo method = lookupType.GetMethod("Find", BindingFlags.Static | BindingFlags.NonPublic);
            return (int)method.Invoke(null, new object[] { muscleName });
        }
    }
}
