using System.Collections.Generic;
using System.Linq;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    /// <summary>
    /// T자세에서 벗어난 마디만 세우는 규칙을 가상의 골격으로 확인함.
    /// </summary>
    public class HumanoidTPoseTests
    {
        private GameObject _root;
        private Dictionary<string, Transform> _bones;

        // 사람 비율의 T자세 골격(m). 회전이 모두 0이라 위치 차이가 곧 본의 방향임.
        [SetUp]
        public void CreateTPoseRig()
        {
            _root = new GameObject("T자세 골격");
            _bones = new Dictionary<string, Transform>();
            Add("Hips", null, 0f, 1f);
            Add("Spine", "Hips", 0f, 0.1f);
            Add("Chest", "Spine", 0f, 0.15f);
            Add("Neck", "Chest", 0f, 0.25f);
            Add("Head", "Neck", 0f, 0.1f);
            foreach ((string side, float sign) in new[] { ("Left", -1f), ("Right", 1f) })
            {
                Add(side + "Shoulder", "Chest", sign * 0.05f, 0.2f);
                Add(side + "UpperArm", side + "Shoulder", sign * 0.1f, 0f);
                Add(side + "LowerArm", side + "UpperArm", sign * 0.28f, 0f);
                Add(side + "Hand", side + "LowerArm", sign * 0.25f, 0f);
                Add(side + " Middle Proximal", side + "Hand", sign * 0.09f, 0f);
                Add(side + " Thumb Proximal", side + "Hand", sign * 0.03f, 0f, 0.03f);
                Add(side + " Thumb Intermediate", side + " Thumb Proximal", sign * 0.03f, 0f, 0.03f);
                Add(side + "UpperLeg", "Hips", sign * 0.09f, -0.05f);
                Add(side + "LowerLeg", side + "UpperLeg", 0f, -0.42f);
                Add(side + "Foot", side + "LowerLeg", 0f, -0.4f);
            }
        }

        [TearDown]
        public void DestroyRig()
        {
            Object.DestroyImmediate(_root);
        }

        [Test]
        public void Given_TPose_When_Straightening_Then_ChangesNothing()
        {
            Assert.That(Straighten(), Is.Empty);
            Assert.That(_bones.Values.All(bone => bone.localRotation == Quaternion.identity), Is.True);
            Assert.That(_bones["Hips"].position, Is.EqualTo(Vector3.up), "바닥에 선 자세는 높이도 유지해야 함");
        }

        [TestCase(4f, false)]
        [TestCase(6f, true)]
        [TestCase(45f, true)]
        [TestCase(90f, true)]
        public void Given_LoweredArms_When_Straightening_Then_RaisesOnlyUpperArmsBeyondTolerance(float degrees, bool isBeyondTolerance)
        {
            _bones["LeftUpperArm"].localRotation = Quaternion.Euler(0f, 0f, degrees);
            _bones["RightUpperArm"].localRotation = Quaternion.Euler(0f, 0f, -degrees);

            List<string> straightened = Straighten();

            Assert.That(straightened, Is.EquivalentTo(isBeyondTolerance
                ? new[] { "LeftUpperArm", "RightUpperArm" }
                : new string[0]));
            float remaining = isBeyondTolerance ? 0f : degrees;
            Assert.That(AngleBetween("LeftUpperArm", "LeftHand", Vector3.left), Is.EqualTo(remaining).Within(0.1f));
            Assert.That(AngleBetween("RightUpperArm", "RightHand", Vector3.right), Is.EqualTo(remaining).Within(0.1f));
            Assert.That(_bones["LeftLowerArm"].localRotation == Quaternion.identity, Is.True, "맞는 마디는 유지해야 함");
        }

        [TestCase(0f, 180f, 0f)]
        [TestCase(0f, 90f, 0f)]
        [TestCase(-90f, 0f, 0f)]
        public void Given_TurnedOrLyingBody_When_Straightening_Then_TurnsWholeBodyToFront(float x, float y, float z)
        {
            _bones["Hips"].localRotation = Quaternion.Euler(x, y, z);

            Assert.That(Straighten(), Is.EqualTo(new[] { "Hips" }), "골반만 돌리면 나머지는 이미 T자세임");

            Assert.That(Quaternion.Angle(_bones["Hips"].rotation, Quaternion.identity), Is.LessThan(0.1f));
        }

        // 골반이 원점에 저장된 파일, 바닥에 누운 채 저장된 파일, 공중에 뜬 채 저장된 파일.
        [TestCase(0f, 0f)]
        [TestCase(0.15f, -90f)]
        [TestCase(3f, 0f)]
        public void Given_PoseNotStandingOnGround_When_Straightening_Then_PutsFeetOnGround(
            float hipsHeight, float tiltDegrees)
        {
            _bones["Hips"].localPosition = Vector3.up * hipsHeight;
            _bones["Hips"].localRotation = Quaternion.Euler(tiltDegrees, 0f, 0f);

            Straighten();

            Assert.That(_bones["LeftFoot"].position.y, Is.InRange(0.05f, 0.15f));
            Assert.That(_bones["RightFoot"].position.y, Is.InRange(0.05f, 0.15f));
        }

        [Test]
        public void Given_ThumbPointingDown_When_Straightening_Then_AimsItBetweenOutwardAndForward()
        {
            var thumbDirection = new Vector3(-1f, 0f, 1f);
            _bones["Left Thumb Proximal"].localRotation = Quaternion.FromToRotation(thumbDirection, Vector3.down);

            Assert.That(Straighten(), Is.EqualTo(new[] { "Left Thumb Proximal" }));

            Assert.That(AngleBetween("Left Thumb Proximal", "Left Thumb Intermediate", thumbDirection), Is.LessThan(0.1f));
        }

        [Test]
        public void Given_SpineSetForwardOfLegs_When_Straightening_Then_DoesNotTiltBody()
        {
            // 척추 첫 마디가 골반보다 앞에 놓인 리그. 다리에서 척추를 보면 18도 기울어 보이지만 몸은 곧게 서 있음.
            _bones["Spine"].localPosition = new Vector3(0f, 0.1f, 0.05f);
            _bones["Chest"].localPosition = new Vector3(0f, 0.15f, -0.05f);

            Assert.That(Straighten(), Is.Empty);
        }

        [Test]
        public void Given_RigWithoutOptionalBones_When_Straightening_Then_StillRaisesArms()
        {
            foreach (string role in new[] { "Chest", "Neck", "LeftShoulder", "RightShoulder", "Left Middle Proximal" })
                _bones.Remove(role);
            _bones["LeftUpperArm"].localRotation = Quaternion.Euler(0f, 0f, 45f);

            Assert.That(Straighten(), Is.EqualTo(new[] { "LeftUpperArm" }));
        }

        private List<string> Straighten()
        {
            return HumanoidTPose.Straighten(_root.transform, _bones
                .Select(entry => new HumanBone { humanName = entry.Key, boneName = entry.Value.name }).ToArray());
        }

        private void Add(string role, string parentRole, float x, float y, float z = 0f)
        {
            Transform bone = new GameObject("뼈 " + role).transform;
            bone.SetParent(parentRole == null ? _root.transform : _bones[parentRole], false);
            bone.localPosition = new Vector3(x, y, z);
            _bones.Add(role, bone);
        }

        private float AngleBetween(string from, string to, Vector3 direction)
        {
            return Vector3.Angle(_bones[to].position - _bones[from].position, direction);
        }
    }
}
