using System.Collections.Generic;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidSourceClipCleanupTests
    {
        private const string ClipAssetPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";
        // 정리할 곳이 하나도 없는 짧은 모션.
        private const string CleanClipAssetPath = "Assets/Resources/Import_FBX/Snake Hip Hop Dance.fbx";
        private const string CharacterAssetPath = "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
        private const float Step = 0.006f;

        // 일정 속도로 앞으로 가는 궤적.
        private static List<Vector3> Walk(int count)
        {
            var list = new List<Vector3>(count);
            for (int i = 0; i < count; i++) list.Add(new Vector3(0f, 1f, i * Step));
            return list;
        }

        [Test]
        public void Given_SingleFrameSpike_When_Detecting_Then_RepairsAroundIt()
        {
            List<Vector3> path = Walk(200);
            path[100] += new Vector3(0f, 0.04f, 0.03f);
            CollectionAssert.AreEqual(new[] { new Vector2Int(98, 102) },
                HumanoidClipSpikeDetector.FindRepairWindows(path));
        }

        [Test]
        public void Given_FrozenFrameThenCatchUp_When_Detecting_Then_RepairsTheHitch()
        {
            // 두 프레임이 멈췄다가 세 걸음을 한 번에 따라잡는 중복 프레임 끊김.
            List<Vector3> path = Walk(200);
            path[120] = path[121] = path[119];
            CollectionAssert.AreEqual(new[] { new Vector2Int(120, 123) },
                HumanoidClipSpikeDetector.FindRepairWindows(path));
        }

        [Test]
        public void Given_FastSmoothMotionOrStillness_When_Detecting_Then_KeepsSource()
        {
            var fast = new List<Vector3>();
            for (int i = 0; i < 300; i++) fast.Add(new Vector3(Mathf.Sin(i * 0.2f) * 0.3f, 1f + Mathf.Cos(i * 0.15f) * 0.1f, i * 0.02f));
            Assert.That(HumanoidClipSpikeDetector.FindRepairWindows(fast), Is.Empty, "빠르지만 매끄러운 실제 동작은 지우면 안 됨");
            var still = new List<Vector3>();
            for (int i = 0; i < 100; i++) still.Add(Vector3.up);
            Assert.That(HumanoidClipSpikeDetector.FindRepairWindows(still), Is.Empty, "정지 구간은 멈춤으로 보지 않음");
            Assert.That(HumanoidClipSpikeDetector.FindRepairWindows(new List<Vector3> { Vector3.zero, Vector3.one }), Is.Empty);
        }

        [Test]
        public void Given_GlitchedCaptureClip_When_Resolving_Then_RepairsCopyOnlyAndReuses()
        {
            AnimationClip source = LoadClip();
            var cleanup = new HumanoidSourceClipCleanup();
            try
            {
                EditorCurveBinding rootY = FindBinding(source, "RootT.y");
                float originalSpike = AnimationUtility.GetEditorCurve(source, rootY).Evaluate(2405f / source.frameRate);
                AnimationClip cleaned = cleanup.Resolve(source);
                Assert.That(cleaned, Is.Not.SameAs(source));
                Assert.That(cleaned.name, Is.EqualTo(source.name));
                Assert.That(cleaned.length, Is.EqualTo(source.length).Within(0.0001f));
                // 원본 f2405 골반 튐(약 34mm)이 2403·2407 사이 직선 위로 옮겨져야 함.
                AnimationCurve repaired = AnimationUtility.GetEditorCurve(cleaned, rootY);
                float a = repaired.Evaluate(2403f / source.frameRate), b = repaired.Evaluate(2407f / source.frameRate);
                Assert.That(repaired.Evaluate(2405f / source.frameRate), Is.EqualTo((a + b) * 0.5f).Within(0.0001f));
                Assert.That(AnimationUtility.GetEditorCurve(source, rootY).Evaluate(2405f / source.frameRate),
                    Is.EqualTo(originalSpike), "원본 에셋 곡선은 바뀌지 않아야 함");
                Assert.That(cleanup.RepairedWindowCount, Is.EqualTo(5));
                // f2442 오른손 팔뚝 비틀림 뒤집힘(근육 0.99/프레임)이 앞뒤 프레임에 나뉘어야 함.
                Assert.That(cleanup.RetimedTransitionCount, Is.GreaterThanOrEqualTo(1));
                EditorCurveBinding handInOut = FindBinding(source, "Right Hand In-Out");
                AnimationCurve before = AnimationUtility.GetEditorCurve(source, handInOut), after = AnimationUtility.GetEditorCurve(cleaned, handInOut);
                Assert.That(MaximumStep(after, 2436, 2452, source.frameRate), Is.LessThan(MaximumStep(before, 2436, 2452, source.frameRate) * 0.5f));
                Assert.That(cleanup.Resolve(source), Is.SameAs(cleaned), "같은 원본은 사본을 재사용함");
            }
            finally
            {
                cleanup.Release();
            }
        }

        [Test]
        public void Given_DuplicateFrameThenCatchUp_When_FindingFrozenFrames_Then_ReturnsOnlyThatFrame()
        {
            // 평소 변화 0.3, 빠르게 움직이던(0.4) 중 f50에서 앞 프레임과 같아 0, f51이 두 배로 따라잡음 → f50만. 감속해 멈추는 경우(f80)는 아님.
            var steps = new List<float>();
            for (int i = 0; i < 120; i++) steps.Add(i < 70 ? 0.3f : 0.05f);
            steps[49] = 0.4f;
            steps[50] = 0f;
            steps[51] = 0.8f;
            steps[80] = 0f;
            Assert.That(HumanoidFrozenFrameDetector.FindFrozenFrames(steps), Is.EqualTo(new[] { 50 }));
            Assert.That(HumanoidFrozenFrameDetector.FindFrozenFrames(new List<float> { 0f, 1f }), Is.Empty);
            // 거의 정지한 클립의 측정 잡음(앞 1e-4, 멈춤 1e-6, 뒤 2e-4)은 멈춤으로 보지 않음.
            var still = new List<float>();
            for (int i = 0; i < 120; i++) still.Add(1e-5f);
            still[49] = 1e-4f; still[50] = 1e-6f; still[51] = 2e-4f;
            Assert.That(HumanoidFrozenFrameDetector.FindFrozenFrames(still), Is.Empty);
        }

        [Test]
        public void Given_LegFrozenFrame_When_Resolving_Then_FillsItBetweenNeighbors()
        {
            // satisfaction_2 f10990: 다리 곡선이 앞 프레임과 같았다가 f10991에 따라잡음(골반은 거의 안 움직여 몸 위치 감지에 안 걸림).
            AnimationClip source = LoadClip();
            var cleanup = new HumanoidSourceClipCleanup();
            try
            {
                AnimationClip cleaned = cleanup.Resolve(source);
                Assert.That(cleanup.FrozenFrameCount, Is.GreaterThanOrEqualTo(1));
                EditorCurveBinding knee = FindBinding(source, "Left Lower Leg Stretch");
                AnimationCurve after = AnimationUtility.GetEditorCurve(cleaned, knee);
                float a = after.Evaluate(10989f / source.frameRate), b = after.Evaluate(10991f / source.frameRate);
                Assert.That(after.Evaluate(10990f / source.frameRate), Is.EqualTo((a + b) * 0.5f).Within(0.0001f));
            }
            finally
            {
                cleanup.Release();
            }
        }

        // 발 IK는 다리 근육이 아니라 발 목표 곡선으로 발을 놓으므로, 목표가 멈춘 채 남으면 발이 멈췄다가 한 번에 따라잡음.
        [Test]
        public void Given_LegFrozenFrame_When_Resolving_Then_FillsFootGoalOfThatLegToo()
        {
            const int frozenFrame = 10990;
            AnimationClip source = LoadClip();
            var cleanup = new HumanoidSourceClipCleanup();
            try
            {
                AnimationClip cleaned = cleanup.Resolve(source);
                float frozenStep = Vector3.Distance(FootGoalAt(source, "Left", frozenFrame), FootGoalAt(source, "Left", frozenFrame - 1));
                float catchUpStep = Vector3.Distance(FootGoalAt(source, "Left", frozenFrame + 1), FootGoalAt(source, "Left", frozenFrame));
                Assert.That(frozenStep, Is.LessThan(catchUpStep * 0.1f), "시험 입력의 왼발 목표가 멈췄다가 따라잡아야 함");
                foreach (string channel in new[] { "T.x", "T.y", "T.z", "Q.x", "Q.y", "Q.z", "Q.w" })
                {
                    AnimationCurve after = AnimationUtility.GetEditorCurve(cleaned, FindBinding(source, "LeftFoot" + channel));
                    float a = after.Evaluate((frozenFrame - 1) / source.frameRate), b = after.Evaluate((frozenFrame + 1) / source.frameRate);
                    Assert.That(after.Evaluate(frozenFrame / source.frameRate), Is.EqualTo((a + b) * 0.5f).Within(0.0001f), $"LeftFoot{channel}: 앞뒤 프레임의 가운데로 채워야 함");
                }
                Assert.That(FootGoalAt(cleaned, "Right", frozenFrame), Is.EqualTo(FootGoalAt(source, "Right", frozenFrame)), "멈추지 않은 오른발은 그대로 두어야 함");
            }
            finally
            {
                cleanup.Release();
            }
        }

        private static Vector3 FootGoalAt(AnimationClip clip, string side, int frame)
        {
            float Read(string axis) => AnimationUtility.GetEditorCurve(clip, FindBinding(clip, side + "FootT." + axis)).Evaluate(frame / clip.frameRate);
            return new Vector3(Read("x"), Read("y"), Read("z"));
        }

        [Test]
        public void Given_ElbowFlipWithUpperArmTwist_When_Resolving_Then_SpreadsUpperArmTwistToo()
        {
            // juvenile f5338에서 위팔 비틀림(약 1.93)·팔꿈치 굽힘·팔뚝 비틀림이 한 프레임에 함께 튀었음.
            // 위팔을 남기면 팔꿈치·손목과 어긋나 손이 더 빨리 돌았음(손 월드 107→170도/프레임).
            // 그 모션은 기준 자세를 고친 뒤 튀지 않으므로, 정상 모션의 사본에 같은 튐을 넣어 확인함.
            const int flipFrame = 5000;
            AnimationClip source = Object.Instantiate(LoadClip());
            var cleanup = new HumanoidSourceClipCleanup();
            try
            {
                foreach (string property in new[] { "Right Arm Twist In-Out", "Right Forearm Stretch", "Right Forearm Twist In-Out" })
                    AddJump(source, property, flipFrame, 1.9f);
                AnimationClip cleaned = cleanup.Resolve(source);
                EditorCurveBinding armTwist = FindBinding(source, "Right Arm Twist In-Out");
                float before = MaximumStep(AnimationUtility.GetEditorCurve(source, armTwist), flipFrame - 10, flipFrame + 10, source.frameRate);
                float after = MaximumStep(AnimationUtility.GetEditorCurve(cleaned, armTwist), flipFrame - 10, flipFrame + 10, source.frameRate);
                Assert.That(before, Is.GreaterThan(1.5f));
                Assert.That(after, Is.LessThan(before * 0.5f));
            }
            finally
            {
                cleanup.Release();
                Object.DestroyImmediate(source);
            }
        }

        [Test]
        public void Given_ClipWithNothingToRepair_When_Resolving_Then_ReturnsSource()
        {
            AnimationClip source = LoadClip(CleanClipAssetPath);
            var cleanup = new HumanoidSourceClipCleanup();
            try { Assert.That(cleanup.Resolve(source), Is.SameAs(source), "고칠 곳이 없으면 사본을 만들지 않아야 함"); }
            finally { cleanup.Release(); }
        }

        // 회귀: 팔뚝 비틀림이 180도를 넘는 프레임에서만 아래팔이 반대로 뒤집혔다 돌아왔음(2026-12-24 모션 3개의 8곳).
        [Test]
        public void Given_ForearmTwistPastHalfTurn_When_PlayingResolvedClip_Then_ForearmDoesNotFlip()
        {
            const int peakFrame = 230, firstFrame = peakFrame - 45, lastFrame = peakFrame + 45;
            var character = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterAssetPath);
            if (character == null) Assert.Ignore($"테스트 캐릭터 FBX가 없음: {CharacterAssetPath}");
            AnimationClip source = Object.Instantiate(LoadClip(CleanClipAssetPath));
            GameObject model = Object.Instantiate(character);
            var cleanup = new HumanoidSourceClipCleanup();
            try
            {
                // 실제 모션처럼 거의 편 팔에서 팔뚝 비틀림은 205도까지 커지고 위팔은 반대로 25도 돌았다가 돌아오게 함.
                // 오른팔은 음수 한계도 확인하려고 부호를 뒤집음.
                foreach ((string side, float sign) in new[] { ("Left", 1f), ("Right", -1f) })
                {
                    BlendTo(source, side + " Forearm Stretch", peakFrame, 0.95f, 20);
                    BlendTo(source, side + " Forearm Twist In-Out", peakFrame, sign * 205f / 90f, 0);
                    BlendTo(source, side + " Arm Twist In-Out", peakFrame, sign * -25f / 90f, 0);
                }
                Animator animator = model.GetComponentInChildren<Animator>(true);
                Dictionary<HumanBodyBones, List<Pose>> before = PlayArms(animator, source, firstFrame, lastFrame);
                Dictionary<HumanBodyBones, List<Pose>> after = PlayArms(animator, cleanup.Resolve(source), firstFrame, lastFrame);

                Assert.That(cleanup.RepairedWindowCount + cleanup.RetimedTransitionCount + cleanup.FrozenFrameCount, Is.EqualTo(0), "다른 정리 없이 비틀림만으로 사본을 만들어야 함");
                foreach (HumanBodyBones forearm in new[] { HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm })
                {
                    Assert.That(MaximumTurn(before[forearm]), Is.GreaterThan(150f), $"{forearm}: 원본을 그대로 재생하면 뒤집히는 입력이어야 함");
                    Assert.That(MaximumTurn(after[forearm]), Is.LessThan(30f), $"{forearm}: 비틀림이 180도를 넘어도 이어서 돌아야 함");
                }
                foreach (HumanBodyBones hand in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
                    for (int i = 0; i < after[hand].Count; i++)
                    {
                        Assert.That(Vector3.Distance(after[hand][i].position, before[hand][i].position), Is.LessThan(0.015f), $"{hand} f{firstFrame + i}: 손 위치가 유지되어야 함");
                        Assert.That(Quaternion.Angle(after[hand][i].rotation, before[hand][i].rotation), Is.LessThan(5f), $"{hand} f{firstFrame + i}: 손 방향이 유지되어야 함");
                    }
            }
            finally
            {
                cleanup.Release();
                Object.DestroyImmediate(model);
                Object.DestroyImmediate(source);
            }
        }

        // 넘친 만큼을 먼저 옮기면 팔뚝 곡선이 덜 뛰어 급전환으로 잡히지 않으므로, 급전환을 나눈 뒤에 옮겨야 함.
        [Test]
        public void Given_TwistJumpPastLimit_When_Resolving_Then_SpreadsJumpBeforeMovingExcess()
        {
            const int jumpFrame = 230;
            const float jump = 55f / 90f;
            AnimationClip source = Object.Instantiate(LoadClip(CleanClipAssetPath));
            var cleanup = new HumanoidSourceClipCleanup();
            try
            {
                // 150도까지 비튼 팔뚝이 한 프레임에 205도로 뛰게 함.
                BlendTo(source, "Left Forearm Twist In-Out", jumpFrame, 150f / 90f, 10);
                AddJump(source, "Left Forearm Twist In-Out", jumpFrame, jump);
                Assert.That(MaximumTwistStep(source, jumpFrame - 10, jumpFrame + 10), Is.GreaterThan(jump * 0.9f), "시험 입력이 한 프레임에 뛰어야 함");
                Assert.That(MaximumTwistStep(cleanup.Resolve(source), jumpFrame - 10, jumpFrame + 10), Is.LessThan(jump * 0.5f), "옮긴 뒤에도 뛴 비틀림이 여러 프레임에 나뉘어야 함");
            }
            finally
            {
                cleanup.Release();
                Object.DestroyImmediate(source);
            }
        }

        [TestCase(1f)]
        [TestCase(-1f)]
        public void Given_ForearmTwistPastLimit_When_MovingExcess_Then_KeepsSumAndOtherFrames(float sign)
        {
            const int frames = 121;
            const float frameRate = 60f, limit = 170f / 90f, halfTurn = 2f;
            // 실제 모션처럼 한 프레임에 약 20도까지 빠르게 커졌다 돌아오는 비틀림임.
            AnimationCurve forearm = SampledCurve(frames, frameRate, f => sign * (1.2f + 1.1f * Mathf.Sin(f * Mathf.PI / 15f)));
            AnimationCurve arm = SampledCurve(frames, frameRate, f => sign * (0.3f - 0.6f * Mathf.Sin(f * Mathf.PI / 15f)));
            // 앞 단계가 고친 구간의 경계 키처럼 앞뒤 기울기가 다른 키도 넣음.
            Keyframe unevenKey = forearm[5];
            unevenKey.outTangent *= 0.5f;
            forearm.MoveKey(5, unevenKey);
            var sourceForearm = new AnimationCurve(forearm.keys);
            var sourceArm = new AnimationCurve(arm.keys);

            Assert.That(HumanoidSourceClipCleanup.MoveExcessTwist(forearm, arm, frameRate), Is.True);

            int exceeded = 0;
            for (int f = 0; f < frames; f++)
            {
                bool isPastLimit = Mathf.Abs(sourceForearm[f].value) > limit;
                if (isPastLimit) exceeded++;
                Assert.That(forearm[f].value, Is.EqualTo(isPastLimit ? sign * limit : sourceForearm[f].value).Within(0.00001f), $"f{f}: 한계를 넘은 프레임만 한계 값이 되어야 함");
                bool staysPastLimit = isPastLimit && f > 0 && Mathf.Abs(sourceForearm[f - 1].value) > limit;
                if (staysPastLimit)
                    Assert.That(forearm.Evaluate((f - 0.5f) / frameRate), Is.EqualTo(sign * limit).Within(0.0001f), $"f{f - 0.5f}: 한계를 넘은 동안은 프레임 사이에서도 한계에 머물러야 함");
            }
            Assert.That(exceeded, Is.GreaterThan(10), "시험 입력이 한계를 넘어야 함");
            // 앱은 프레임 사이 시각에서도 자세를 구하므로 0.1프레임 간격으로 확인함.
            for (float f = 0f; f < frames - 1; f += 0.1f)
            {
                float time = f / frameRate, twist = forearm.Evaluate(time);
                Assert.That(Mathf.Abs(twist), Is.LessThan(halfTurn), $"f{f:F1}: 180도에 닿지 않아야 함");
                Assert.That(twist + arm.Evaluate(time), Is.EqualTo(sourceForearm.Evaluate(time) + sourceArm.Evaluate(time)).Within(0.0001f), $"f{f:F1}: 두 비틀림의 합이 유지되어야 함");
            }
        }

        // 한계 안에서만 비틀리거나, 넘친 프레임 하나라도 짝이 되는 위팔 키가 없으면(두 프레임마다 키가 있음) 두 곡선 모두 그대로 둠.
        [TestCase(1.88f, true)]
        [TestCase(2.3f, false)]
        public void Given_NothingToMove_When_MovingExcess_Then_LeavesCurvesUntouched(float peakTwist, bool hasEveryArmKey)
        {
            AnimationCurve forearm = SampledCurve(121, 60f, f => peakTwist * Mathf.Sin(f * Mathf.PI / 60f));
            AnimationCurve arm = SampledCurve(121, 60f, f => 0.001f * f);
            if (!hasEveryArmKey) arm = new AnimationCurve(System.Array.FindAll(arm.keys, key => Mathf.RoundToInt(key.time * 60f) % 2 == 0));
            Keyframe[] forearmKeys = forearm.keys, armKeys = arm.keys;
            Assert.That(HumanoidSourceClipCleanup.MoveExcessTwist(forearm, arm, 60f), Is.False);
            Assert.That(forearm.keys, Is.EqualTo(forearmKeys));
            Assert.That(arm.keys, Is.EqualTo(armKeys));
        }

        private static AnimationCurve SampledCurve(int frames, float frameRate, System.Func<int, float> valueAt)
        {
            var curve = new AnimationCurve();
            for (int f = 0; f < frames; f++) curve.AddKey(f / frameRate, valueAt(f));
            return curve;
        }

        // 중심에서 목표값이 되고, 유지 프레임을 지나 20프레임에 걸쳐 원래 값으로 부드럽게 돌아가게 함.
        private static void BlendTo(AnimationClip clip, string property, int center, float target, int holdFrames)
        {
            const float rampFrames = 20f;
            EditorCurveBinding binding = FindBinding(clip, property);
            Keyframe[] keys = AnimationUtility.GetEditorCurve(clip, binding).keys;
            for (int i = 0; i < keys.Length; i++)
            {
                float distance = Mathf.Abs(keys[i].time * clip.frameRate - center) - holdFrames;
                keys[i].value = Mathf.Lerp(target, keys[i].value, Mathf.SmoothStep(0f, 1f, distance / rampFrames));
            }
            AnimationUtility.SetEditorCurve(clip, binding, new AnimationCurve(keys));
        }

        // 실제 재생기로 구간을 재생하며 양쪽 아래팔·손의 월드 위치와 회전을 기록함.
        private static Dictionary<HumanBodyBones, List<Pose>> PlayArms(Animator animator, AnimationClip clip, int first, int last)
        {
            var poses = new Dictionary<HumanBodyBones, List<Pose>>
            {
                { HumanBodyBones.LeftLowerArm, new List<Pose>() }, { HumanBodyBones.LeftHand, new List<Pose>() },
                { HumanBodyBones.RightLowerArm, new List<Pose>() }, { HumanBodyBones.RightHand, new List<Pose>() }
            };
            using (var player = new NativeHumanoidAnimationPlayer())
            {
                player.Initialize(animator, clip);
                for (int f = first; f <= last; f++)
                {
                    player.EvaluateAt(f / clip.frameRate);
                    foreach (KeyValuePair<HumanBodyBones, List<Pose>> pair in poses)
                    {
                        Transform bone = animator.GetBoneTransform(pair.Key);
                        pair.Value.Add(new Pose(bone.position, bone.rotation));
                    }
                }
            }
            return poses;
        }

        // 왼팔 두 비틀림의 합이 한 프레임에 가장 크게 바뀐 양.
        private static float MaximumTwistStep(AnimationClip clip, int first, int last)
        {
            AnimationCurve forearm = AnimationUtility.GetEditorCurve(clip, FindBinding(clip, "Left Forearm Twist In-Out"));
            AnimationCurve arm = AnimationUtility.GetEditorCurve(clip, FindBinding(clip, "Left Arm Twist In-Out"));
            float SumAt(int frame) => forearm.Evaluate(frame / clip.frameRate) + arm.Evaluate(frame / clip.frameRate);
            float step = 0f;
            for (int f = first + 1; f <= last; f++) step = Mathf.Max(step, Mathf.Abs(SumAt(f) - SumAt(f - 1)));
            return step;
        }

        private static float MaximumTurn(List<Pose> poses)
        {
            float turn = 0f;
            for (int i = 1; i < poses.Count; i++) turn = Mathf.Max(turn, Quaternion.Angle(poses[i - 1].rotation, poses[i].rotation));
            return turn;
        }

        // 지정한 프레임부터 곡선을 통째로 옮겨 한 프레임에 튀게 만듦.
        private static void AddJump(AnimationClip clip, string property, int frame, float size)
        {
            EditorCurveBinding binding = FindBinding(clip, property);
            Keyframe[] keys = AnimationUtility.GetEditorCurve(clip, binding).keys;
            for (int i = 0; i < keys.Length; i++)
                if (keys[i].time > (frame - 0.5f) / clip.frameRate) keys[i].value += size;
            AnimationUtility.SetEditorCurve(clip, binding, new AnimationCurve(keys));
        }

        private static AnimationClip LoadClip(string assetPath = ClipAssetPath)
        {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(assetPath))
                if (asset is AnimationClip clip && !clip.name.StartsWith("__") && clip.humanMotion) return clip;
            Assert.Ignore($"테스트 모션 FBX가 없음: {assetPath}");
            return null;
        }

        private static float MaximumStep(AnimationCurve curve, int first, int last, float frameRate)
        {
            float step = 0f;
            for (int f = first + 1; f <= last; f++)
                step = Mathf.Max(step, Mathf.Abs(curve.Evaluate(f / frameRate) - curve.Evaluate((f - 1) / frameRate)));
            return step;
        }

        [Test]
        public void Given_OutlierTransition_When_FindingRetimeWindows_Then_SpreadsAroundItOnly()
        {
            // 평소 변화 0.02인 곡선 묶음에서 한 프레임 0.9 급전환만 앞뒤 6프레임으로 넓힘.
            var steps = new List<float>();
            for (int i = 0; i < 3000; i++) steps.Add(0.02f + 0.01f * Mathf.Sin(i));
            steps[150] = 0.9f;
            CollectionAssert.AreEqual(new[] { new Vector2Int(143, 156) }, HumanoidFastTransitionDetector.FindRetimeWindows(steps));
        }

        [Test]
        public void Given_ClipWithFrequentFastTransitions_When_FindingRetimeWindows_Then_KeepsSource()
        {
            // 원래 빠른 클립(큰 변화가 흔함)은 그 클립 기준으로 이상값이 아니면 건드리지 않음.
            var steps = new List<float>();
            for (int i = 0; i < 3000; i++) steps.Add(i % 20 == 0 ? 1.2f : 0.05f);
            Assert.That(HumanoidFastTransitionDetector.FindRetimeWindows(steps), Is.Empty);
            Assert.That(HumanoidFastTransitionDetector.FindRetimeWindows(new List<float> { 0f, 0.4f }), Is.Empty);
        }

        private static EditorCurveBinding FindBinding(AnimationClip clip, string property)
        {
            foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(clip))
                if (binding.propertyName == property) return binding;
            Assert.Fail($"곡선 없음: {property}");
            return default;
        }
    }
}
