using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidForearmDirectionDeadbandRegressionTests
    {
        private const string TargetAssetPath =
            "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
        private const string ClipAssetPath =
            "Assets/Resources/Import_FBX/satisfaction_2.fbx";
        private const string TargetRendererName = "U_Char_2";
        private const float SharpFoldLimitDegrees = 150f;
        // 하완 방향 보정이 접힘에 더해도 되는 수치 오차 범위.
        private const float CorrectionFoldToleranceDegrees = 0.5f;

        private static readonly int[] SampleFrameIndices = { 1326, 1327, 1328 };
        private static readonly int[] HingeVertexIndices = { 17307, 17309, 17310, 17314 };
        private static readonly int[,] HingeTriangles =
        {
            { 2, 1, 0 },
            { 2, 3, 1 }
        };

        [TestCase(0f, false)]
        [TestCase(2f, false)]
        [TestCase(2.001f, true)]
        [TestCase(float.NaN, false)]
        public void Given_ForearmDirectionError_When_ResolvingCorrection_Then_UsesBoundedDeadband(
            float errorDegrees,
            bool expected)
        {
            Assert.That(InvokeShouldApplyForearmCorrection(errorDegrees), Is.EqualTo(expected));
        }

        // 하완 방향 보정은 보정 없는 리타게팅보다 팔꿈치 접힘을 키우면 안 됨.
        // 깊게 굽힌 팔꿈치의 기본 스키닝 접힘 자체는 팔 표면 보정이 맡으므로 여기서는 보정의 몫만 봄.
        [Test]
        public void Given_SensitiveElbowFrames_When_ApplyingDirectionCorrection_Then_DoesNotDeepenFold()
        {
            RequireLocalFixture();
            EnsureHumanoidClipImport();
            GameObject directTarget = InstantiateTarget();
            GameObject correctedTarget = InstantiateTarget();
            object directController = CreateController();
            object correctedController = CreateController();

            try
            {
                Animator directAnimator = RequireHumanoidAnimator(directTarget);
                Animator correctedAnimator = RequireHumanoidAnimator(correctedTarget);
                AnimationClip clip = LoadHumanoidClip();
                GameObject sourceModel = AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath);
                Invoke(directController, "Prepare", directAnimator, clip);
                Invoke(correctedController, "PrepareWithArmDirectionReference",
                    correctedAnimator, clip, sourceModel);
                SkinnedMeshRenderer directRenderer = FindTargetRenderer(directAnimator);
                SkinnedMeshRenderer correctedRenderer = FindTargetRenderer(correctedAnimator);
                var report = new List<string>(SampleFrameIndices.Length);

                foreach (int frameIndex in SampleFrameIndices)
                {
                    float timeSeconds = frameIndex / clip.frameRate;
                    Assert.That((bool)Invoke(directController, "Seek", timeSeconds), Is.True);
                    Assert.That((bool)Invoke(correctedController, "Seek", timeSeconds), Is.True);
                    float directAngle = MeasureFoldAngle(BakeWorldVertices(directRenderer));
                    float correctedAngle = MeasureFoldAngle(BakeWorldVertices(correctedRenderer));
                    report.Add($"{frameIndex}:{directAngle:F3}->{correctedAngle:F3}");
                    Assert.That(correctedAngle,
                        Is.LessThanOrEqualTo(directAngle + CorrectionFoldToleranceDegrees),
                        $"프레임 {frameIndex}의 하완 방향 보정이 팔꿈치 접힘을 키우면 안 됩니다.");
                }

                Debug.Log("[HumanoidForearmDeadband] " + string.Join(",", report));
            }
            finally
            {
                DisposeController(directController);
                DisposeController(correctedController);
                UnityEngine.Object.DestroyImmediate(directTarget);
                UnityEngine.Object.DestroyImmediate(correctedTarget);
            }
        }

        // 재생 경로와 같은 순서(빠른 보정 → 품질 미달 시 강한 보정)로 표면 보정한 최종 메시는 급접힘이 없어야 함.
        [Test]
        public void Given_SensitiveElbowFrames_When_SurfaceCorrected_Then_FinalMeshHasNoSharpFold()
        {
            RequireLocalFixture();
            EnsureHumanoidClipImport();
            GameObject target = InstantiateTarget();
            object controller = CreateController();
            var bakedMesh = new Mesh();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                GameObject sourceModel = AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath);
                Invoke(controller, "PrepareWithArmDirectionReference", animator, clip, sourceModel);
                NativeSkinningArmSurfaceSelection selection = FindHingeSurfaceSelection(animator);
                Assert.That(NativeSkinningSurfaceContractBuilder.TryBuild(
                    selection, out NativeSkinningSurfaceContract contract), Is.True);
                SkinnedMeshRenderer renderer = selection.Renderer;
                var report = new List<string>(SampleFrameIndices.Length);

                foreach (int frameIndex in SampleFrameIndices)
                {
                    Assert.That((bool)Invoke(controller, "Seek", frameIndex / clip.frameRate), Is.True);
                    NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                    Vector3[] baseline = bakedMesh.vertices;
                    IReadOnlyList<Vector3> corrected = CalculatePlaybackSurfaceCorrection(baseline, contract);
                    float baselineAngle = MeasureFoldAngle(baseline);
                    float correctedAngle = MeasureFoldAngle(corrected);
                    report.Add($"{frameIndex}:{baselineAngle:F3}->{correctedAngle:F3}");
                    Assert.That(correctedAngle, Is.LessThan(SharpFoldLimitDegrees),
                        $"프레임 {frameIndex}의 표면 보정 후 팔꿈치에 급접힘이 남으면 안 됩니다.");
                }

                Debug.Log("[HumanoidForearmSurfaceFold] " + string.Join(",", report));
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(bakedMesh);
            }
        }

        private static SkinnedMeshRenderer FindTargetRenderer(Animator animator) =>
            animator.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .Single(candidate => candidate.name == TargetRendererName);

        // 보정 전후 상대 비교에는 표시 공간 정점을 그대로 씀. 이면각은 균일 스케일에 무관함.
        private static Vector3[] BakeWorldVertices(SkinnedMeshRenderer renderer)
        {
            var mesh = new Mesh();
            try
            {
                renderer.BakeMesh(mesh, false);
                return mesh.vertices;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        private static NativeSkinningArmSurfaceSelection FindHingeSurfaceSelection(Animator animator)
        {
            NativeSkinningArmSurfaceSelection selection = NativeSkinningArmSurfaceSelector
                .FindAll(animator)
                .FirstOrDefault(candidate =>
                    candidate.Renderer.name == TargetRendererName &&
                    HingeVertexIndices.All(candidate.EvaluatedVertexIndices.Contains));
            Assert.That(selection, Is.Not.Null, "팔꿈치 회귀 정점을 포함한 팔 표면 선택이 필요합니다.");
            return selection;
        }

        // 재생 전처리(TryCalculateValidatedSurfaceCorrection)와 같은 빠른→강한 순서를 따름.
        // 재생의 실패 프레임 구제 단계는 거치지 않으므로 이 판정이 재생보다 엄격함.
        private static IReadOnlyList<Vector3> CalculatePlaybackSurfaceCorrection(
            Vector3[] baseline, NativeSkinningSurfaceContract contract)
        {
            Assert.That(NativeSkinningSurfaceCorrectionCalculator.TryCalculateFastValidatedFrame(
                baseline, contract, out NativeSkinningSurfaceCorrectionResult result), Is.True);
            if (!NativeSkinningSurfaceCorrectionCalculator.IsWithinFastQuality(result, contract))
            {
                Assert.That(NativeSkinningSurfaceCorrectionCalculator.TryCalculateStrongValidatedFrame(
                    baseline, contract, out result), Is.True);
            }
            Assert.That(NativeSkinningSurfaceCorrectionCalculator.IsWithinStrongQuality(result, contract), Is.True,
                "팔꿈치 표면 보정이 재생 품질 계약을 통과해야 합니다.");
            return result.CorrectedVertices;
        }

        private static bool InvokeShouldApplyForearmCorrection(float errorDegrees)
        {
            Type policyType = typeof(FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.HumanoidArmDirectionCorrectionPolicy",
                throwOnError: false);
            Assert.That(policyType, Is.Not.Null,
                "작은 하완 방향 오차를 보존하는 모델 중립 정책이 필요합니다.");
            MethodInfo method = policyType.GetMethod(
                "ShouldApplyForearmCorrection",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            return (bool)method.Invoke(null, new object[] { errorDegrees });
        }

        private static float MeasureFoldAngle(IReadOnlyList<Vector3> meshVertices)
        {
            Vector3[] vertices = HingeVertexIndices
                .Select(index => meshVertices[index])
                .ToArray();
            Vector3 firstNormal = CalculateFaceNormal(vertices, 0);
            Vector3 secondNormal = CalculateFaceNormal(vertices, 1);
            return Vector3.Angle(firstNormal, secondNormal);
        }

        private static Vector3 CalculateFaceNormal(IReadOnlyList<Vector3> vertices, int faceIndex)
        {
            Vector3 first = vertices[HingeTriangles[faceIndex, 0]];
            Vector3 second = vertices[HingeTriangles[faceIndex, 1]];
            Vector3 third = vertices[HingeTriangles[faceIndex, 2]];
            Vector3 normal = Vector3.Cross(second - first, third - first);
            Assert.That(normal.sqrMagnitude, Is.GreaterThan(0.0000000000000001f),
                "팔꿈치 회귀 정점의 삼각형 면적이 퇴화하면 안 됩니다.");
            return normal / Mathf.Sqrt(normal.sqrMagnitude);
        }

        private static void RequireLocalFixture()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath) == null)
            {
                Assert.Ignore($"로컬 FBX fixture를 찾을 수 없습니다: {ClipAssetPath}");
            }
        }

        private static void EnsureHumanoidClipImport()
        {
            Type configuratorType = typeof(FbxEditorFeatureWiring).Assembly.GetType(
                "FbxMotion.FBXImporter.EditorHumanoidClipImportConfigurator",
                throwOnError: false);
            MethodInfo method = configuratorType?.GetMethod(
                "EnsureHumanoid",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            method.Invoke(null, new object[] { ClipAssetPath });
        }

        private static GameObject InstantiateTarget()
        {
            GameObject asset = AssetDatabase.LoadAssetAtPath<GameObject>(TargetAssetPath);
            Assert.That(asset, Is.Not.Null, $"대상 모델을 찾을 수 없습니다: {TargetAssetPath}");
            GameObject target = UnityEngine.Object.Instantiate(asset);
            target.name = "Forearm Direction Deadband Regression Target";
            target.hideFlags = HideFlags.HideAndDontSave;
            target.SetActive(true);
            return target;
        }

        private static Animator RequireHumanoidAnimator(GameObject target)
        {
            Animator animator = target.GetComponentInChildren<Animator>(true);
            Assert.That(animator, Is.Not.Null);
            Assert.That(animator.avatar, Is.Not.Null);
            Assert.That(animator.avatar.isValid && animator.avatar.isHuman, Is.True);
            return animator;
        }

        private static AnimationClip LoadHumanoidClip()
        {
            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(ClipAssetPath)
                .OfType<AnimationClip>()
                .FirstOrDefault(candidate =>
                    !candidate.name.StartsWith("__", StringComparison.Ordinal) && candidate.humanMotion);
            Assert.That(clip, Is.Not.Null);
            return clip;
        }

        private static object CreateController()
        {
            Type controllerType = typeof(FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter.HumanoidMotionPlaybackController",
                throwOnError: false);
            Assert.That(controllerType, Is.Not.Null);
            return Activator.CreateInstance(controllerType, nonPublic: true);
        }

        private static object Invoke(object target, string methodName, params object[] arguments)
        {
            MethodInfo method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, $"{methodName} 메서드가 필요합니다.");
            return method.Invoke(target, arguments);
        }

        private static void DisposeController(object controller)
        {
            if (controller != null)
            {
                Invoke(controller, "Dispose");
            }
        }
    }
}
