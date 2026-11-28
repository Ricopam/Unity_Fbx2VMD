using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Fbx2Vmd.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidFootGroundingTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.Public | BindingFlags.NonPublic;

        [Test]
        public void Given_ReleaseStepPeak_When_BuildingOffsets_Then_ReducesPeakWithoutReversingOrMovingEndpoints()
        {
            var targets = new[] { 0f, 4f, 14f, 40f, 65f, 83f, 96f }
                .Select(value => Vector3.right * (value * 0.001f)).ToArray();
            Type type = typeof(FBXVmdPipeline).Assembly.GetType(
                "Fbx2Vmd.FBXImporter.HumanoidFootGrounding", true);
            MethodInfo build = type.GetMethod("TryBuildReleaseOffsets", Flags);
            Assert.That(build, Is.Not.Null);
            object[] arguments = { targets, Vector3.right, 0.01f, null };
            Assert.That((bool)build.Invoke(null, arguments), Is.True);
            var offsets = (float[])arguments[3];
            Assert.That(offsets.First(), Is.Zero);
            Assert.That(offsets.Last(), Is.Zero);
            Assert.That(offsets.All(value => Mathf.Abs(value) <= 0.010001f), Is.True);
            for (int i = 1; i < targets.Length; i++)
            {
                float step = targets[i].x + offsets[i] - targets[i - 1].x - offsets[i - 1];
                Assert.That(step, Is.InRange(0f, 0.025f));
            }
        }


        [Test]
        public void Given_PlantedFrontPointChanges_When_MeasuringGrounding_Then_UsesCurrentSoleContact()
        {
            const string clipPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(clipPath);
            if (source == null) Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 실제 접촉 검증을 생략함");
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(clipPath).OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));
            Type type = typeof(FBXVmdPipeline).Assembly.GetType(
                "Fbx2Vmd.FBXImporter.HumanoidMotionPlaybackController", true);
            var floor = new GameObject("접촉점 이동 검증 바닥") { hideFlags = HideFlags.HideAndDontSave };
            floor.transform.position = new Vector3(0f, 2.95f, 0f);
            floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
            try
            {
                foreach (string path in new[] {
                    "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx",
                    "Assets/_Project/FBX/Snake Hip Hop Dance.fbx" })
                {
                    GameObject model = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
                    model.hideFlags = HideFlags.HideAndDontSave;
                    model.transform.position = new Vector3(0f, 3f, 0f);
                    foreach (MonoBehaviour script in model.GetComponentsInChildren<MonoBehaviour>(true))
                        script.enabled = false;
                    object controller = Activator.CreateInstance(type, true);
                    try
                    {
                        Animator animator = model.GetComponentInChildren<Animator>(true);
                        animator.enabled = true;
                        Invoke(controller, "PrepareWithArmDirectionReference", animator, clip, source);
                        Invoke(controller, "SetGroundResponseEnabled", true);
                        // 프레임 1073은 왼발 슬라이드 의도 구간 — 계획 지지점이 앵커에서
                        // 벗어나는 동안 실제 밑창은 앵커에 닿아 있어 두 지표가 갈라짐.
                        // (핀 정확도가 개선된 뒤 프레임 929는 계획이 앵커와 일치해
                        // 구분 검증이 성립하지 않음)
                        Invoke(controller, "Seek", 1073f / clip.frameRate);
                        object gate = Property(controller, "LastGroundingGate");
                        object left = Field(gate, "left");
                        float threshold = animator.humanScale * 0.005f;
                        Assert.That(Field(gate, "measured"), Is.True, path);
                        Assert.That((float)Field(left, "offset_contact_error_m"),
                            Is.GreaterThan(threshold), "계획 지지점의 들림은 진단에 남겨야 함");
                        Assert.That((float)Field(left, "supported_contact_error_m"),
                            Is.LessThan(threshold), "현재 밑창 접촉은 계획 정점의 들림과 구분해야 함");
                        if (path.Contains("YYB Hatsune Miku_default/"))
                            AssertStatus(controller, "Applied");
                    }
                    finally { ((IDisposable)controller).Dispose(); UnityEngine.Object.DestroyImmediate(model); }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(floor); }
        }

        [Test]
        public void Given_PartialSupport_When_TargetsDisagree_Then_KeepsReachablePlantWithoutFootPop()
        {
            const string clipPath = "Assets/Resources/Import_FBX/tetoris_001.fbx";
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(clipPath);
            if (source == null) Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 실제 접촉 검증을 생략함");
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(clipPath).OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));
            const string modelPath =
                "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
            GameObject model = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(modelPath));
            var floor = new GameObject("부분 지지 간격 검증 바닥") { hideFlags = HideFlags.HideAndDontSave };
            floor.transform.position = new Vector3(0f, 2.95f, 0f);
            floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
            object controller = Activator.CreateInstance(typeof(FBXVmdPipeline).Assembly.GetType(
                "Fbx2Vmd.FBXImporter.HumanoidMotionPlaybackController", true), true);
            try
            {
                model.hideFlags = HideFlags.HideAndDontSave;
                model.transform.position = new Vector3(0f, 3f, 0f);
                foreach (MonoBehaviour script in model.GetComponentsInChildren<MonoBehaviour>(true))
                    script.enabled = false;
                Animator animator = model.GetComponentInChildren<Animator>(true);
                animator.enabled = true;
                Invoke(controller, "PrepareWithArmDirectionReference", animator, clip, source);
                Invoke(controller, "SetGroundResponseEnabled", true);
                Transform leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                Vector3 previousLeft = Vector3.zero;
                for (int frame = 215; frame <= 219; frame++)
                {
                    Invoke(controller, "Seek", frame / clip.frameRate);
                    if (frame == 218) previousLeft = leftFoot.position;
                }
                AssertStatus(controller, "Applied");
                object gate = Property(controller, "LastGroundingGate");
                object right = Field(gate, "right");
                Assert.That((float)Field(right, "pair_span_error_m"),
                    Is.LessThan(animator.humanScale * 0.005f));
                Assert.That(Vector3.Distance(previousLeft, leftFoot.position),
                    Is.LessThan(animator.humanScale * 0.01f),
                    "오른발의 부분 지지 때문에 왼발 교정이 되돌아가면 안 됨");

                Vector3 previousRight = Vector3.zero;
                for (int frame = 4330; frame <= 4343; frame++)
                {
                    Invoke(controller, "Seek", frame / clip.frameRate);
                    if (frame == 4334)
                    {
                        // 지지면 정렬 보정 도입 후 이 프레임은 앞·뒤 지지 간격이 양립해
                        // Fallback이 아니라 정상 Applied로 수렴해야 함. 간격 오차가
                        // 작게 유지되는지 함께 검증해 거절 회피가 아님을 확인함.
                        AssertStatus(controller, "Applied");
                        gate = Property(controller, "LastGroundingGate");
                        right = Field(gate, "right");
                        Assert.That((float)Field(right, "pair_span_error_m"),
                            Is.LessThan(animator.humanScale * 0.005f));
                    }
                    if (frame == 4342) previousRight = rightFoot.position;
                }
                Assert.That(Vector3.Distance(previousRight, rightFoot.position),
                    Is.LessThan(animator.humanScale * 0.03f),
                    "양립 불가능한 앞·뒤 지지가 발목을 크게 이동시키면 안 됨");
            }
            finally
            {
                ((IDisposable)controller).Dispose();
                UnityEngine.Object.DestroyImmediate(model);
                UnityEngine.Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void Given_OverlappingContacts_When_SeekingAcrossTransitions_Then_PreservesSupportAndFractionalContinuity()
        {
            const string clipPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(clipPath);
            if (source == null) Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 실제 접촉 검증을 생략함");
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(clipPath).OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));
            Type type = typeof(FBXVmdPipeline).Assembly.GetType("Fbx2Vmd.FBXImporter.HumanoidMotionPlaybackController", true);
            var floor = new GameObject("중첩 지지 검증 바닥") { hideFlags = HideFlags.HideAndDontSave };
            floor.transform.position = new Vector3(0f, 2.95f, 0f);
            floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
            try
            {
                foreach (string path in new[] {
                    "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx",
                    "Assets/_Project/FBX/Snake Hip Hop Dance.fbx" })
                {
                    GameObject model = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
                    model.hideFlags = HideFlags.HideAndDontSave;
                    model.transform.position = new Vector3(0f, 3f, 0f);
                    foreach (MonoBehaviour script in model.GetComponentsInChildren<MonoBehaviour>(true)) script.enabled = false;
                    object controller = Activator.CreateInstance(type, true);
                    try
                    {
                        Animator animator = model.GetComponentInChildren<Animator>(true);
                        animator.enabled = true;
                        Invoke(controller, "PrepareWithArmDirectionReference", animator, clip, source);
                        Invoke(controller, "SetGroundResponseEnabled", true);
                        object grounding = Field(controller, "_footGrounding");
                        Assert.That((int)Property(grounding, "UnresolvedSupportPairCount"), Is.Zero,
                            "전체 접촉 계획 중 독립 목표로 남은 구간을 숨기지 않음");
                        Transform[] bones = model.GetComponentsInChildren<Transform>(true);
                        var poses = new Dictionary<float, Vector3[]>();
                        var rotations = new Dictionary<float, Quaternion[]>();
                        var supportPositions = new Dictionary<float, Vector3[]>();
                        float[] frames = { 5547f, 5512.99f, 5513f, 5513.01f, 5591f, 5591.99f, 5592f, 5592.01f, 5607f, 5608f, 5547.5f };
                        foreach (float frame in frames.Concat(frames.Reverse()))
                        {
                            Invoke(controller, "Seek", frame / clip.frameRate);
                            AssertAppliedOrContactGateRejected(controller, grounding);
                            Assert.That((float)Property(grounding, "MinimumSoleClearance"), Is.GreaterThan(-0.0001f));
                            Assert.That((float)Property(grounding, "MaximumTargetError"), Is.LessThan(0.0001f));
                            if (frame == 5547f)
                                Assert.That((float)Property(grounding, "MaximumSupportedContactError"), Is.LessThan(0.006f),
                                    "독립 앵커의 거리 불일치로 발생한 수cm 부유를 유지하면 안 됨");
                            if (poses.TryGetValue(frame, out Vector3[] previous)) AssertPose(bones, previous, rotations[frame]);
                            else { poses.Add(frame, bones.Select(t => t.position).ToArray()); rotations.Add(frame, bones.Select(t => t.rotation).ToArray()); }
                            if (frame == 5591f || frame == 5592f)
                                supportPositions[frame] = CaptureLeftRearSupport(grounding);
                        }
                        Transform foot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                        int index = Array.IndexOf(bones, foot);
                        foreach (float frame in new[] { 5512.99f, 5513.01f })
                            Assert.That(Vector3.Distance(poses[frame][index], poses[5513f][index]), Is.LessThan(0.001f),
                                "접촉 신원 전환 직전·직후 소수 프레임에서 앵커만 보간하면 위치가 튈 수 있음");
                        int leftIndex = Array.IndexOf(bones, animator.GetBoneTransform(HumanBodyBones.LeftFoot));
                        // 원본 발 구르기에 따른 발목 이동과 실제 지지점·앵커의 복귀를 구분함.
                        for (int i = 0; i < 2; i++)
                            Assert.That(Vector3.ProjectOnPlane(supportPositions[5592f][i] - supportPositions[5591f][i],
                                Vector3.up).magnitude, Is.LessThan(0.002f),
                                "남는 뒤꿈치 지지점과 앵커가 이전 위치로 복귀하면 안 됨");
                        Vector3 previousResidual = supportPositions[5591f][0] - supportPositions[5591f][1];
                        Vector3 currentResidual = supportPositions[5592f][0] - supportPositions[5592f][1];
                        Assert.That(Vector3.ProjectOnPlane(currentResidual - previousResidual, Vector3.up).magnitude,
                            Is.LessThan(0.002f), "앵커 이동을 뺀 실제 지지점의 미끄럼을 제한함");
                        foreach (float frame in new[] { 5591.99f, 5592.01f })
                            Assert.That(Vector3.Distance(poses[frame][leftIndex], poses[5592f][leftIndex]), Is.LessThan(0.001f),
                                "지지 해제 경계에서 발목이 불연속적으로 이동하면 안 됨");
                        AssertRotationOnlyGrounding(grounding);

                        Invoke(controller, "Seek", 968f / clip.frameRate);
                        Vector3 previousFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot).position;
                        Invoke(controller, "Seek", 969f / clip.frameRate);
                        object right = Field(grounding, "_right");
                        object sampler = Field(right, "Sampler");
                        Assert.That(Invoke(sampler, "TrySample"), Is.True);
                        Array contacts = (Array)Field(right, "_activeContacts");
                        var points = new Vector3[2];
                        for (int channel = 0; channel < 2; channel++)
                        {
                            object[] args = { sampler, Vector3.zero };
                            Assert.That(Invoke(contacts.GetValue(channel), "TryGetLocalPoint", args), Is.True,
                                $"{path} 지지 채널 {channel}");
                            points[channel] = (Vector3)args[1];
                        }
                        Vector3[] anchors = (Vector3[])Field(right, "_anchors");
                        float soleSpan = Vector3.Distance(points[0], points[1]) *
                            animator.GetBoneTransform(HumanBodyBones.RightFoot).lossyScale.x;
                        Assert.That(Vector3.Distance(anchors[0], anchors[1]),
                            Is.LessThanOrEqualTo(soleSpan + animator.humanScale * 0.005f),
                            "새 접촉의 앵커는 이동 상한을 적용한 기존 지지점과 정렬해야 함");
                        Assert.That(Vector3.Distance(previousFoot,
                            animator.GetBoneTransform(HumanBodyBones.RightFoot).position),
                            Is.LessThan(animator.humanScale * 0.03f),
                            "새 접촉 때문에 발목이 한 프레임에 수cm 이동하면 안 됨");
                        Invoke(controller, "Seek", 9129f / clip.frameRate);
                        previousFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot).position;
                        Invoke(controller, "Seek", 9130f / clip.frameRate);
                        Assert.That(Vector3.Distance(previousFoot,
                            animator.GetBoneTransform(HumanBodyBones.RightFoot).position),
                            Is.LessThan(animator.humanScale * 0.03f),
                            "정점 교체가 작은 실제 발 이동을 수cm 점프로 바꾸면 안 됨");
                        AssertPartialFootFramesRejected(controller, grounding, clip);
                    }
                    finally { ((IDisposable)controller).Dispose(); UnityEngine.Object.DestroyImmediate(model); }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(floor); }
        }

        [Test]
        public void Given_ReachLimitedTouchdown_When_Seeking_Then_SmoothsWithoutChangingContact()
        {
            const string clipPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";
            const string modelPath = "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
            // f4854 도달 한계 착지에서 기존 착지 창 보정이 만들던 골반 최대 하강(7.17mm) 수준의 상한.
            const float maximumTouchdownPelvisDropMeters = 0.0072f;
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(clipPath);
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (source == null || asset == null) Assert.Ignore("로컬 착지 회귀 입력이 없는 환경에서는 생략함");
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(clipPath).OfType<AnimationClip>()
                .Single(c => c.humanMotion && !c.name.StartsWith("__", StringComparison.Ordinal));
            Type type = typeof(FBXVmdPipeline).Assembly.GetType("Fbx2Vmd.FBXImporter.HumanoidMotionPlaybackController", true);
            object controller = Activator.CreateInstance(type, true);
            var floor = new GameObject("착지 회귀 지면") { hideFlags = HideFlags.HideAndDontSave };
            GameObject model = null;
            try
            {
                floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
                floor.transform.position = new Vector3(0f, 2.95f, 0f);
                model = UnityEngine.Object.Instantiate(asset);
                model.hideFlags = HideFlags.HideAndDontSave;
                model.transform.position = new Vector3(0f, 3f, 0f);
                foreach (MonoBehaviour script in model.GetComponentsInChildren<MonoBehaviour>(true)) script.enabled = false;
                Animator animator = model.GetComponentInChildren<Animator>(true);
                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                Invoke(controller, "PrepareWithArmDirectionReference", animator, clip, source);
                Invoke(controller, "SetGroundResponseEnabled", true);
                object grounding = Field(controller, "_footGrounding");
                PropertyInfo suppression = grounding.GetType().GetProperty("SuppressReleaseCorrection", Flags);
                // 몸 높이 보정(879dd446) 뒤 f4547 착지 후보는 골반·무릎 가속을 키워 보존 판정에서 거부되므로,
                // 보정 뒤에도 착지 창이 생기는 착지 구간(f4854)으로 같은 기준을 검증함.
                float[] frames = Enumerable.Range(4854 * 4, 29).Select(tick => tick / 4f).ToArray();

                (float height, bool[] contacts) Measure(float frame)
                {
                    Assert.That((bool)Invoke(controller, "Seek", frame / clip.frameRate), Is.True);
                    Assert.That((bool)Property(grounding, "RawGatePass"), Is.True, $"f{frame}");
                    object[] surfaces = { null, null };
                    Assert.That((bool)Invoke(grounding, "TryCaptureCurrentSurface", surfaces), Is.True);
                    bool[] contacts = surfaces.SelectMany(surface => new[] { "rear_distance_mm", "front_distance_mm" }
                        .Select(name => (float)Field(surface, name) <= animator.humanScale * 0.1f)).ToArray();
                    return (hips.position.y, contacts);
                }

                suppression.SetValue(grounding, true);
                var baseline = frames.Select(Measure).ToArray();
                suppression.SetValue(grounding, false);
                var corrected = frames.Select(Measure).ToArray();
                float MaximumDrop((float height, bool[] contacts)[] poses) =>
                    poses.Zip(poses.Skip(1), (before, after) => before.height - after.height).Max();
                // 지지 목표를 바닥 위로 먼저 올린 뒤 섞게 바뀐 뒤로는 이 착지에서 골반 급하강이
                // 착지 창 없이도 줄어 창이 생기지 않음(보정 없음 8.33mm·창 보정 7.17mm → 6.94mm).
                // 그래서 창의 상대 개선 대신 최종 골반 하강이 기존 창 보정 수준 이하인지 판정함.
                Assert.That(MaximumDrop(corrected), Is.LessThanOrEqualTo(maximumTouchdownPelvisDropMeters),
                    "도달 한계 착지에서 골반이 기존 착지 보정 결과보다 급하게 내려가면 안 됩니다.");
                for (int index = frames.Length - 1; index >= 0; index--)
                {
                    Assert.That(corrected[index].contacts, Is.EqualTo(baseline[index].contacts), $"f{frames[index]}");
                    Assert.That(Measure(frames[index]).height, Is.EqualTo(corrected[index].height).Within(0.00003f));
                }

                Transform thigh = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                Transform knee = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform ankle = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                float MeasureKneeAcceleration(bool suppressTouchdown)
                {
                    suppression.SetValue(grounding, suppressTouchdown);
                    float[] angles = Enumerable.Range(4853, 10).Select(frame =>
                    {
                        Measure(frame);
                        return Vector3.Angle(knee.position - thigh.position, ankle.position - knee.position);
                    }).ToArray();
                    return Enumerable.Range(2, angles.Length - 2)
                        .Max(index => Mathf.Abs(angles[index] - 2f * angles[index - 1] + angles[index - 2]));
                }

                float baselineKneeAcceleration = MeasureKneeAcceleration(true);
                Assert.That(MeasureKneeAcceleration(false), Is.LessThanOrEqualTo(baselineKneeAcceleration + 0.01f),
                    "분수 프레임이 개선돼도 정수 프레임의 오른무릎 급변을 키우면 안 됩니다.");

                float[] TicksFrom(int start) => Enumerable.Range(start * 4, 29).Select(tick => tick / 4f).ToArray();
                // 착지 창 메커니즘 회귀 방지: 남은 창은 골반 급하강을 키우지 않고, 하나 이상은 실제로 줄여야 함.
                var windowFrames = ((System.Collections.IDictionary)Field(grounding, "_touchdownWindows"))
                    .Keys.Cast<int>().ToList();
                float bestImprovement = float.MinValue;
                foreach (int start in windowFrames.Where(frame => !windowFrames.Contains(frame - 1)))
                {
                    suppression.SetValue(grounding, true);
                    float suppressedDrop = MaximumDrop(TicksFrom(start).Select(Measure).ToArray());
                    suppression.SetValue(grounding, false);
                    float windowDrop = MaximumDrop(TicksFrom(start).Select(Measure).ToArray());
                    Assert.That(windowDrop, Is.LessThanOrEqualTo(suppressedDrop + 0.00003f), $"착지 창 f{start}");
                    bestImprovement = Mathf.Max(bestImprovement, suppressedDrop - windowDrop);
                }
                Assert.That(bestImprovement, Is.GreaterThan(0f), "남은 착지 창 중 최소 하나는 골반 급하강을 줄여야 합니다.");
                // 발끝 하향 상한이 원본 경사를 따르게 바뀐 뒤 f10794 착지는 창 없이 2.61mm로 내려가 창이 사라짐.
                // 이전 창 보정 결과(4.11mm → 3.38mm)보다 급해지지 않는지로 대신 확인함.
                Assert.That(MaximumDrop(TicksFrom(10794).Select(Measure).ToArray()), Is.LessThanOrEqualTo(0.00338f),
                    "f10794 착지 골반 급하강이 이전 착지 창 보정 결과보다 커지면 안 됩니다.");
            }
            finally
            {
                ((IDisposable)controller).Dispose();
                if (model != null) UnityEngine.Object.DestroyImmediate(model);
                UnityEngine.Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void Given_PreStabilizationCapture_When_SeekingSequentially_Then_KeepsFollowingFrames()
        {
            const string clipPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";
            const string modelPath = "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(clipPath);
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (source == null || asset == null) Assert.Ignore("로컬 순차 계측 회귀 입력이 없는 환경에서는 생략함");
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(clipPath).OfType<AnimationClip>()
                .Single(c => c.humanMotion && !c.name.StartsWith("__", StringComparison.Ordinal));
            Type type = typeof(FBXVmdPipeline).Assembly.GetType("Fbx2Vmd.FBXImporter.HumanoidMotionPlaybackController", true);
            object controller = Activator.CreateInstance(type, true);
            var floor = new GameObject("순차 계측 회귀 지면") { hideFlags = HideFlags.HideAndDontSave };
            GameObject model = null;
            try
            {
                floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
                floor.transform.position = new Vector3(0f, 2.95f, 0f);
                model = UnityEngine.Object.Instantiate(asset);
                model.hideFlags = HideFlags.HideAndDontSave;
                model.transform.position = new Vector3(0f, 3f, 0f);
                foreach (MonoBehaviour script in model.GetComponentsInChildren<MonoBehaviour>(true)) script.enabled = false;
                Animator animator = model.GetComponentInChildren<Animator>(true);
                Invoke(controller, "PrepareWithArmDirectionReference", animator, clip, source);
                Invoke(controller, "SetGroundResponseEnabled", true);
                Invoke(controller, "SetIkGoalFootDrive", true, 1f);
                Invoke(controller, "SetFootStepDiffusion", true);
                Transform[] feet = { animator.GetBoneTransform(HumanBodyBones.LeftFoot),
                    animator.GetBoneTransform(HumanBodyBones.RightFoot) };
                Action noCapture = () => { };

                // 지지 커브 준비처럼 Seek 사이에 접지 전 자세 계측을 끼워도 계측 직후 복원 자세와
                // 다음 프레임 결과가 Seek만 한 경우와 같아야 함. 위치와 발 회전을 모두 비교함.
                (Vector3[] positions, Quaternion[] rotations) Run(bool capture)
                {
                    Assert.That((bool)Invoke(controller, "SeekFrame", 1000), Is.True);
                    var positions = new List<Vector3>();
                    var rotations = new List<Quaternion>();
                    // f2185 부근은 다리가 들리던 재현 구간, f4840~ 구간은 착지 램프 구간임.
                    foreach (int frame in Enumerable.Range(2150, 51).Concat(Enumerable.Range(4840, 31)))
                    {
                        Assert.That((bool)Invoke(controller, "SeekFrame", frame), Is.True, $"f{frame}");
                        if (capture)
                            Assert.That((bool)Invoke(controller, "TryCapturePoseBeforeFootStabilization", noCapture),
                                Is.True, $"f{frame}");
                        positions.AddRange(feet.Select(foot => foot.position));
                        rotations.AddRange(feet.Select(foot => foot.rotation));
                    }
                    return (positions.ToArray(), rotations.ToArray());
                }

                var seekOnly = Run(false);
                var interleaved = Run(true);
                float maximumError = seekOnly.positions.Zip(interleaved.positions, Vector3.Distance).Max();
                float maximumAngle = seekOnly.rotations.Zip(interleaved.rotations, Quaternion.Angle).Max();
                Assert.That(maximumError, Is.LessThan(0.0001f),
                    "같은 시각 재평가가 상태를 가진 접지 구성 요소를 흐트러뜨리면 안 됩니다.");
                Assert.That(maximumAngle, Is.LessThan(0.01f),
                    "같은 시각 재평가가 착지 램프 발 회전 제한을 풀면 안 됩니다.");
            }
            finally
            {
                ((IDisposable)controller).Dispose();
                if (model != null) UnityEngine.Object.DestroyImmediate(model);
                UnityEngine.Object.DestroyImmediate(floor);
            }
        }

        // 지지 해제 꼬리 동안 지지 목표를 섞은 뒤 바닥 위로 올리면 해제 진행이 바닥 아래에 숨어
        // 발이 바닥에 붙어 있다가 한 프레임에 튐(satisfaction f7685 왼발끝 26.8mm/프레임).
        [Test]
        public void Given_PartialSupportRelease_When_SeekingLiftoff_Then_FootRisesWithoutPop()
        {
            const string clipPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";
            const string modelPath = "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
            const int liftoffFirstFrame = 7682;
            const int liftoffLastFrame = 7685;
            const float maximumToeStepMeters = 0.015f;
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(clipPath);
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (source == null || asset == null) Assert.Ignore("로컬 이륙 회귀 입력이 없는 환경에서는 생략함");
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(clipPath).OfType<AnimationClip>()
                .Single(c => c.humanMotion && !c.name.StartsWith("__", StringComparison.Ordinal));
            Type type = typeof(FBXVmdPipeline).Assembly.GetType("Fbx2Vmd.FBXImporter.HumanoidMotionPlaybackController", true);
            object controller = Activator.CreateInstance(type, true);
            var floor = new GameObject("이륙 회귀 지면") { hideFlags = HideFlags.HideAndDontSave };
            GameObject model = null;
            try
            {
                floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
                floor.transform.position = new Vector3(0f, 2.95f, 0f);
                model = UnityEngine.Object.Instantiate(asset);
                model.hideFlags = HideFlags.HideAndDontSave;
                model.transform.position = new Vector3(0f, 3f, 0f);
                foreach (MonoBehaviour script in model.GetComponentsInChildren<MonoBehaviour>(true)) script.enabled = false;
                Animator animator = model.GetComponentInChildren<Animator>(true);
                Invoke(controller, "PrepareWithArmDirectionReference", animator, clip, source);
                Invoke(controller, "SetGroundResponseEnabled", true);
                Invoke(controller, "SetIkGoalFootDrive", true, 1f);
                Invoke(controller, "SetFootStepDiffusion", true);
                Transform toes = animator.GetBoneTransform(HumanBodyBones.LeftToes);

                var steps = new List<string>();
                float maximumStep = 0f;
                Vector3 previous = default;
                // 앞 구간부터 순차 재생해 접지 상태 이력을 실제 재생과 같게 맞춤.
                for (int frame = 7600; frame <= liftoffLastFrame; frame++)
                {
                    Assert.That((bool)Invoke(controller, "SeekFrame", frame), Is.True, $"f{frame}");
                    if (frame >= liftoffFirstFrame)
                    {
                        float step = Vector3.Distance(toes.position, previous);
                        maximumStep = Mathf.Max(maximumStep, step);
                        steps.Add($"{frame}:{step * 1000f:F1}mm");
                    }
                    previous = toes.position;
                }

                Assert.That(maximumStep, Is.LessThan(maximumToeStepMeters),
                    "지지 해제 꼬리 동안 발이 바닥에 붙었다가 한 프레임에 튀면 안 됩니다: " + string.Join(", ", steps));
            }
            finally
            {
                ((IDisposable)controller).Dispose();
                if (model != null) UnityEngine.Object.DestroyImmediate(model);
                UnityEngine.Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void Given_TwoHumanoids_When_PlaybackGroundChanges_Then_UsesSoleAndRestoresDeterministically()
        {
            Type controllerType = typeof(FBXVmdPipeline).Assembly.GetType(
                "Fbx2Vmd.FBXImporter.HumanoidMotionPlaybackController", true);
            Assert.That(controllerType.GetProperty("LastGroundingStatus", Flags), Is.Not.Null,
                "실제 재생의 정밀 접지 적용과 fallback을 구분해야 함");
            const string clipPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(clipPath);
            if (source == null)
                Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 실제 재생 검증을 생략함");
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(clipPath).OfType<AnimationClip>()
                .First(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));
            object controller = Activator.CreateInstance(controllerType, true);
            var floor = new GameObject("접지 통합 검증 바닥") { hideFlags = HideFlags.HideAndDontSave };
            BoxCollider collider = floor.AddComponent<BoxCollider>();
            collider.size = new Vector3(40f, 0.1f, 40f);
            floor.transform.position = new Vector3(0f, 2.95f, 0f);
            try
            {
                foreach (string modelPath in new[] {
                    "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx",
                    "Assets/_Project/FBX/Snake Hip Hop Dance.fbx" })
                {
                    GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
                    Assert.That(asset, Is.Not.Null, modelPath);
                    GameObject model = UnityEngine.Object.Instantiate(asset);
                    model.hideFlags = HideFlags.HideAndDontSave;
                    model.transform.position = new Vector3(0f, 3f, 0f);
                    foreach (MonoBehaviour script in model.GetComponentsInChildren<MonoBehaviour>(true))
                        script.enabled = false;
                    try
                    {
                        Animator animator = model.GetComponentInChildren<Animator>(true);
                        animator.enabled = true;
                        Transform[] bones = model.GetComponentsInChildren<Transform>(true);
                        Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                        Invoke(controller, "PrepareWithArmDirectionReference", animator, clip, source);
                        Invoke(controller, "SetGroundResponseEnabled", true);
                        object grounding = controllerType.GetField("_footGrounding", Flags).GetValue(controller);
                        Assert.That(grounding, Is.Not.Null);
                        var poses = new Dictionary<float, Vector3[]>();
                        var rotations = new Dictionary<float, Quaternion[]>();
                        int physicalReachCount = 0;
                        float maximumTargetError = 0f, minimumSoleClearance = 0f, maximumContactError = 0f;
                        float[] frames = { 58f, 92f, 1080f, 1084f, 1089f, 1104f, 9810f,
                            1172f, 1173f, 1268f, 1269f, 1276f, 58.5f,
                            4554f, 4866f, 4867f, 4873f, 4874f, 4964f, 4965f };
                        foreach (float frame in frames.Concat(frames.Reverse()))
                        {
                            floor.SetActive(false);
                            Invoke(controller, "Seek", frame / clip.frameRate);
                            AssertStatus(controller, "NoGround");
                            Vector3[] ungrounded = bones.Select(t => t.position).ToArray();
                            Quaternion[] ungroundedRotations = bones.Select(t => t.rotation).ToArray();
                            Invoke(controller, "EvaluateEditorContactReference", frame / clip.frameRate);
                            AssertUngroundedTargets(animator, bones, ungrounded, ungroundedRotations);
                            Invoke(controller, "Seek", frame / clip.frameRate);
                            AssertPose(bones, ungrounded, ungroundedRotations);
                            Invoke(controller, "EvaluateEditorContactReference", frame / clip.frameRate);
                            Vector3[] positions = bones.Select(t => t.localPosition).ToArray();
                            Vector3[] scales = bones.Select(t => t.localScale).ToArray();
                            floor.SetActive(true);
                            Invoke(controller, "Seek", frame / clip.frameRate);
                            AssertAppliedOrContactGateRejected(controller, grounding);
                            if ((bool)Property(grounding, "UsedPhysicalReach")) physicalReachCount++;
                            maximumTargetError = Mathf.Max(maximumTargetError, (float)Property(grounding, "MaximumTargetError"));
                            minimumSoleClearance = Mathf.Min(minimumSoleClearance, (float)Property(grounding, "MinimumSoleClearance"));
                            maximumContactError = Mathf.Max(maximumContactError, (float)Property(grounding, "MaximumSupportedContactError"));
                            for (int i = 0; i < bones.Length; i++)
                            {
                                if (bones[i] != hips)
                                    Assert.That(Vector3.Distance(bones[i].localPosition, positions[i]), Is.LessThan(0.00002f));
                                Assert.That(bones[i].localScale, Is.EqualTo(scales[i]));
                            }
                            Assert.That((float)Property(grounding, "MaximumTargetError"), Is.LessThan(0.0001f));
                            Assert.That((float)Property(grounding, "MinimumSoleClearance"), Is.GreaterThan(-0.0001f));
                            if (frame == 58f)
                            {
                                Assert.That((int)Property(grounding, "FullySupportedContactCount"), Is.GreaterThan(0));
                                Assert.That((float)Property(grounding, "MaximumSupportedContactError"), Is.LessThan(0.004f),
                                    "완전 지지 구간에서 밑창 비관통만 만족한 공중 부유를 통과시키지 않음");
                            }
                            Vector3[] current = bones.Select(t => t.position).ToArray();
                            Quaternion[] currentRotations = bones.Select(t => t.rotation).ToArray();
                            if (poses.TryGetValue(frame, out Vector3[] previous))
                            {
                                AssertPose(bones, previous, rotations[frame]);
                            }
                            else
                            {
                                poses.Add(frame, current);
                                rotations.Add(frame, currentRotations);
                            }
                            Invoke(controller, "RestoreCurrentPose");
                            AssertAppliedOrContactGateRejected(controller, grounding);
                            AssertPose(bones, current, currentRotations);
                        }

                        int rightFootIndex = Array.IndexOf(bones, animator.GetBoneTransform(HumanBodyBones.RightFoot));
                        foreach (Vector2 boundary in new[] { new Vector2(4866f, 4867f),
                            new Vector2(4873f, 4874f), new Vector2(4964f, 4965f) })
                            Assert.That(Quaternion.Angle(rotations[boundary.x][rightFootIndex],
                                rotations[boundary.y][rightFootIndex]), Is.LessThan(5f),
                                "골반 이동 한도로 접지 경로가 전환되어 발이 수십 도 튀면 안 됨");

                        if (modelPath.Contains("YYB Hatsune Miku_default/"))
                        {
                            Invoke(controller, "Seek", 790f / clip.frameRate);
                            AssertStatus(controller, "Applied");
                            Assert.That(FindSoleClearance(grounding, "_right", false, 3f), Is.LessThan(0.002f),
                                "정지 자세의 뒤꿈치를 앞꿈치만 지지하는 자세로 두면 안 됨");
                            Invoke(controller, "Seek", 1332f / clip.frameRate);
                            AssertAppliedOrContactGateRejected(controller, grounding);
                            if (Property(controller, "LastGroundingStatus").ToString() == "Applied")
                            {
                                // 원본 -70.6도 까치발은 50도까지만 따라가 뒤꿈치가 제한 없을 때(약 60mm)보다 낮아야 함.
                                Assert.That(FindSoleClearance(grounding, "_left", false, 3f),
                                    Is.InRange(0.01f, 0.05f), "앞꿈치 자세를 유지하면서 과도한 뒤꿈치 들림을 제한해야 함");
                                Assert.That(FindFootPitch(grounding, "_left"), Is.InRange(-51f, -40f),
                                    "원본보다 평평한 35도로 누르지 않고, 발이 수직으로 서기 전 50도에서 멈춰야 함");
                                Assert.That(Mathf.Abs(FindSoleClearance(grounding, "_left", true, 3f)),
                                    Is.LessThan(0.002f), "앞꿈치 지지점은 바닥에 닿아 있어야 함");
                            }
                        }

                        Invoke(controller, "Seek", 58f / clip.frameRate);
                        var self = model.AddComponent<BoxCollider>();
                        self.center = Vector3.up * 0.3f;
                        self.size = new Vector3(1f, 0.05f, 1f);
                        Invoke(controller, "Seek", 58f / clip.frameRate);
                        AssertPose(bones, poses[58f], rotations[58f]);
                        floor.transform.position += Vector3.up * 0.02f;
                        Invoke(controller, "Seek", 58f / clip.frameRate);
                        AssertStatus(controller, "Applied");
                        Assert.That((float)Property(grounding, "MinimumSoleClearance"), Is.GreaterThan(-0.0001f));
                        Assert.That((float)Property(grounding, "MaximumSupportedContactError"), Is.LessThan(0.004f));
                        floor.SetActive(false);
                        Invoke(controller, "Seek", 58f / clip.frameRate);
                        AssertStatus(controller, "NoGround");
                        Vector3[] noGround = bones.Select(t => t.position).ToArray();
                        Quaternion[] noGroundRotations = bones.Select(t => t.rotation).ToArray();
                        floor.SetActive(true);
                        collider.isTrigger = true;
                        Invoke(controller, "Seek", 58f / clip.frameRate);
                        AssertStatus(controller, "NoGround");
                        AssertPose(bones, noGround, noGroundRotations);
                        collider.isTrigger = false;
                        floor.transform.position -= Vector3.up * 0.02f;
                        if (modelPath.Contains("YYB Hatsune Miku_default/"))
                            AssertFailedSecondLegRestores(controller, grounding, bones, clip.frameRate);
                        Invoke(controller, "Stop");
                        Vector3[] stopped = bones.Select(t => t.position).ToArray();
                        Quaternion[] stoppedRotations = bones.Select(t => t.rotation).ToArray();
                        Invoke(controller, "Seek", 0f);
                        AssertPose(bones, stopped, stoppedRotations);
                        AssertDisposeRestoresAndReleases(controller, grounding, hips);
                        TestContext.WriteLine($"{modelPath}: evaluations={frames.Length * 2}, physicalReach={physicalReachCount}, " +
                            $"targetError={maximumTargetError:R}, soleMinimum={minimumSoleClearance:R}, " +
                            $"supportedContactError={maximumContactError:R}");
                    }
                    finally
                    {
                        ((IDisposable)controller).Dispose();
                        UnityEngine.Object.DestroyImmediate(model);
                    }
                }
            }
            finally
            {
                ((IDisposable)controller).Dispose();
                UnityEngine.Object.DestroyImmediate(floor);
            }
        }

        [Test]
        public void Given_SupportedContactError_When_ResolvingApplied_Then_GatesOnContactError()
        {
            // 목표 도달과 비관통만으로는 부족하고, 완전 지지 접촉 괴리가 임계를 넘으면 미적용.
            Type type = typeof(FBXVmdPipeline).Assembly.GetType(
                "Fbx2Vmd.FBXImporter.HumanoidFootGrounding", true);
            MethodInfo resolve = type.GetMethod("ResolveApplied", Flags);
            Assert.That(resolve, Is.Not.Null);
            Assert.That((bool)resolve.Invoke(null,
                new object[] { 0f, 0f, 0.004f, 1f }), Is.True);
            Assert.That((bool)resolve.Invoke(null,
                new object[] { 0f, 0f, 0.006f, 1f }), Is.False,
                "완전 지지 접촉점이 앵커에서 5mm·scale 이상 떠 있으면 Applied가 아님");
            Assert.That((bool)resolve.Invoke(null,
                new object[] { 0f, -0.001f, 0f, 1f }), Is.False,
                "밑창 관통은 기존처럼 실패로 유지됨");
        }

        [Test]
        public void Given_ShortProbeBaseline_When_AligningPairRotation_Then_KeepsOriginalRotation()
        {
            // satisfaction_2 9132 재현값: 중간선 근처 뒤 탐침(64)과 앞 탐침(67)이 약 15mm 간격이고
            // 앵커 쌍 방향이 반대에 가까워 기존 정렬이 발을 크게 비틀었음.
            Quaternion original = Quaternion.Euler(0f, 353.6f, 0f);
            object[] arguments =
            {
                original, new Vector3(0.031f, -0.096f, 0.089f), new Vector3(0.016f, -0.096f, 0.087f),
                1f, Vector3.zero, original * new Vector3(0.0145f, 0f, -0.004f), 1f, 0.98f, null
            };
            Assert.That((bool)PairAlign().Invoke(null, arguments), Is.True,
                "짧은 기준선은 실패가 아니라 정렬 생략으로 처리해야 함");
            Assert.That(Quaternion.Angle(original, (Quaternion)arguments[8]), Is.LessThan(0.01f),
                "짧은 탐침 간격에서는 원래 발 회전을 유지해야 함");
        }

        [Test]
        public void Given_NormalProbeBaseline_When_AligningPairRotation_Then_AlignsByWeight()
        {
            // 정상 뒤꿈치·앞꿈치 간격(100mm)은 기존처럼 앵커 쌍 방향으로 가중치만큼 정렬함.
            Quaternion original = Quaternion.identity;
            object[] arguments =
            {
                original, new Vector3(0f, 0f, -0.05f), new Vector3(0f, 0f, 0.05f),
                1f, Vector3.zero, Quaternion.Euler(0f, 10f, 0f) * new Vector3(0f, 0f, 0.1f), 0.5f, 0.98f, null
            };
            Assert.That((bool)PairAlign().Invoke(null, arguments), Is.True);
            Assert.That(Quaternion.Angle(original, (Quaternion)arguments[8]), Is.EqualTo(5f).Within(0.05f));
        }

        private static MethodInfo PairAlign()
        {
            MethodInfo method = typeof(FBXVmdPipeline).Assembly.GetType(
                "Fbx2Vmd.FBXImporter.HumanoidFootGrounding", true).GetMethod("TryAlignPairRotation", Flags);
            Assert.That(method, Is.Not.Null);
            return method;
        }

        private static object Invoke(object target, string name, params object[] args) =>
            target.GetType().GetMethod(name, Flags).Invoke(target, args);

        private static object Property(object target, string name) =>
            target.GetType().GetProperty(name, Flags).GetValue(target);

        private static object Field(object target, string name) =>
            target.GetType().GetField(name, Flags).GetValue(target);

        private static float FindSoleClearance(object grounding, string side, bool isFront, float floorHeight)
        {
            object leg = Field(grounding, side);
            object sampler = Field(leg, "Sampler");
            Assert.That(Invoke(sampler, "TrySample"), Is.True);
            object[] contact = { isFront, Vector3.up, 0, Vector3.zero };
            Assert.That(Invoke(sampler, "TrySelectContact", contact), Is.True);
            object[] point = { (int)contact[2], Vector3.zero };
            Assert.That(Invoke(sampler, "TryGetLocalPoint", point), Is.True);
            return ((Transform)Field(leg, "Foot")).TransformPoint((Vector3)point[1]).y - floorHeight;
        }

        private static float FindFootPitch(object grounding, string side)
        {
            object leg = Field(grounding, side);
            var localFrame = (Quaternion?)Field(leg, "_localFootFrame");
            Vector3 forward = ((Transform)Field(leg, "Foot")).rotation * (localFrame.Value * Vector3.forward);
            return Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        private static Vector3[] CaptureLeftRearSupport(object grounding)
        {
            object leg = Field(grounding, "_left");
            object sampler = Field(leg, "Sampler");
            Assert.That(((Vector2)Field(leg, "_activeWeights")).x, Is.GreaterThanOrEqualTo(0.999f));
            Assert.That(Invoke(sampler, "TrySample"), Is.True);
            object contact = ((Array)Field(leg, "_activeContacts")).GetValue(0);
            object[] args = { sampler, Vector3.zero };
            Assert.That(Invoke(contact, "TryGetLocalPoint", args), Is.True);
            return new[] { ((Transform)Field(leg, "Foot")).TransformPoint((Vector3)args[1]),
                ((Vector3[])Field(leg, "_anchors"))[0] };
        }

        private static void AssertFailedSecondLegRestores(object controller, object grounding,
            Transform[] bones, float frameRate)
        {
            float time = 1276f / frameRate;
            Invoke(grounding, "RestoreAppliedPose");
            Invoke(controller, "EvaluateEditorContactReference", time);
            Vector3[] original = bones.Select(t => t.position).ToArray();
            Quaternion[] rotations = bones.Select(t => t.rotation).ToArray();
            object right = Field(grounding, "_right");
            FieldInfo reference = right.GetType().GetField("_referenceNormal", Flags);
            object normal = reference.GetValue(right);
            try
            {
                // 첫 다리 적용 뒤 두 번째 다리의 방향 계산 실패를 만들어 부분 적용 잔류를 검사함.
                reference.SetValue(right, new Vector3(float.NaN, 0f, 0f));
                Assert.That((bool)Invoke(grounding, "TryApply", time, Field(controller, "_groundResponse")), Is.False);
                AssertPose(bones, original, rotations);

                // 밑창 폴백은 유지하고 정밀 접지 게이트만 풀이 전에 중단함.
                FieldInfo hipsField = grounding.GetType().GetField("_hips", Flags);
                object hips = hipsField.GetValue(grounding);
                hipsField.SetValue(grounding, null);
                try
                {
                    Invoke(controller, "Seek", time);
                    AssertStatus(controller, "Fallback");
                    Vector3[] fallback = bones.Select(t => t.position).ToArray();
                    Quaternion[] fallbackRotations = bones.Select(t => t.rotation).ToArray();
                    hipsField.SetValue(grounding, hips);
                    Invoke(controller, "Seek", time);
                    AssertStatus(controller, "Fallback");
                    AssertPose(bones, fallback, fallbackRotations);
                }
                finally
                {
                    hipsField.SetValue(grounding, hips);
                }
            }
            finally
            {
                reference.SetValue(right, normal);
            }
        }

        private static void AssertDisposeRestoresAndReleases(object controller, object grounding, Transform hips)
        {
            Invoke(grounding, "RestoreAppliedPose");
            Invoke(controller, "RestoreFootRotationBindings");
            Vector3 originalHips = hips.localPosition;
            var legs = new[] { Field(grounding, "_left"), Field(grounding, "_right") };
            Transform[] joints = legs.SelectMany(leg => new[] { "Upper", "Lower", "Foot", "Toes" }
                .Select(name => (Transform)Field(leg, name))).ToArray();
            Quaternion[] rotations = joints.Select(t => t.localRotation).ToArray();
            Mesh[] ownedMeshes = legs.SelectMany(leg =>
                ((System.Collections.IEnumerable)Field(Field(leg, "Sampler"), "_surfaces"))
                .Cast<object>().Select(surface => (Mesh)Field(surface, "_baked"))).ToArray();
            Assert.That(ownedMeshes.Length, Is.GreaterThan(0));
            // 해제 기준은 발 방향 정합까지 제거한 원본이며 두 보정을 다시 적용한 뒤 검증함.
            Invoke(controller, "ApplyFootRotationReference", 0f);
            Assert.That((bool)Invoke(grounding, "TryApply", 0f, Field(controller, "_groundResponse")), Is.True);
            ((IDisposable)controller).Dispose();
            Assert.That(hips.localPosition, Is.EqualTo(originalHips));
            for (int i = 0; i < joints.Length; i++)
                Assert.That(Quaternion.Angle(joints[i].localRotation, rotations[i]), Is.LessThan(0.06f));
            Assert.That(ownedMeshes.All(mesh => mesh == null), Is.True, "샘플러 소유 임시 Mesh를 해제해야 함");
            AssertStatus(controller, "Disabled");
        }

        private static void AssertRotationOnlyGrounding(object grounding)
        {
            Invoke(grounding, "RestoreAppliedPose");
            object leg = Field(grounding, "_right");
            Transform upper = (Transform)Field(leg, "Upper"), lower = (Transform)Field(leg, "Lower");
            Transform foot = (Transform)Field(leg, "Foot"), toes = (Transform)Field(leg, "Toes");
            Quaternion upperRotation = upper.localRotation, lowerRotation = lower.localRotation;
            Quaternion footRotation = foot.localRotation, toeRotation = toes.localRotation;
            Quaternion target = Quaternion.AngleAxis(5f, Vector3.up) * foot.rotation;
            Vector3 originalPosition = foot.position;
            float upperLength = Vector3.Distance(upper.position, lower.position);
            float lowerLength = Vector3.Distance(lower.position, foot.position);
            Invoke(leg, "CapturePose");
            leg.GetType().GetField("_target", Flags).SetValue(leg, foot.position);
            leg.GetType().GetField("_targetFootRotation", Flags).SetValue(leg, target);
            try
            {
                object[] args = { 0f, 0f };
                Assert.That((bool)Invoke(leg, "TrySolve", args), Is.True);
                Assert.That(Quaternion.Angle(foot.rotation, target), Is.LessThan(0.06f));
                Assert.That(Vector3.Distance(foot.position, originalPosition), Is.LessThan(0.000001f));
                Assert.That(Vector3.Distance(upper.position, lower.position), Is.EqualTo(upperLength).Within(0.000001f));
                Assert.That(Vector3.Distance(lower.position, foot.position), Is.EqualTo(lowerLength).Within(0.000001f));
                Assert.That(toes.localRotation, Is.EqualTo(toeRotation));
            }
            finally { Invoke(leg, "RestorePose"); }
            Assert.That(upper.localRotation, Is.EqualTo(upperRotation));
            Assert.That(lower.localRotation, Is.EqualTo(lowerRotation));
            Assert.That(Quaternion.Angle(foot.localRotation, footRotation), Is.LessThan(0.06f));
        }

        private static void AssertUngroundedTargets(Animator animator, Transform[] bones,
            Vector3[] positions, Quaternion[] rotations)
        {
            Transform left = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform right = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            for (int i = 0; i < bones.Length; i++)
            {
                // 무릎 방향은 교정하되 발·발끝과 상체의 원래 세계 자세는 보존해야 함.
                bool isLeg = bones[i].IsChildOf(left) || bones[i].IsChildOf(right);
                bool isFoot = bones[i].IsChildOf(leftFoot) || bones[i].IsChildOf(rightFoot);
                if (isLeg && !isFoot) continue;
                Assert.That(Vector3.Distance(bones[i].position, positions[i]), Is.LessThan(0.00003f), bones[i].name);
                Assert.That(Quaternion.Angle(bones[i].rotation, rotations[i]), Is.LessThan(0.06f), bones[i].name);
            }
        }

        private static void AssertPartialFootFramesRejected(object controller, object grounding, AnimationClip clip)
        {
            Type sampleType = typeof(FBXVmdPipeline).Assembly.GetType("Fbx2Vmd.FBXImporter.HumanoidFootContactSample", true);
            object Sample(Quaternion? left, Quaternion? right) => Activator.CreateInstance(sampleType, Flags, null,
                new object[] { Vector3.zero, Vector3.forward, Vector3.right, Vector3.one, null, left, right }, null);
            Action<float> evaluate = time => Invoke(controller, "EvaluateEditorContactReference", time);
            foreach (object[] pair in new[] {
                new[] { Sample(Quaternion.identity, null), Sample(Quaternion.identity, null) },
                new[] { Sample(null, Quaternion.identity), Sample(null, Quaternion.identity) },
                new[] { Sample(Quaternion.identity, Quaternion.identity), Sample(null, null) } })
            {
                Array samples = Array.CreateInstance(sampleType, 2);
                samples.SetValue(pair[0], 0);
                samples.SetValue(pair[1], 1);
                Assert.That(Invoke(grounding, "TryPrepare", samples, 1f, clip, evaluate, null), Is.False,
                    "한쪽 발 또는 일부 시각의 회전 정보 누락을 기존 경로로 숨기면 안 됨");
            }
        }

        private static void AssertStatus(object controller, string expected) =>
            Assert.That(Property(controller, "LastGroundingStatus").ToString(), Is.EqualTo(expected));

        // 지지 접촉 게이트(§9.5) 도입 후 완전 지지 부유가 남은 프레임은 Applied가 아니라
        // 정직하게 Fallback으로 하강해야 함. Fallback이면 거절 사유가 실제로 접촉 오차
        // 임계 초과인지 함께 검증해 게이트가 측정과 분리되지 않았음을 확인함.
        private static void AssertAppliedOrContactGateRejected(object controller, object grounding)
        {
            string status = Property(controller, "LastGroundingStatus").ToString();
            object gate = Property(controller, "LastGroundingGate");
            Assert.That(Field(gate, "evaluation_stage"), Is.EqualTo("gate"));
            Assert.That(Field(gate, "measured"), Is.True);
            object left = Field(gate, "left");
            object right = Field(gate, "right");
            Assert.That((int)Field(left, "supported_contact_count") +
                (int)Field(right, "supported_contact_count"),
                Is.EqualTo((int)Field(gate, "supported_contact_count")));
            Assert.That(Mathf.Max((float)Field(left, "supported_contact_error_m"),
                (float)Field(right, "supported_contact_error_m")),
                Is.EqualTo((float)Field(gate, "supported_contact_error_m")).Within(0.000001f),
                "발별 후보 자세 측정과 기존 게이트 입력이 일치해야 함");
            if (status == "Applied") return;
            Assert.That(status, Is.EqualTo("Fallback"));
            float humanScale = (float)Field(grounding, "_humanScale");
            Assert.That((float)Property(grounding, "MaximumSupportedContactError"),
                Is.GreaterThan(humanScale * 0.005f),
                "Fallback의 원인이 완전 지지 접촉 오차 초과가 아니면 다른 결함임");
        }

        private static void AssertPose(Transform[] bones, Vector3[] positions, Quaternion[] rotations)
        {
            for (int i = 0; i < bones.Length; i++)
            {
                Assert.That(Vector3.Distance(bones[i].position, positions[i]), Is.LessThan(0.00003f), bones[i].name);
                Assert.That(Quaternion.Angle(bones[i].rotation, rotations[i]), Is.LessThan(0.06f), bones[i].name);
            }
        }
    }
}
