using System;
using System.Collections.Generic;
using System.Reflection;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    /// <summary>
    /// 엄지 보호 장치의 결과가 지금 재생된 자세만으로 정해지는지 가상의 골격으로 확인함.
    /// 지난 프레임이 섞이면 재생 중 엄지가 한 프레임 튀고, 화면을 멈추면 이전 모양으로 굳음.
    /// </summary>
    public class HumanoidThumbDeformationGuardTests
    {
        private const float AngleToleranceDegrees = 0.01f;
        private const float PositionToleranceMeters = 0.00001f;
        // 검지 쪽으로 모아 회전 제한(28도)을 크게 넘는 자세. 다음 자세에 섞이면 결과가 크게 어긋남.
        private const float FarOverLimitSwing = 60f;

        private ThumbRig _played;
        private ThumbRig _alone;

        [SetUp]
        public void CreateRigs() => CreateRigs(helperHoldsThumb: false);

        private void CreateRigs(bool helperHoldsThumb)
        {
            _played = new ThumbRig(helperHoldsThumb);
            _alone = new ThumbRig(helperHoldsThumb);
        }

        [TearDown]
        public void DestroyRigs()
        {
            _played.Dispose();
            _alone.Dispose();
        }

        // 나머지 테스트는 두 골격을 비교할 뿐이라, 보정 단계가 빠지면 여기서만 드러남.
        [TestCase("Left")]
        [TestCase("Right")]
        public void Given_PosesNeedingCorrection_When_Played_Then_EachStepCorrectsThem(string side)
        {
            _played.Play(swing: FarOverLimitSwing);
            Assert.That(TurnFromRest(side + "Thumb0M"), Is.EqualTo(36f).Within(0.1f), "제한(28도)을 넘은 만큼은 4분의 1만 남겨야 함");

            _played.Play(lift: 8f, bend: 30f);
            Assert.That(TurnFromRest(side + "Thumb0M"), Is.EqualTo(3.9f).Within(0.1f), "손등 쪽으로 들린 첫 마디를 손바닥 기준 범위로 되돌려야 함");
            Assert.That(TurnFromRest(side + "Thumb1"), Is.EqualTo(3f).Within(0.1f), "굽힘 30도의 90%를 펴야 함");
            Assert.That(TurnFromRest(side + "Thumb0"), Is.EqualTo(10.9f).Within(0.1f), "보조 본이 첫 마디를 따라 돌아야 함");
            Assert.That(_played.MovedFromRest(side + "Thumb0"), Is.EqualTo(0.0031f).Within(0.0001f), "보조 본이 첫 마디를 따라 옮겨져야 함");
        }

        [Test]
        public void Given_ThumbSlowlyLeavingCorrectedRange_When_Played_Then_EveryFrameDependsOnlyOnItsPose()
        {
            var differences = new List<string>();
            _played.Play(swing: FarOverLimitSwing);

            // 손바닥 기준 보정이 약 1도에서 0으로 줄어드는 구간을 프레임당 0.02도로 지남.
            for (float lift = 5f; lift > 3f; lift -= 0.02f)
            {
                _played.Play(lift: lift);
                _alone.PlayAlone(lift: lift);
                AddDifferences(differences, $"{lift:F2}도 든 프레임");
            }

            AssertNoDifference(differences, "지난 자세가 섞인 프레임");
        }

        // 제한 안의 자세는 오래된 자세가 섞이는지, 제한을 넘는 자세는 보정한 결과를 또 보정하는지 드러냄.
        [TestCase(8f, 0f)]
        [TestCase(0f, FarOverLimitSwing)]
        public void Given_PausedPose_When_GuardKeepsRunning_Then_ThumbStaysAsPlayed(float lift, float swing)
        {
            _played.Play(swing: FarOverLimitSwing);
            _played.Play(lift, swing, bend: 30f);
            _alone.PlayAlone(lift, swing, bend: 30f);

            var differences = new List<string>();
            for (int frame = 0; frame < 5; frame++)
            {
                AddDifferences(differences, $"멈춘 뒤 {frame}번째 프레임");
                _played.RunGuard();
            }

            AssertNoDifference(differences, "재생한 모양과 달라진 프레임");
        }

        // 이 골격에서는 장치가 옮긴 보조 본이 첫 마디까지 옮겨, 그 위치가 다음 실행의 계산에 섞이기 쉬움.
        [Test]
        public void Given_HelperHoldingThumb_When_GuardKeepsRunning_Then_ThumbStaysAsPlayed()
        {
            DestroyRigs();
            CreateRigs(helperHoldsThumb: true);

            Given_PausedPose_When_GuardKeepsRunning_Then_ThumbStaysAsPlayed(8f, 0f);
        }

        [Test]
        public void Given_PausedPose_When_SameRotationsAreWrittenBack_Then_ThumbStaysAsPlayed()
        {
            var differences = new List<string>();
            for (float swing = 30f; swing <= FarOverLimitSwing; swing++)
            {
                _played.Play(swing: swing);
                _alone.PlayAlone(swing: swing);

                _played.WriteBackSameRotations();
                _played.RunGuard();
                AddDifferences(differences, $"{swing}도 모은 프레임");
            }

            AssertNoDifference(differences, "저장 오차를 새 자세로 착각한 프레임");
        }

        [Test]
        public void Given_PlayerSkipsUnchangedBones_When_Played_Then_ResultMatchesFullyWrittenPose()
        {
            _played.Play(swing: FarOverLimitSwing);

            // 첫 마디는 그대로라 재생기가 둘째 마디만 다시 쓴 프레임.
            _played.WriteBend(30f);
            _played.RunGuard();

            _alone.PlayAlone(swing: FarOverLimitSwing, bend: 30f);
            var differences = new List<string>();
            AddDifferences(differences, "둘째 마디만 다시 쓴 프레임");
            AssertNoDifference(differences, "모든 본을 다시 쓴 결과와 다른 본");
        }

        // 이어서 재생한 엄지와 그 자세만 재생한 엄지가 다른 본을 적음.
        private void AddDifferences(List<string> differences, string frame)
        {
            foreach (string bone in _played.CorrectedBones)
            {
                float degrees = AngleBetween(_played[bone].localRotation, _alone[bone].localRotation);
                float meters = Vector3.Distance(_played[bone].localPosition, _alone[bone].localPosition);
                if (degrees > AngleToleranceDegrees || meters > PositionToleranceMeters)
                    differences.Add($"{degrees:000.00}도 {meters * 1000f:F2}mm {bone} {frame}");
            }
        }

        // 가장 크게 어긋난 곳부터 보이도록 큰 각도 순으로 정렬해 판정함.
        private static void AssertNoDifference(List<string> differences, string meaning)
        {
            differences.Sort((a, b) => string.CompareOrdinal(b, a));
            Assert.That(differences, Is.Empty, meaning);
        }

        private float TurnFromRest(string bone) => AngleBetween(_played[bone].localRotation, Quaternion.identity);

        // Quaternion.Angle은 약 0.16도까지 0을 돌려주므로 성분 차이로 잼.
        private static float AngleBetween(Quaternion a, Quaternion b)
        {
            var left = new Vector4(a.x, a.y, a.z, a.w);
            var right = new Vector4(b.x, b.y, b.z, b.w);
            float chord = Mathf.Min((left - right).magnitude, (left + right).magnitude);
            return 4f * Mathf.Asin(chord * 0.5f) * Mathf.Rad2Deg;
        }

        /// <summary>
        /// 양손 엄지와 스킨용 보조 본(Thumb0)이 있는 골격에 장치를 붙임. 두 손은 거울처럼 같은 자세로 움직임.
        /// </summary>
        private sealed class ThumbRig : IDisposable
        {
            // 손바닥(아래쪽)으로 25도 기울어 보정 없이 두는 범위(0.358~0.5) 안에 있는 방향.
            private static readonly Vector3 LeftThumbDirection = new Vector3(-0.6f, -0.42f, 0.68f).normalized;
            private static readonly MethodInfo LateUpdate = typeof(HumanoidThumbDeformationGuard)
                .GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic);

            internal readonly List<string> CorrectedBones = new List<string>();

            private readonly GameObject _root = new GameObject("엄지 시험 골격");
            private readonly Dictionary<string, Transform> _bones = new Dictionary<string, Transform>();
            private readonly Dictionary<string, string> _humanBones = new Dictionary<string, string>();
            private readonly Dictionary<Transform, Vector3> _restPositions = new Dictionary<Transform, Vector3>();
            private readonly HumanoidThumbDeformationGuard _guard;

            /// <param name="helperHoldsThumb">나란한 보조 본 말고도, 첫 마디의 부모인 보조 본이 하나 더 있는 골격.</param>
            internal ThumbRig(bool helperHoldsThumb)
            {
                AddBody();
                AddArm("Left", -1f, helperHoldsThumb);
                AddArm("Right", 1f, helperHoldsThumb);
                HumanoidAvatarBuilder.SetupHumanoid(_root, _humanBones);
                Assert.That(_root.GetComponent<Animator>().isHuman, Is.True, "시험 골격이 사람형으로 만들어져야 함");
                // 재생 중인 손처럼 돌려 둠. 손이 T자세면 월드 회전을 되쓸 때 생기는 저장 오차가 드러나지 않음.
                WriteBothHands("Hand", Quaternion.Euler(10f, -25f, 40f));
                _guard = _root.AddComponent<HumanoidThumbDeformationGuard>();
                Configure();
            }

            internal Transform this[string bone] => _bones[bone];

            internal float MovedFromRest(string bone) =>
                Vector3.Distance(_bones[bone].localPosition, _restPositions[_bones[bone]]);

            // Main 씬에 저장된 설정값.
            private void Configure()
            {
                _guard.Configure(
                    _root.GetComponent<Animator>(), 28f, 55f, 55f,
                    new Vector3(-10f, -30f, 0f), true, Vector3.zero, Vector3.zero, false, true,
                    true, true, 0.8f, 28f, 0.01f,
                    new Vector3(-6f, -18f, 10f), new Vector3(-6f, 18f, -10f),
                    new Vector3(-3f, -9f, 5f), new Vector3(-3f, 9f, -5f),
                    false, 0f, 45f,
                    true, 0.358f, 0.5f, 1f, 50f, 1f, 10f, 0.9f,
                    true, 1f, 6f, 0.0012f);
            }

            /// <summary>
            /// 재생기가 새 자세를 쓰고 장치가 한 번 도는 한 프레임.
            /// 첫 마디를 손등 쪽으로 들고(lift) 검지 쪽으로 모으며(swing), 둘째 마디를 굽힘(bend). 단위는 도.
            /// </summary>
            internal void Play(float lift = 0f, float swing = 0f, float bend = 0f)
            {
                WriteBothHands("Thumb0M", Quaternion.AngleAxis(-swing, Vector3.up) * Lift(lift));
                WriteBend(bend);
                RunGuard();
            }

            /// <summary>앞선 프레임 없이 이 자세만 재생한 결과.</summary>
            internal void PlayAlone(float lift = 0f, float swing = 0f, float bend = 0f)
            {
                WriteRestPose();
                _guard.RecaptureBaseline();
                Play(lift, swing, bend);
            }

            internal void WriteBend(float bend) => WriteBothHands("Thumb1", Lift(bend));

            // 자세를 잠시 바꿨다 되돌리는 기능처럼 본에서 읽은 월드 회전을 그대로 다시 씀.
            internal void WriteBackSameRotations()
            {
                foreach (string bone in CorrectedBones)
                    _bones[bone].rotation = _bones[bone].rotation;
            }

            internal void RunGuard() => LateUpdate.Invoke(_guard, null);

            public void Dispose() => UnityEngine.Object.DestroyImmediate(_root);

            // 엄지를 손바닥에서 손등 쪽으로 듦.
            private static Quaternion Lift(float degrees) =>
                Quaternion.AngleAxis(degrees, Vector3.Cross(Vector3.down, LeftThumbDirection));

            // 왼손 기준 회전을 쓰고, 오른손에는 좌우를 뒤집어 씀.
            private void WriteBothHands(string bone, Quaternion left)
            {
                _bones["Left" + bone].localRotation = left;
                _bones["Right" + bone].localRotation = new Quaternion(left.x, -left.y, -left.z, left.w);
            }

            private void WriteRestPose()
            {
                foreach (string bone in CorrectedBones)
                {
                    _bones[bone].localRotation = Quaternion.identity;
                    _bones[bone].localPosition = _restPositions[_bones[bone]];
                }
            }

            private void AddBody()
            {
                Add("Hips", null, new Vector3(0f, 1f, 0f));
                Add("Spine", "Hips", new Vector3(0f, 0.1f, 0f));
                Add("Chest", "Spine", new Vector3(0f, 0.15f, 0f));
                Add("Neck", "Chest", new Vector3(0f, 0.25f, 0f));
                Add("Head", "Neck", new Vector3(0f, 0.1f, 0f));
                foreach ((string side, float sign) in new[] { ("Left", -1f), ("Right", 1f) })
                {
                    Add(side + "UpperLeg", "Hips", new Vector3(sign * 0.09f, -0.05f, 0f));
                    Add(side + "LowerLeg", side + "UpperLeg", new Vector3(0f, -0.42f, 0f));
                    Add(side + "Foot", side + "LowerLeg", new Vector3(0f, -0.4f, 0f));
                }
            }

            private void AddArm(string side, float sign, bool helperHoldsThumb)
            {
                Vector3 thumb = Vector3.Scale(LeftThumbDirection, new Vector3(-sign, 1f, 1f));
                Vector3 thumbRoot = new Vector3(sign * 0.02f, -0.01f, 0.025f);
                Vector3 helperOffset = new Vector3(0f, 0.004f, 0f);
                Add(side + "UpperArm", "Chest", new Vector3(sign * 0.15f, 0.2f, 0f));
                Add(side + "LowerArm", side + "UpperArm", new Vector3(sign * 0.28f, 0f, 0f));
                Add(side + "Hand", side + "LowerArm", new Vector3(sign * 0.25f, 0f, 0f));
                Add(side + "IndexProximal", side + "Hand", new Vector3(sign * 0.09f, 0f, 0.03f));
                Add(side + "MiddleProximal", side + "Hand", new Vector3(sign * 0.095f, 0f, 0.01f));
                Add(side + "LittleProximal", side + "Hand", new Vector3(sign * 0.08f, 0f, -0.03f));
                // 사람형에 연결되지 않은 스킨용 보조 본. 장치가 엄지 첫 마디를 따라 회전과 위치를 옮김.
                Add(side + "Thumb0", side + "Hand", thumbRoot + helperOffset, null);
                if (helperHoldsThumb)
                {
                    CorrectedBones.Add(side + "Thumb0Holder");
                    Add(side + "Thumb0Holder", side + "Hand", thumbRoot + helperOffset, null);
                    Add(side + "Thumb0M", side + "Thumb0Holder", -helperOffset, side + "ThumbProximal");
                }
                else
                {
                    Add(side + "Thumb0M", side + "Hand", thumbRoot, side + "ThumbProximal");
                }
                Add(side + "Thumb1", side + "Thumb0M", thumb * 0.035f, side + "ThumbIntermediate");
                Add(side + "Thumb2", side + "Thumb1", thumb * 0.025f, side + "ThumbDistal");
                CorrectedBones.AddRange(new[] { side + "Thumb0", side + "Thumb0M", side + "Thumb1", side + "Thumb2" });
            }

            private void Add(string name, string parent, Vector3 localPosition) => Add(name, parent, localPosition, name);

            private void Add(string name, string parent, Vector3 localPosition, string humanBone)
            {
                Transform bone = new GameObject(name).transform;
                bone.SetParent(parent == null ? _root.transform : _bones[parent], false);
                bone.localPosition = localPosition;
                _bones[name] = bone;
                _restPositions[bone] = localPosition;
                if (humanBone != null)
                    _humanBones[humanBone] = name;
            }
        }
    }
}
