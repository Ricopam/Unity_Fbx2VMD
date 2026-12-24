using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    /// <summary>
    /// 발 IK가 모델의 다리 길이를 지키면서 발을 원본 모션의 위치에 맞추는지 검증함.
    /// </summary>
    public class HumanoidFootIkTests
    {
        private const string ClipAssetPath = "Assets/Resources/Import_FBX/Snake Hip Hop Dance.fbx";
        // 원본이 오른다리를 곧게 편 모션과 두 다리를 곧게 편 모션.
        private const string StraightRightLegClipAssetPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";
        private const string StraightLegsClipAssetPath = "Assets/Resources/Import_FBX/Antenna39 try_006 g.fbx";
        private const string YybAssetPath = "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
        private const string TestPrefabAssetPath = "Assets/_ManualReference/Models/TestModel/testPrefab.prefab";
        private const float LengthTolerance = 0.0001f;
        private static readonly HumanBodyBones[] LegBones =
        {
            HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot
        };

        [TestCase(YybAssetPath)]
        [TestCase(TestPrefabAssetPath)]
        public void Given_DifferentLegProportions_When_PlayingWithFootIk_Then_FeetFollowSourceWithoutStretchingLegs(string modelPath)
        {
            AnimationClip clip = LoadClip();
            GameObject source = Instantiate(ClipAssetPath), target = Instantiate(modelPath);
            try
            {
                Animator sourceAnimator = source.GetComponentInChildren<Animator>(true);
                Animator targetAnimator = target.GetComponentInChildren<Animator>(true);
                Vector3[] modelLegs = LocalPositions(targetAnimator);
                (float stance, float place) withoutIk = AverageFootErrors(
                    sourceAnimator, targetAnimator, clip, new NativeHumanoidAnimationPlayer(), modelLegs, out _);
                (float stance, float place) withIk = AverageFootErrors(
                    sourceAnimator, targetAnimator, clip, new NativeHumanoidAnimationPlayer { UseFootIk = true }, modelLegs, out float lengthChange);

                Debug.Log($"발 IK 실측 {target.name}: 두 발 간격 오차 평균 {withoutIk.stance * 1000f:F1} → {withIk.stance * 1000f:F1}mm, " +
                    $"골반에서 본 두 발 자리 오차 평균 {withoutIk.place * 1000f:F1} → {withIk.place * 1000f:F1}mm, 다리 길이 변화 최대 {lengthChange * 1000f:F3}mm");
                Assert.That(withIk.stance, Is.LessThan(withoutIk.stance * 0.5f), "발 IK를 켜면 두 발의 벌어진 모양이 원본에 두 배 넘게 가까워져야 함");
                Assert.That(withIk.place, Is.LessThan(withoutIk.place * 0.8f), "골반에서 본 두 발의 자리도 원본에 가까워져야 함");
                Assert.That(lengthChange, Is.LessThan(LengthTolerance), "발을 맞추려고 다리를 늘이면 안 됨");
            }
            finally
            {
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(target);
            }
        }

        // 원본이 다리를 곧게 펴 무릎이 뒤로 조금 넘어간 구간. 발 IK는 들어온 무릎이 굽은 쪽으로 다리를 더 굽힘.
        [TestCase(YybAssetPath, StraightRightLegClipAssetPath, 1070, 1112, false)]
        [TestCase(TestPrefabAssetPath, StraightRightLegClipAssetPath, 1070, 1112, false)]
        [TestCase(YybAssetPath, StraightLegsClipAssetPath, 2930, 2946, true)]
        [TestCase(TestPrefabAssetPath, StraightLegsClipAssetPath, 2930, 2946, true)]
        public void Given_SourceKneePassedStraight_When_PlayingWithFootIk_Then_KneeDoesNotBendBackward(
            string modelPath, string clipPath, int firstFrame, int lastFrame, bool isLeftLeg)
        {
            AnimationClip clip = LoadClip(clipPath);
            GameObject target = Instantiate(modelPath);
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                float withoutIk = MinimumKneeForward(
                    animator, clip, new NativeHumanoidAnimationPlayer(), firstFrame, lastFrame, isLeftLeg);
                float withIk = MinimumKneeForward(
                    animator, clip, new NativeHumanoidAnimationPlayer { UseFootIk = true }, firstFrame, lastFrame, isLeftLeg);

                Debug.Log($"무릎 방향 실측 {target.name} {(isLeftLeg ? "왼" : "오른")}다리: 앞으로 나온 거리 최소 {withoutIk * 1000f:F0} → {withIk * 1000f:F0}mm (음수면 뒤로 꺾임)");
                Assert.That(withoutIk, Is.LessThan(0f), "시험 구간의 원본 무릎이 뒤로 넘어가 있어야 함");
                Assert.That(withIk, Is.GreaterThan(0f), "발 IK가 무릎을 뒤로 꺾으면 안 됨");
            }
            finally { Object.DestroyImmediate(target); }
        }

        // 뒤의 둘은 프리셋으로 모델을 돌리거나 키운 배치.
        [TestCase(YybAssetPath, 0f, 1f)]
        [TestCase(TestPrefabAssetPath, 0f, 1f)]
        [TestCase(YybAssetPath, 90f, 1f)]
        [TestCase(YybAssetPath, 0f, 1.5f)]
        public void Given_SourceKneePassedStraight_When_PlayingWithFootIk_Then_PelvisStaysInPlace(
            string modelPath, float modelYaw, float modelScale)
        {
            // 발 IK에 넣을 무릎을 굽혀 두면 Unity가 무게중심을 맞추려고 골반을 14mm까지 옮기는 구간.
            const int firstFrame = 2930, lastFrame = 2946;
            const float maximumPelvisShift = 0.0005f;
            AnimationClip clip = LoadClip(StraightLegsClipAssetPath);
            GameObject target = Instantiate(modelPath);
            target.transform.rotation = Quaternion.Euler(0f, modelYaw, 0f);
            target.transform.localScale *= modelScale;
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                Vector3[] PelvisPath(NativeHumanoidAnimationPlayer player)
                {
                    using (player)
                    {
                        player.Initialize(animator, clip);
                        var path = new Vector3[lastFrame - firstFrame + 1];
                        for (int i = 0; i < path.Length; i++)
                        {
                            player.EvaluateAt((firstFrame + i) / clip.frameRate);
                            path[i] = hips.position;
                        }
                        return path;
                    }
                }
                Vector3[] withoutIk = PelvisPath(new NativeHumanoidAnimationPlayer());
                Vector3[] withIk = PelvisPath(new NativeHumanoidAnimationPlayer { UseFootIk = true });
                float shift = 0f;
                for (int i = 0; i < withIk.Length; i++) shift = Mathf.Max(shift, Vector3.Distance(withIk[i], withoutIk[i]));
                Debug.Log($"골반 자리 실측 {target.name}(회전 {modelYaw}도, 크기 {modelScale}배): 발 IK로 옮겨진 거리 최대 {shift * 1000f:F2}mm");
                Assert.That(shift, Is.LessThan(maximumPelvisShift), "발 IK는 다리만 움직여야 함");
            }
            finally { Object.DestroyImmediate(target); }
        }

        [TestCase(YybAssetPath)]
        [TestCase(TestPrefabAssetPath)]
        public void Given_LegStretchedBeforePlayback_When_PlayingWithFootIk_Then_UsesModelLegLength(string modelPath)
        {
            // 다른 재생이 다리를 늘여 둔 채 끝났어도 그 길이를 기준으로 삼지 않아야 함.
            GameObject target = Instantiate(modelPath);
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                Vector3[] modelLegs = LocalPositions(animator);
                foreach (HumanBodyBones bone in LegBones) animator.GetBoneTransform(bone).localPosition *= 1.05f;
                using (var player = new NativeHumanoidAnimationPlayer { UseFootIk = true })
                {
                    player.Initialize(animator, LoadClip());
                    player.EvaluateAt(3f);
                    Assert.That(MaximumChange(animator, modelLegs), Is.LessThan(LengthTolerance));
                }
            }
            finally { Object.DestroyImmediate(target); }
        }

        [Test]
        public void Given_ModelPlayedAnotherMotion_When_PlayingWithFootIk_Then_MatchesFreshModel()
        {
            // 앱은 캐릭터 하나로 모션을 바꿔 가며 재생하므로, 앞 재생이 남긴 것이 다음 재생의 다리를 바꾸면 안 됨.
            const float sampleTime = 3f;
            AnimationClip clip = LoadClip(), previousClip = LoadClip(StraightLegsClipAssetPath);
            GameObject fresh = Instantiate(YybAssetPath), reused = Instantiate(YybAssetPath);
            try
            {
                Animator freshAnimator = fresh.GetComponentInChildren<Animator>(true);
                Animator reusedAnimator = reused.GetComponentInChildren<Animator>(true);
                using (var freshPlayer = new NativeHumanoidAnimationPlayer { UseFootIk = true })
                using (var reusedPlayer = new NativeHumanoidAnimationPlayer { UseFootIk = true })
                {
                    reusedPlayer.Initialize(reusedAnimator, previousClip);
                    reusedPlayer.EvaluateAt(sampleTime);
                    reusedPlayer.Initialize(reusedAnimator, clip);
                    reusedPlayer.EvaluateAt(sampleTime);
                    freshPlayer.Initialize(freshAnimator, clip);
                    freshPlayer.EvaluateAt(sampleTime);
                    foreach (HumanBodyBones bone in LegBones)
                        Assert.That(Vector3.Distance(FromHips(reusedAnimator, bone), FromHips(freshAnimator, bone)), Is.LessThan(LengthTolerance), $"{bone}");
                }
            }
            finally
            {
                Object.DestroyImmediate(fresh);
                Object.DestroyImmediate(reused);
            }
        }

        [Test]
        public void Given_FootIkRequested_When_OnlyInitializing_Then_ModelKeepsCurrentPose()
        {
            // 재생 준비는 모델이 대기 자세일 때 밑창 표본을 고르므로, 첫 평가 전에 자세가 바뀌면 몸 높이 보정이 달라짐.
            GameObject target = Instantiate(YybAssetPath);
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                Vector3 stance = Stance(animator);
                using (var player = new NativeHumanoidAnimationPlayer { UseFootIk = true })
                {
                    player.Initialize(animator, LoadClip());
                    Assert.That(Vector3.Distance(Stance(animator), stance), Is.LessThan(LengthTolerance), "초기화만으로 모델이 움직이면 안 됨");
                    player.EvaluateAt(0f);
                    Assert.That(player.IsFootIkEnabled, Is.True, "첫 평가부터 발 IK가 적용되어야 함");
                }
            }
            finally { Object.DestroyImmediate(target); }
        }

        [Test]
        public void Given_ClipWithoutFootGoals_When_RequestingFootIk_Then_KeepsMusclePose()
        {
            // 목표가 없는 클립에 발 IK를 켜면 두 발이 몸 한가운데 한 점으로 모임.
            const float sampleTime = 3f;
            AnimationClip muscleOnly = Object.Instantiate(LoadClip());
            GameObject target = Instantiate(YybAssetPath);
            try
            {
                foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(muscleOnly))
                    if (binding.propertyName.StartsWith("LeftFoot") || binding.propertyName.StartsWith("RightFoot"))
                        AnimationUtility.SetEditorCurve(muscleOnly, binding, null);
                Animator animator = target.GetComponentInChildren<Animator>(true);
                using (var player = new NativeHumanoidAnimationPlayer())
                {
                    player.Initialize(animator, muscleOnly);
                    player.EvaluateAt(sampleTime);
                    Vector3 stance = Stance(animator);
                    player.UseFootIk = true;
                    player.Initialize(animator, muscleOnly);
                    player.EvaluateAt(sampleTime);
                    Assert.That(Vector3.Distance(Stance(animator), stance), Is.LessThan(LengthTolerance));
                    Assert.That(player.IsFootIkEnabled, Is.False);
                }
            }
            finally
            {
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(muscleOnly);
            }
        }

        [Test]
        public void Given_FootIkSwitch_When_PreparingPlayback_Then_DefaultIsOnAndPoseCacheIsSeparate()
        {
            (string identity, Vector3 stance) byDefault = PlayWithController(new HumanoidMotionPlaybackController());
            (string identity, Vector3 stance) switchedOff = PlayWithController(new HumanoidMotionPlaybackController { UseFootIk = false });
            Assert.That(Vector3.Distance(byDefault.stance, switchedOff.stance), Is.GreaterThan(0.01f), "따로 설정하지 않아도 발 IK가 적용되어야 함");
            Assert.That(byDefault.identity, Is.Not.EqualTo(switchedOff.identity), "다리 자세가 다르면 표면 보정 캐시를 나눠 써야 함");
        }

        private static (string identity, Vector3 stance) PlayWithController(HumanoidMotionPlaybackController controller)
        {
            const float sampleTime = 3f;
            GameObject target = Instantiate(YybAssetPath);
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                controller.Prepare(animator, LoadClip());
                controller.Seek(sampleTime);
                return (controller.GetNativePoseCacheIdentity(), Stance(animator));
            }
            finally
            {
                controller.Dispose();
                Object.DestroyImmediate(target);
            }
        }

        // 체형 배율을 곱한 원본과 견줘 두 발의 벌어진 모양(stance)과 골반에서 본 두 발의 수평 자리(place)가 다른 정도(m)의 평균,
        // 재생 중 다리 길이 변화의 최댓값을 잼.
        private static (float stance, float place) AverageFootErrors(Animator source, Animator target, AnimationClip clip,
            NativeHumanoidAnimationPlayer targetPlayer, Vector3[] modelLegs, out float lengthChange)
        {
            const int frameStep = 10;
            float bodyScale = target.humanScale / source.humanScale, stance = 0f, place = 0f;
            int samples = 0;
            lengthChange = 0f;
            using (var sourcePlayer = new NativeHumanoidAnimationPlayer())
            using (targetPlayer)
            {
                sourcePlayer.Initialize(source, clip);
                targetPlayer.Initialize(target, clip);
                for (float time = 0f; time <= clip.length; time += frameStep / clip.frameRate)
                {
                    sourcePlayer.EvaluateAt(time);
                    targetPlayer.EvaluateAt(time);
                    stance += Vector3.Distance(Stance(target), Stance(source) * bodyScale);
                    place += Vector3.ProjectOnPlane(FeetCenter(target) - FeetCenter(source) * bodyScale, Vector3.up).magnitude;
                    samples++;
                    lengthChange = Mathf.Max(lengthChange, MaximumChange(target, modelLegs));
                }
            }
            return (stance / samples, place / samples);
        }

        // 무릎이 골반 관절과 발목을 이은 선에서 발끝 쪽으로 나온 거리(m)의 최솟값. 음수면 무릎이 뒤로 꺾인 것임.
        private static float MinimumKneeForward(Animator animator, AnimationClip clip, NativeHumanoidAnimationPlayer player,
            int firstFrame, int lastFrame, bool isLeftLeg)
        {
            Vector3 PositionOf(HumanBodyBones bone) => animator.GetBoneTransform(bone).position;
            HumanBodyBones upperLeg = isLeftLeg ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg;
            HumanBodyBones lowerLeg = isLeftLeg ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg;
            HumanBodyBones foot = isLeftLeg ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot;
            HumanBodyBones toe = isLeftLeg ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes;
            float minimum = float.PositiveInfinity;
            using (player)
            {
                player.Initialize(animator, clip);
                for (int frame = firstFrame; frame <= lastFrame; frame++)
                {
                    player.EvaluateAt(frame / clip.frameRate);
                    Vector3 hip = PositionOf(upperLeg), ankle = PositionOf(foot);
                    Vector3 leg = ankle - hip;
                    Vector3 toes = Vector3.ProjectOnPlane(PositionOf(toe) - ankle, leg).normalized;
                    minimum = Mathf.Min(minimum, Vector3.Dot(PositionOf(lowerLeg) - hip, toes));
                }
            }
            return minimum;
        }

        // 왼발목에서 본 오른발목의 위치.
        private static Vector3 Stance(Animator animator) =>
            animator.GetBoneTransform(HumanBodyBones.RightFoot).position - animator.GetBoneTransform(HumanBodyBones.LeftFoot).position;

        // 골반에서 본 두 발목의 가운데.
        private static Vector3 FeetCenter(Animator animator) =>
            (FromHips(animator, HumanBodyBones.LeftFoot) + FromHips(animator, HumanBodyBones.RightFoot)) * 0.5f;

        private static Vector3 FromHips(Animator animator, HumanBodyBones bone) =>
            animator.GetBoneTransform(bone).position - animator.GetBoneTransform(HumanBodyBones.Hips).position;

        private static Vector3[] LocalPositions(Animator animator) =>
            System.Array.ConvertAll(LegBones, bone => animator.GetBoneTransform(bone).localPosition);

        private static float MaximumChange(Animator animator, Vector3[] modelLegs)
        {
            float change = 0f;
            Vector3[] current = LocalPositions(animator);
            for (int i = 0; i < current.Length; i++) change = Mathf.Max(change, Vector3.Distance(current[i], modelLegs[i]));
            return change;
        }

        private static GameObject Instantiate(string assetPath)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (asset == null) Assert.Ignore($"로컬 모델이 없는 환경에서는 생략함: {assetPath}");
            GameObject instance = Object.Instantiate(asset);
            instance.hideFlags = HideFlags.HideAndDontSave;
            instance.SetActive(true);
            return instance;
        }

        private static AnimationClip LoadClip(string assetPath = ClipAssetPath)
        {
            foreach (Object asset in AssetDatabase.LoadAllAssetsAtPath(assetPath))
                if (asset is AnimationClip clip && !clip.name.StartsWith("__") && clip.humanMotion) return clip;
            Assert.Ignore($"테스트 모션 FBX가 없음: {assetPath}");
            return null;
        }
    }
}
