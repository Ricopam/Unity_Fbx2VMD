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

        // 지정한 프레임부터 곡선을 통째로 옮겨 한 프레임에 튀게 만듦.
        private static void AddJump(AnimationClip clip, string property, int frame, float size)
        {
            EditorCurveBinding binding = FindBinding(clip, property);
            Keyframe[] keys = AnimationUtility.GetEditorCurve(clip, binding).keys;
            for (int i = 0; i < keys.Length; i++)
                if (keys[i].time > (frame - 0.5f) / clip.frameRate) keys[i].value += size;
            AnimationUtility.SetEditorCurve(clip, binding, new AnimationCurve(keys));
        }

        private static AnimationClip LoadClip()
        {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(ClipAssetPath))
                if (asset is AnimationClip clip && !clip.name.StartsWith("__") && clip.humanMotion) return clip;
            Assert.Ignore($"테스트 모션 FBX가 없음: {ClipAssetPath}");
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
