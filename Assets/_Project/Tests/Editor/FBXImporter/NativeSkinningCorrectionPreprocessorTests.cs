using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class NativeSkinningCorrectionPreprocessorTests
    {
        private const string TargetAssetPath =
            "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
        private const string ClipAssetPath =
            "Assets/Resources/Import_FBX/satisfaction_2.fbx";
        private const int FixtureSleeveVertexIndex = 17178;
        private const int CounterexampleFrame = 4476;
        private HistoricalHumanoidClipFixture _historicalClip;

        [OneTimeSetUp]
        public void CreateHistoricalHumanoidClipFixture()
        {
            _historicalClip = new HistoricalHumanoidClipFixture();
        }

        [OneTimeTearDown]
        public void DeleteHistoricalHumanoidClipFixture()
        {
            _historicalClip?.Dispose();
        }

        [Test]
        public void Given_OneValidatedFrame_When_Preprocessing_Then_BuildsApplicableSparseCache()
        {
            GameObject target = InstantiateTarget();
            object controller = CreateController();
            var bakedMesh = new Mesh();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = _historicalClip.LoadHumanoidClip();
                object selection = FindFixtureSelection(animator);
                object contract = BuildSurfaceContract(selection);
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    selection,
                    "Renderer");
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(_historicalClip.ClipAssetPath));
                Assert.That(
                    (bool)Invoke(controller, "Seek", CounterexampleFrame / clip.frameRate),
                    Is.True);
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                Vector3[] baselineVertices = bakedMesh.vertices;

                Type contractType = contract.GetType();
                Array contracts = Array.CreateInstance(contractType, 1);
                contracts.SetValue(contract, 0);
                Type preprocessorType = RequireProductType(
                    "NativeSkinningCorrectionPreprocessor");
                MethodInfo buildMethod = preprocessorType.GetMethod(
                    "TryBuild",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.That(buildMethod, Is.Not.Null);
                Func<int, SkinnedMeshRenderer, Vector3[]> frameReader =
                    (_, requestedRenderer) =>
                    {
                        Assert.That(requestedRenderer, Is.SameAs(renderer));
                        return baselineVertices.ToArray();
                    };
                object[] arguments = { 1, contracts, frameReader, null, null };

                Assert.That((bool)buildMethod.Invoke(null, arguments), Is.True);
                object result = arguments[4];
                Assert.That(result, Is.Not.Null);
                Assert.That(ReadProperty<int>(result, "FrameCount"), Is.EqualTo(1));
                Assert.That(ReadProperty<int>(result, "CorrectedFrameCount"), Is.EqualTo(1));
                Assert.That(ReadProperty<int>(result, "FallbackFrameCount"), Is.EqualTo(1));
                Assert.That(ReadProperty<int>(result, "CorrectionEntryCount"), Is.EqualTo(74));
                Array rendererCorrections = ReadProperty<Array>(
                    result,
                    "RendererCorrections");
                Assert.That(rendererCorrections.Length, Is.EqualTo(1));
                object rendererCorrection = rendererCorrections.GetValue(0);
                Assert.That(
                    ReadProperty<SkinnedMeshRenderer>(rendererCorrection, "Renderer"),
                    Is.SameAs(renderer));
                object cache = ReadProperty<object>(rendererCorrection, "Cache");
                var correctedVertices = baselineVertices.ToList();
                object[] applyArguments = { 0, correctedVertices, 0 };
                Assert.That((bool)Invoke(cache, "TryApply", applyArguments), Is.True);
                Assert.That(applyArguments[2], Is.EqualTo(74));
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(bakedMesh);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [TestCase(1327, false)]
        [TestCase(1400, true)]
        public void Given_CollapseFrame_When_Preprocessing_Then_PreservesValidatedSurfaceAndVolume(
            int frame, bool hasSafeVolume)
        {
            GameObject target = InstantiateTarget();
            object controller = CreateController();
            var bakedMesh = new Mesh();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = _historicalClip.LoadHumanoidClip();
                object selection = FindFixtureSelection(animator);
                object contract = BuildSurfaceContract(selection);
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    selection,
                    "Renderer");
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(_historicalClip.ClipAssetPath));
                Assert.That(
                    (bool)Invoke(controller, "Seek", frame / clip.frameRate),
                    Is.True);
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                Vector3[] baselineVertices = bakedMesh.vertices;
                Array contracts = CreateContractArray(contract);
                var surfaceContract = (NativeSkinningSurfaceContract)contract;
                Assert.That(NativeSkinningSurfaceCorrectionCalculator.TryCalculateFastValidatedFrame(
                    baselineVertices, surfaceContract, out var surface), Is.True);
                if (!NativeSkinningSurfaceCorrectionCalculator.IsWithinFastQuality(surface, surfaceContract))
                    Assert.That(NativeSkinningSurfaceCorrectionCalculator.TryCalculateStrongValidatedFrame(
                        baselineVertices, surfaceContract, out surface), Is.True);
                Assert.That(surface.UsedRestShapeRecovery, Is.True);
                Assert.That(NativeSkinningBoneTransformSampler.TrySample(renderer, out var matrices), Is.True);
                Assert.That(NativeSkinningDualQuaternionVertexCalculator.TryBuildTransforms(
                    matrices, out var transforms), Is.True);
                Assert.That(NativeSkinningDualQuaternionBlendContractBuilder.TryBuild(
                    renderer.sharedMesh.boneWeights, surfaceContract, out var blendContract), Is.True);
                Assert.That(NativeSkinningDualQuaternionBlendCalculator.TryCalculateWithPreparedTransforms(
                    surface.CorrectedVertices, renderer.sharedMesh.vertices, transforms,
                    blendContract, out var volume, baselineVertices), Is.True);
                Assert.That(volume.Blend > 0f, Is.EqualTo(hasSafeVolume),
                    "체적 보정은 원본 기준 품질을 통과하는 후보가 있을 때만 유지해야 합니다.");
                Assert.That(NativeSkinningSurfaceCorrectionCalculator.IsCorrectedFrameWithinStrongQuality(
                    baselineVertices, volume.BlendedVertices, surfaceContract), Is.True);
                Func<int, SkinnedMeshRenderer, Vector3[]> frameReader =
                    (_, requestedRenderer) =>
                    {
                        Assert.That(requestedRenderer, Is.SameAs(renderer));
                        return baselineVertices.ToArray();
                    };

                MethodInfo buildMethod = RequireProductType(
                        "NativeSkinningCorrectionPreprocessor")
                    .GetMethod(
                        "TryBuild",
                        BindingFlags.Static | BindingFlags.Public |
                        BindingFlags.NonPublic);
                object[] arguments = { 1, contracts, frameReader, null, null };

                Assert.That((bool)buildMethod.Invoke(null, arguments), Is.True);
                object result = arguments[4];
                object rendererCorrection = ReadProperty<Array>(
                    result,
                    "RendererCorrections").GetValue(0);
                object cache = ReadProperty<object>(rendererCorrection, "Cache");
                var correctedVertices = baselineVertices.ToList();
                object[] applyArguments = { 0, correctedVertices, 0 };

                Assert.That((bool)Invoke(cache, "TryApply", applyArguments), Is.True);
                int appliedCorrectionCount = (int)applyArguments[2];
                float maximumVolumeDifference = Enumerable.Range(0, baselineVertices.Length)
                    .Max(index => Vector3.Distance(correctedVertices[index], volume.BlendedVertices[index]));
                Assert.That(maximumVolumeDifference, Is.LessThan(0.0000001f),
                    "원본 기준 품질을 통과한 체적 보정을 캐시에서 보존해야 합니다.");
                float maximumSurfaceDifference = Enumerable.Range(0, baselineVertices.Length).Max(index =>
                    Vector3.Distance(correctedVertices[index], surface.CorrectedVertices[index]));
                Assert.That(maximumSurfaceDifference > 0.000001f, Is.EqualTo(hasSafeVolume),
                    "안전한 체적 보정이 없을 때만 표면 결과를 유지해야 합니다.");
                Assert.That(appliedCorrectionCount, Is.GreaterThan(hasSafeVolume ? 100 : 0));
                float maximumDisplacement = Enumerable.Range(0, baselineVertices.Length)
                    .Max(index => Vector3.Distance(
                        baselineVertices[index],
                        correctedVertices[index]));
                Assert.That(maximumDisplacement, Is.GreaterThan(0.0002f));
                TestContext.WriteLine(
                    $"frame={frame}, entries={appliedCorrectionCount}, " +
                    $"maxDisplacementMm={maximumDisplacement * 1000f:F6}");
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(bakedMesh);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_TwoFrames_When_ProcessingIncrementally_Then_ExposesOnlyCompletedCache()
        {
            GameObject target = InstantiateTarget();
            object controller = CreateController();
            var bakedMesh = new Mesh();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = _historicalClip.LoadHumanoidClip();
                object selection = FindFixtureSelection(animator);
                object contract = BuildSurfaceContract(selection);
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    selection,
                    "Renderer");
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(_historicalClip.ClipAssetPath));
                Assert.That(
                    (bool)Invoke(controller, "Seek", CounterexampleFrame / clip.frameRate),
                    Is.True);
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                Vector3[] baselineVertices = bakedMesh.vertices;
                Array contracts = CreateContractArray(contract);
                Func<int, SkinnedMeshRenderer, Vector3[]> frameReader =
                    (_, requestedRenderer) =>
                    {
                        Assert.That(requestedRenderer, Is.SameAs(renderer));
                        return baselineVertices.ToArray();
                    };
                MethodInfo createMethod = RequireProductType(
                        "NativeSkinningCorrectionPreprocessor")
                    .GetMethod(
                        "TryCreateSession",
                        BindingFlags.Static | BindingFlags.Public |
                        BindingFlags.NonPublic);
                Assert.That(createMethod, Is.Not.Null);
                object[] createArguments =
                {
                    2,
                    contracts,
                    frameReader,
                    null,
                    null
                };

                Assert.That((bool)createMethod.Invoke(null, createArguments), Is.True);
                object session = createArguments[4];
                Assert.That(session, Is.Not.Null);
                Assert.That(ReadProperty<int>(session, "ProcessedFrameCount"), Is.Zero);
                Assert.That(ReadProperty<bool>(session, "IsComplete"), Is.False);
                Assert.That(ReadProperty<object>(session, "Result"), Is.Null);

                Assert.That((bool)Invoke(session, "TryProcessNextFrame"), Is.True);
                Assert.That(ReadProperty<int>(session, "ProcessedFrameCount"), Is.EqualTo(1));
                Assert.That(ReadProperty<bool>(session, "IsComplete"), Is.False);
                Assert.That(ReadProperty<object>(session, "Result"), Is.Null,
                    "완료 전 부분 캐시가 외부에 노출되면 안 됩니다.");

                Assert.That((bool)Invoke(session, "TryProcessNextFrame"), Is.True);
                Assert.That(ReadProperty<int>(session, "ProcessedFrameCount"), Is.EqualTo(2));
                Assert.That(ReadProperty<bool>(session, "IsComplete"), Is.True);
                object result = ReadProperty<object>(session, "Result");
                Assert.That(result, Is.Not.Null);
                Assert.That(ReadProperty<int>(result, "CorrectedFrameCount"), Is.EqualTo(2));
                Assert.That(ReadProperty<int>(result, "CorrectionEntryCount"), Is.EqualTo(148));
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(bakedMesh);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_InvalidFrameVertices_When_Processing_Then_FaultsWithoutResult()
        {
            GameObject target = InstantiateTarget();

            try
            {
                object contract = BuildSurfaceContract(
                    FindFixtureSelection(RequireHumanoidAnimator(target)));
                Array contracts = CreateContractArray(contract);
                Func<int, SkinnedMeshRenderer, Vector3[]> invalidReader =
                    (_, _) => Array.Empty<Vector3>();
                object session = CreateSession(1, contracts, invalidReader);

                Assert.That((bool)Invoke(session, "TryProcessNextFrame"), Is.False);
                Assert.That(ReadProperty<bool>(session, "IsFaulted"), Is.True);
                Assert.That(ReadProperty<bool>(session, "IsComplete"), Is.False);
                Assert.That(ReadProperty<object>(session, "Result"), Is.Null);
                Assert.That(
                    ReadProperty<string>(session, "FailureMessage"),
                    Does.Contain("정점 수"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        // 복구 불가능한 프레임은 강한 풀이의 재시도 단계를 전부 거쳐 약 140초가 걸림(기본 제한 180초에 근접).
        [Timeout(600000)]
        public void Given_FrameFailingQuality_When_Processing_Then_SkipsOnlyThatFrameAndCompletes()
        {
            // 한 프레임이 품질 기준을 못 넘어도 클립 전체를 막지 않고 그 프레임만 보정 없이 넘김.
            GameObject target = InstantiateTarget();
            var bakedMesh = new Mesh();

            try
            {
                object selection = FindFixtureSelection(RequireHumanoidAnimator(target));
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(selection, "Renderer");
                Array contracts = CreateContractArray(BuildSurfaceContract(selection));
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                Vector3[] restVertices = bakedMesh.vertices;
                // 정점을 고정 난수로 크게 흔들어 날카로운 접힘을 대량으로 만들어 보정이 기준을 넘지 못하게 함.
                var random = new System.Random(7);
                Vector3[] foldedVertices = restVertices.Select(vertex => vertex + new Vector3(
                    (float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f,
                    (float)random.NextDouble() - 0.5f) * 0.2f).ToArray();
                Func<int, SkinnedMeshRenderer, Vector3[]> frameReader =
                    (frameIndex, _) => (frameIndex == 1 ? foldedVertices : restVertices).ToArray();
                object session = CreateSession(2, contracts, frameReader);

                Assert.That((bool)Invoke(session, "TryProcessNextFrame"), Is.True);
                Assert.That((bool)Invoke(session, "TryProcessNextFrame"), Is.True,
                    ReadProperty<string>(session, "FailureMessage"));

                Assert.That(ReadProperty<bool>(session, "IsComplete"), Is.True);
                object result = ReadProperty<object>(session, "Result");
                Assert.That(ReadProperty<int>(result, "FrameCount"), Is.EqualTo(2));
                Assert.That(ReadProperty<int>(result, "CollectedFailureCount"), Is.EqualTo(1));
                var reasons = (System.Collections.Generic.List<string>)session.GetType()
                    .GetField("_collectedFailures", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(session);
                Assert.That(reasons.Single(), Does.Contain("frame 1").And.Contain("품질"),
                    "본 자세 오류가 아니라 품질 기준 실패로 건너뛰어야 합니다.");
                foreach (object correction in ReadProperty<Array>(result, "RendererCorrections"))
                {
                    var cache = ReadProperty<NativeSkinningCorrectionCache>(correction, "Cache");
                    Vector3[] skipped = foldedVertices.ToArray();
                    Assert.That(cache.TryApply(1, skipped, out int applied), Is.True);
                    Assert.That(applied, Is.Zero, "건너뛴 프레임은 보정 없이 표시해야 합니다.");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bakedMesh);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_ActiveSession_When_Canceling_Then_DoesNotExposeResult()
        {
            GameObject target = InstantiateTarget();

            try
            {
                object contract = BuildSurfaceContract(
                    FindFixtureSelection(RequireHumanoidAnimator(target)));
                Array contracts = CreateContractArray(contract);
                Func<int, SkinnedMeshRenderer, Vector3[]> unusedReader =
                    (_, _) => throw new InvalidOperationException(
                        "취소한 session은 frame reader를 호출하면 안 됩니다.");
                object session = CreateSession(1, contracts, unusedReader);

                Invoke(session, "Cancel");

                Assert.That(ReadProperty<bool>(session, "IsCanceled"), Is.True);
                Assert.That(ReadProperty<bool>(session, "IsFinished"), Is.True);
                Assert.That(ReadProperty<object>(session, "Result"), Is.Null);
                Assert.That((bool)Invoke(session, "TryProcessNextFrame"), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_PreparedFrames_When_ProcessingInParallel_Then_MatchesSequentialResult()
        {
            GameObject target = InstantiateTarget();
            object controller = CreateController();
            var bakedMesh = new Mesh();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                object selection = FindFixtureSelection(animator);
                object contract = BuildSurfaceContract(selection);
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    selection,
                    "Renderer");
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath));
                Assert.That(
                    (bool)Invoke(controller, "Seek", CounterexampleFrame / clip.frameRate),
                    Is.True);
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                Vector3[] baselineVertices = bakedMesh.vertices;
                Array contracts = CreateContractArray(contract);
                Func<int, SkinnedMeshRenderer, Vector3[]> frameReader =
                    (_, _) => baselineVertices.ToArray();

                // 순차 기준 세션 — 같은 정점으로 두 프레임을 처리한다.
                object sequential = CreateSession(2, contracts, frameReader);
                Assert.That((bool)Invoke(sequential, "TryProcessNextFrame"), Is.True);
                Assert.That((bool)Invoke(sequential, "TryProcessNextFrame"), Is.True);
                Assert.That(ReadProperty<bool>(sequential, "IsComplete"), Is.True);
                object sequentialResult = ReadProperty<object>(sequential, "Result");

                // 병렬 세션용 스냅샷(정점 + 스키닝 행렬)을 리플렉션으로 미리 표본화한다.
                Matrix4x4[] skinningMatrices = SampleSkinningMatrices(renderer);
                Type preparedType = RequireProductType(
                    "NativeSkinningPreparedFrame");
                Type vertexDictionaryType = typeof(
                        System.Collections.Generic.Dictionary<,>)
                    .MakeGenericType(
                        typeof(SkinnedMeshRenderer),
                        typeof(Vector3[]));
                Type matrixDictionaryType = typeof(
                        System.Collections.Generic.Dictionary<,>)
                    .MakeGenericType(
                        typeof(SkinnedMeshRenderer),
                        typeof(Matrix4x4[]));
                IList preparedFrames = (IList)Activator.CreateInstance(
                    typeof(System.Collections.Generic.List<>)
                        .MakeGenericType(preparedType));
                for (int index = 0; index < 2; index++)
                {
                    IDictionary vertexDictionary =
                        (IDictionary)Activator.CreateInstance(vertexDictionaryType);
                    vertexDictionary[renderer] = baselineVertices.ToArray();
                    IDictionary matrixDictionary =
                        (IDictionary)Activator.CreateInstance(
                            matrixDictionaryType);
                    matrixDictionary[renderer] = skinningMatrices;
                    preparedFrames.Add(Activator.CreateInstance(
                        preparedType,
                        BindingFlags.Instance |
                        BindingFlags.Public |
                        BindingFlags.NonPublic,
                        null,
                        new object[]
                        {
                            index,
                            vertexDictionary,
                            matrixDictionary
                        },
                        null));
                }

                object parallel = CreateSession(2, contracts, frameReader);
                Assert.That(
                    (bool)Invoke(
                        parallel,
                        "TryProcessPreparedFrames",
                        preparedFrames),
                    Is.True);
                Assert.That(ReadProperty<bool>(parallel, "IsComplete"), Is.True);
                object parallelResult = ReadProperty<object>(parallel, "Result");

                foreach (string property in new[]
                         {
                             "FrameCount",
                             "CorrectedFrameCount",
                             "FallbackFrameCount",
                             "CorrectionEntryCount",
                             "CollectedFailureCount"
                         })
                {
                    Assert.That(
                        ReadProperty<int>(parallelResult, property),
                        Is.EqualTo(
                            ReadProperty<int>(sequentialResult, property)),
                        property);
                }

                Array sequentialCorrections = ReadProperty<Array>(
                    sequentialResult,
                    "RendererCorrections");
                Array parallelCorrections = ReadProperty<Array>(
                    parallelResult,
                    "RendererCorrections");
                Assert.That(
                    parallelCorrections.Length,
                    Is.EqualTo(sequentialCorrections.Length));
                object sequentialCache = ReadProperty<object>(
                    sequentialCorrections.GetValue(0),
                    "Cache");
                object parallelCache = ReadProperty<object>(
                    parallelCorrections.GetValue(0),
                    "Cache");
                var sequentialVertices = baselineVertices.ToList();
                var parallelVertices = baselineVertices.ToList();
                object[] sequentialArguments = { 0, sequentialVertices, 0 };
                object[] parallelArguments = { 0, parallelVertices, 0 };
                Assert.That(
                    (bool)Invoke(sequentialCache, "TryApply", sequentialArguments),
                    Is.True);
                Assert.That(
                    (bool)Invoke(parallelCache, "TryApply", parallelArguments),
                    Is.True);
                Assert.That(parallelArguments[2], Is.EqualTo(sequentialArguments[2]));
                Assert.That(parallelVertices, Is.EqualTo(sequentialVertices));
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(bakedMesh);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_PosedFrame_When_ComputingLbsBaseline_Then_MatchesBakeMesh()
        {
            GameObject target = InstantiateTarget();
            object controller = CreateController();
            var bakedMesh = new Mesh();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                object selection = FindFixtureSelection(animator);
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    selection,
                    "Renderer");
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath));
                Assert.That(
                    (bool)Invoke(controller, "Seek", CounterexampleFrame / clip.frameRate),
                    Is.True);
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                Vector3[] bakedVertices = bakedMesh.vertices;
                Matrix4x4[] skinningMatrices = SampleSkinningMatrices(renderer);

                MethodInfo computeMethod = RequireProductType(
                        "NativeSkinningLinearBlendCalculator")
                    .GetMethod(
                        "TryComputeBaseline",
                        BindingFlags.Static | BindingFlags.Public |
                        BindingFlags.NonPublic);
                Assert.That(computeMethod, Is.Not.Null);
                object[] computeArguments =
                {
                    renderer.sharedMesh.vertices,
                    renderer.sharedMesh.boneWeights,
                    skinningMatrices,
                    new Vector3[bakedVertices.Length]
                };
                Assert.That(
                    (bool)computeMethod.Invoke(null, computeArguments),
                    Is.True);
                Vector3[] lbsVertices = (Vector3[])computeArguments[3];

                MethodInfo deviationMethod = RequireProductType(
                        "NativeSkinningLinearBlendCalculator")
                    .GetMethod(
                        "MaxDeviation",
                        BindingFlags.Static | BindingFlags.Public |
                        BindingFlags.NonPublic);
                float deviation = (float)deviationMethod.Invoke(
                    null,
                    new object[] { lbsVertices, bakedVertices });
                float tolerance = (float)RequireProductType(
                        "NativeSkinningLinearBlendCalculator")
                    .GetField(
                        "BaselineMaxDeviationMeters",
                        BindingFlags.Static | BindingFlags.Public |
                        BindingFlags.NonPublic)
                    .GetValue(null);
                Assert.That(
                    deviation,
                    Is.LessThanOrEqualTo(tolerance),
                    $"LBS-BakeMesh 편차 {deviation:F8}m이 허용치 {tolerance}m를 넘었습니다.");
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(bakedMesh);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_MatricesOnlyPreparedFrame_When_Processing_Then_MatchesBakedResult()
        {
            GameObject target = InstantiateTarget();
            object controller = CreateController();
            var bakedMesh = new Mesh();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                object selection = FindFixtureSelection(animator);
                object contract = BuildSurfaceContract(selection);
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    selection,
                    "Renderer");
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath));
                Assert.That(
                    (bool)Invoke(controller, "Seek", CounterexampleFrame / clip.frameRate),
                    Is.True);
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                Vector3[] baselineVertices = bakedMesh.vertices;
                Matrix4x4[] skinningMatrices = SampleSkinningMatrices(renderer);
                Array contracts = CreateContractArray(contract);
                Func<int, SkinnedMeshRenderer, Vector3[]> frameReader =
                    (_, _) => baselineVertices.ToArray();

                object sequential = CreateSession(1, contracts, frameReader);
                Assert.That(
                    (bool)Invoke(sequential, "TryProcessNextFrame"),
                    Is.True);
                object sequentialResult = ReadProperty<object>(sequential, "Result");

                // 베이스라인 없이 스키닝 행렬만 싣고 처리 — 워커 LBS 경로를 검증한다.
                // 행렬 전용 프레임은 LBS 사용 확정 상태에서만 풀 수 있으므로
                // 실제 캡처 게이트와 같은 전제(verdict=Usable)를 반영한다.
                IList preparedFrames = CreatePreparedFrameList(
                    CreatePreparedFrame(0, renderer, null, skinningMatrices));
                object lbsOnly = CreateSession(1, contracts, frameReader);
                WriteLbsField(
                    lbsOnly,
                    "LbsVerdict",
                    ReadLbsConstant(lbsOnly, "LbsUsable"));
                Assert.That(
                    (bool)Invoke(
                        lbsOnly,
                        "TryProcessPreparedFrames",
                        preparedFrames),
                    Is.True);
                Assert.That(
                    ReadProperty<bool>(lbsOnly, "IsComplete"),
                    Is.True);
                // 행렬 전용 프레임은 자기 자신과 비교하는 표결을 하면 안 된다.
                Assert.That(
                    ReadLbsField(lbsOnly, "LbsComparedFrameCount"),
                    Is.EqualTo(0));
                object lbsResult = ReadProperty<object>(lbsOnly, "Result");

                foreach (string property in new[]
                         {
                             "FrameCount",
                             "CorrectedFrameCount",
                             "FallbackFrameCount",
                             "CorrectionEntryCount",
                             "CollectedFailureCount"
                         })
                {
                    Assert.That(
                        ReadProperty<int>(lbsResult, property),
                        Is.EqualTo(
                            ReadProperty<int>(sequentialResult, property)),
                        property);
                }
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(bakedMesh);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_MatricesOnlyFrameBeforeLbsVerified_When_Processing_Then_SessionFaults()
        {
            // 캡처 게이트와 같은 조건 — 미검증 상태의 행렬 전용 프레임은
            // 베이크 없이 풀 수 없으므로 세션이 명시 실패해야 한다.
            GameObject target = InstantiateTarget();
            object controller = CreateController();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                object selection = FindFixtureSelection(animator);
                object contract = BuildSurfaceContract(selection);
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    selection,
                    "Renderer");
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath));
                Assert.That(
                    (bool)Invoke(controller, "Seek", CounterexampleFrame / clip.frameRate),
                    Is.True);
                Matrix4x4[] skinningMatrices = SampleSkinningMatrices(renderer);
                Array contracts = CreateContractArray(contract);
                Func<int, SkinnedMeshRenderer, Vector3[]> unusedReader =
                    (_, _) => throw new InvalidOperationException(
                        "행렬 전용 프레임은 frame reader를 호출하면 안 됩니다.");

                object session = CreateSession(1, contracts, unusedReader);
                IList preparedFrames = CreatePreparedFrameList(
                    CreatePreparedFrame(0, renderer, null, skinningMatrices));
                Assert.That(
                    (bool)Invoke(
                        session,
                        "TryProcessPreparedFrames",
                        preparedFrames),
                    Is.False);
                Assert.That(
                    ReadProperty<bool>(session, "IsFaulted"),
                    Is.True);
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_MatricesOnlyFrameAfterLbsRejected_When_Processing_Then_SessionFaults()
        {
            // 거부 이후 큐에 남은 행렬 전용 프레임은 어긋난 델타를 만들어
            // 결과 캐시를 오염시킨다 — 명시 실패로 재준비(베이크) 경로로 보낸다.
            GameObject target = InstantiateTarget();
            object controller = CreateController();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                object selection = FindFixtureSelection(animator);
                object contract = BuildSurfaceContract(selection);
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    selection,
                    "Renderer");
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath));
                Assert.That(
                    (bool)Invoke(controller, "Seek", CounterexampleFrame / clip.frameRate),
                    Is.True);
                Matrix4x4[] skinningMatrices = SampleSkinningMatrices(renderer);
                Array contracts = CreateContractArray(contract);
                Func<int, SkinnedMeshRenderer, Vector3[]> unusedReader =
                    (_, _) => throw new InvalidOperationException(
                        "행렬 전용 프레임은 frame reader를 호출하면 안 됩니다.");

                object session = CreateSession(1, contracts, unusedReader);
                WriteLbsField(
                    session,
                    "LbsVerdict",
                    ReadLbsConstant(session, "LbsRejected"));
                IList preparedFrames = CreatePreparedFrameList(
                    CreatePreparedFrame(0, renderer, null, skinningMatrices));
                Assert.That(
                    (bool)Invoke(
                        session,
                        "TryProcessPreparedFrames",
                        preparedFrames),
                    Is.False);
                Assert.That(
                    ReadProperty<bool>(session, "IsFaulted"),
                    Is.True);
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_OutOfToleranceBakedBaseline_When_Voting_Then_LbsRejectedAndBakeRequired()
        {
            // 베이크와 LBS가 허용치 이상 어긋나면 거부로 확정되고
            // 이후 캡처 게이트는 다시 베이크를 요구해야 한다.
            GameObject target = InstantiateTarget();
            object controller = CreateController();
            var bakedMesh = new Mesh();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                object selection = FindFixtureSelection(animator);
                object contract = BuildSurfaceContract(selection);
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    selection,
                    "Renderer");
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath));
                Assert.That(
                    (bool)Invoke(controller, "Seek", CounterexampleFrame / clip.frameRate),
                    Is.True);
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                Matrix4x4[] skinningMatrices = SampleSkinningMatrices(renderer);
                Array contracts = CreateContractArray(contract);
                Func<int, SkinnedMeshRenderer, Vector3[]> frameReader =
                    (_, _) => bakedMesh.vertices;

                // 베이크와 다른 베이스라인을 밀어 넣어 편차 초과 표결을 유도한다.
                Vector3[] shiftedBaseline = bakedMesh.vertices
                    .Select(vertex => vertex + Vector3.one)
                    .ToArray();
                object session = CreateSession(1, contracts, frameReader);
                IList preparedFrames = CreatePreparedFrameList(
                    CreatePreparedFrame(
                        0,
                        renderer,
                        shiftedBaseline,
                        skinningMatrices));
                Invoke(session, "TryProcessPreparedFrames", preparedFrames);

                Assert.That(
                    ReadLbsField(session, "LbsVerdict"),
                    Is.EqualTo(ReadLbsConstant(session, "LbsRejected")));
                Assert.That(
                    (bool)Invoke(session, "RequiresBakedBaseline", renderer),
                    Is.True);
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(bakedMesh);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_EnoughInToleranceFrames_When_Voting_Then_LbsUsableAndBakeSkipped()
        {
            // 허용치 내 비교가 캘리브레이션 횟수만큼 누적되면 사용 확정되고
            // 이후 캡처 게이트는 베이크를 건너뛰어야 한다.
            GameObject target = InstantiateTarget();
            object controller = CreateController();
            var bakedMesh = new Mesh();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                object selection = FindFixtureSelection(animator);
                object contract = BuildSurfaceContract(selection);
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    selection,
                    "Renderer");
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath));
                Assert.That(
                    (bool)Invoke(controller, "Seek", CounterexampleFrame / clip.frameRate),
                    Is.True);
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                Vector3[] baselineVertices = bakedMesh.vertices;
                Matrix4x4[] skinningMatrices = SampleSkinningMatrices(renderer);
                Array contracts = CreateContractArray(contract);
                Func<int, SkinnedMeshRenderer, Vector3[]> frameReader =
                    (_, _) => baselineVertices.ToArray();

                const int frameCount = 8;
                object session = CreateSession(frameCount, contracts, frameReader);
                IList preparedFrames = CreatePreparedFrameList(
                    Enumerable.Range(0, frameCount)
                        .Select(index => CreatePreparedFrame(
                            index,
                            renderer,
                            baselineVertices.ToArray(),
                            skinningMatrices))
                        .ToArray());
                Assert.That(
                    (bool)Invoke(
                        session,
                        "TryProcessPreparedFrames",
                        preparedFrames),
                    Is.True);

                Assert.That(
                    ReadLbsField(session, "LbsVerdict"),
                    Is.EqualTo(ReadLbsConstant(session, "LbsUsable")));
                Assert.That(
                    (bool)Invoke(session, "RequiresBakedBaseline", renderer),
                    Is.False);
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(bakedMesh);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        // LBS 허용 편차는 렌더러 스케일과 무관하게 월드 미터 기준(0.1mm)이어야 한다.
        // 0.01: 월드 0.05mm 편차는 허용, 100: 월드 0.2mm 편차는 거부.
        [TestCase(0.01f, 0.00005f, true)]
        [TestCase(100f, 0.0002f, false)]
        public void Given_ScaledRenderer_When_VotingLbs_Then_ToleranceStaysInWorldMeters(
            float rendererScale,
            float worldDeviationMeters,
            bool expectsUsable)
        {
            GameObject target = InstantiateTarget();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    FindFixtureSelection(animator),
                    "Renderer");
                renderer.transform.localScale *= rendererScale;
                object contract = BuildSurfaceContract(FindFixtureSelection(animator));
                // 단위 행렬이면 LBS 결과가 휴식 정점과 같으므로 편차를 정확히 통제할 수 있다.
                Matrix4x4[] skinningMatrices = Enumerable
                    .Repeat(Matrix4x4.identity, renderer.bones.Length)
                    .ToArray();
                Vector3 localOffset = Vector3.right * (worldDeviationMeters / rendererScale);
                Vector3[] bakedBaseline = renderer.sharedMesh.vertices
                    .Select(vertex => vertex + localOffset)
                    .ToArray();
                const int frameCount = 8;
                object session = CreateSession(
                    frameCount,
                    CreateContractArray(contract),
                    (_, _) => bakedBaseline.ToArray());
                IList preparedFrames = CreatePreparedFrameList(
                    Enumerable.Range(0, frameCount)
                        .Select(index => CreatePreparedFrame(
                            index,
                            renderer,
                            bakedBaseline.ToArray(),
                            skinningMatrices))
                        .ToArray());
                Invoke(session, "TryProcessPreparedFrames", preparedFrames);

                Assert.That(
                    ReadLbsField(session, "LbsVerdict"),
                    Is.EqualTo(ReadLbsConstant(
                        session,
                        expectsUsable ? "LbsUsable" : "LbsRejected")));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        // cm 단위 FBX(스케일 0.01)와 반대 극단(스케일 100)에서도 같은 월드 형상이면
        // 저장되는 보정량은 월드 미터로 스케일 1과 같아야 한다.
        [TestCase(0.01f)]
        [TestCase(100f)]
        public void Given_SameWorldSurfaceInScaledRenderer_When_Preprocessing_Then_MatchesUnitScaleInMeters(
            float rendererScale)
        {
            GameObject target = InstantiateTarget();
            object controller = CreateController();
            var bakedMesh = new Mesh();
            Mesh scaledMesh = null;

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = LoadHumanoidClip();
                SkinnedMeshRenderer renderer = ReadProperty<SkinnedMeshRenderer>(
                    FindFixtureSelection(animator),
                    "Renderer");
                Assert.That(
                    Vector3.Distance(renderer.transform.lossyScale, Vector3.one),
                    Is.LessThan(0.000001f),
                    "기준 모델은 스케일 1 렌더러여야 합니다.");
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(ClipAssetPath));
                Assert.That(
                    (bool)Invoke(controller, "Seek", CounterexampleFrame / clip.frameRate),
                    Is.True);
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                Vector3[] referenceBaseline = bakedMesh.vertices;
                Vector3[] referenceDeltas = PreprocessSingleFrame(
                    animator, renderer, referenceBaseline, out int referenceEntryCount);
                Assert.That(referenceEntryCount, Is.GreaterThan(0), "기준 프레임에 보정량이 있어야 비교가 의미 있습니다.");

                // 메시 로컬 단위를 1/scale배로 늘리고 렌더러 스케일로 되돌려 월드 형상을 유지한다.
                float localUnitsPerMeter = 1f / rendererScale;
                scaledMesh = UnityEngine.Object.Instantiate(renderer.sharedMesh);
                scaledMesh.vertices = renderer.sharedMesh.vertices
                    .Select(vertex => vertex * localUnitsPerMeter)
                    .ToArray();
                Matrix4x4 unscale = Matrix4x4.Scale(Vector3.one * rendererScale);
                scaledMesh.bindposes = renderer.sharedMesh.bindposes
                    .Select(bindpose => bindpose * unscale)
                    .ToArray();
                renderer.sharedMesh = scaledMesh;
                renderer.transform.localScale *= rendererScale;
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                Vector3[] scaledBaseline = bakedMesh.vertices;
                float bakeDeviationMeters = Enumerable.Range(0, referenceBaseline.Length)
                    .Max(index => Vector3.Distance(
                        scaledBaseline[index] * rendererScale,
                        referenceBaseline[index]));
                Assert.That(bakeDeviationMeters, Is.LessThan(0.00001f),
                    "스케일 사본은 같은 월드 형상으로 베이크돼야 합니다.");

                Vector3[] scaledDeltas = PreprocessSingleFrame(
                    animator, renderer, scaledBaseline, out int scaledEntryCount);
                float deltaDeviationMeters = Enumerable.Range(0, referenceDeltas.Length)
                    .Max(index => Vector3.Distance(
                        scaledDeltas[index] * rendererScale,
                        referenceDeltas[index]));
                float referenceMaximumDelta = referenceDeltas.Max(delta => delta.magnitude);

                Assert.That(scaledEntryCount, Is.EqualTo(referenceEntryCount));
                Assert.That(deltaDeviationMeters, Is.LessThan(FloatRoundingDeltaToleranceMeters),
                    $"보정량은 렌더러 스케일과 무관하게 월드 미터 기준이어야 합니다. 최대 보정량 {referenceMaximumDelta:F6}m");
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(bakedMesh);
                if (scaledMesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(scaledMesh);
                }
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        // 실측: 스케일 1 입력에 1e-7m 잡음만 넣어도 이 프레임 보정량이 2.3e-5m 달라진다(솔버의 반올림 민감도).
        // 스케일 0.01·100의 환산 반올림도 같은 수준이므로 그 두 배를 허용하고, 단위 불일치(수정 전)는
        // 보정 정점 수 차이·보정 소실로 이 허용치와 무관하게 실패한다.
        private const float FloatRoundingDeltaToleranceMeters = 0.00005f;

        // 렌더러의 현재 자세 한 프레임을 병렬 경로로 사전 계산하고 정점별 로컬 보정량을 돌려준다.
        private static Vector3[] PreprocessSingleFrame(
            Animator animator,
            SkinnedMeshRenderer renderer,
            Vector3[] baselineVertices,
            out int correctionEntryCount)
        {
            object contract = BuildSurfaceContract(FindFixtureSelection(animator));
            object session = CreateSession(
                1,
                CreateContractArray(contract),
                (_, _) => baselineVertices.ToArray());
            IList preparedFrames = CreatePreparedFrameList(
                CreatePreparedFrame(
                    0,
                    renderer,
                    baselineVertices.ToArray(),
                    SampleSkinningMatrices(renderer)));
            Assert.That(
                (bool)Invoke(session, "TryProcessPreparedFrames", preparedFrames),
                Is.True);
            object result = ReadProperty<object>(session, "Result");
            Assert.That(result, Is.Not.Null);
            correctionEntryCount = ReadProperty<int>(result, "CorrectionEntryCount");
            Array rendererCorrections = ReadProperty<Array>(result, "RendererCorrections");
            Assert.That(rendererCorrections.Length, Is.GreaterThan(0), "보정 결과가 비어 있습니다.");
            object cache = ReadProperty<object>(rendererCorrections.GetValue(0), "Cache");
            var correctedVertices = baselineVertices.ToList();
            object[] applyArguments = { 0, correctedVertices, 0 };
            Invoke(cache, "TryApply", applyArguments);
            return Enumerable.Range(0, baselineVertices.Length)
                .Select(index => correctedVertices[index] - baselineVertices[index])
                .ToArray();
        }

        private static Matrix4x4[] SampleSkinningMatrices(
            SkinnedMeshRenderer renderer)
        {
            MethodInfo sampleMethod = RequireProductType(
                    "NativeSkinningBoneTransformSampler")
                .GetMethod(
                    "TrySample",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(sampleMethod, Is.Not.Null);
            object[] sampleArguments = { renderer, null };
            Assert.That(
                (bool)sampleMethod.Invoke(null, sampleArguments),
                Is.True);
            return (Matrix4x4[])sampleArguments[1];
        }

        // 준비 프레임 하나를 리플렉션으로 만든다 — baseline이 null이면 행렬 전용.
        private static object CreatePreparedFrame(
            int frameIndex,
            SkinnedMeshRenderer renderer,
            Vector3[] baselineVertices,
            Matrix4x4[] skinningMatrices)
        {
            Type preparedType = RequireProductType(
                "NativeSkinningPreparedFrame");
            var vertexDictionary =
                new System.Collections.Generic.Dictionary<
                    SkinnedMeshRenderer, Vector3[]>();
            if (baselineVertices != null)
            {
                vertexDictionary[renderer] = baselineVertices;
            }
            var matrixDictionary =
                new System.Collections.Generic.Dictionary<
                    SkinnedMeshRenderer, Matrix4x4[]>
                {
                    [renderer] = skinningMatrices
                };
            return Activator.CreateInstance(
                preparedType,
                BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic,
                null,
                new object[] { frameIndex, vertexDictionary, matrixDictionary },
                null);
        }

        private static IList CreatePreparedFrameList(params object[] frames)
        {
            IList list = (IList)Activator.CreateInstance(
                typeof(System.Collections.Generic.List<>).MakeGenericType(
                    RequireProductType("NativeSkinningPreparedFrame")));
            foreach (object frame in frames)
            {
                list.Add(frame);
            }
            return list;
        }

        // 세션 내부의 첫 RendererWork — 캘리브레이션 상태를 검증한다.
        private static object GetRendererWork(object session)
        {
            FieldInfo worksField = session.GetType().GetField(
                "_rendererWorks",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(worksField, Is.Not.Null);
            var works = (Array)worksField.GetValue(session);
            Assert.That(works.Length, Is.GreaterThan(0));
            return works.GetValue(0);
        }

        private static int ReadLbsField(object session, string fieldName)
        {
            FieldInfo field = GetRendererWork(session).GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, fieldName);
            return (int)field.GetValue(GetRendererWork(session));
        }

        private static void WriteLbsField(
            object session,
            string fieldName,
            int value)
        {
            FieldInfo field = GetRendererWork(session).GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, fieldName);
            field.SetValue(GetRendererWork(session), value);
        }

        private static int ReadLbsConstant(object session, string constName)
        {
            FieldInfo field = GetRendererWork(session).GetType().GetField(
                constName,
                BindingFlags.Static | BindingFlags.Public |
                BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, constName);
            return (int)field.GetValue(null);
        }

        [Test, Explicit("제품 사전계산기의 전체 clip 정량 계약을 검증할 때 실행합니다.")]
        [Timeout(1200000)]
        public void Given_FullClip_When_Preprocessing_Then_MatchesValidatedCacheOracle()
        {
            GameObject target = InstantiateTarget();
            object controller = CreateController();
            var bakedMesh = new Mesh();

            try
            {
                Animator animator = RequireHumanoidAnimator(target);
                AnimationClip clip = _historicalClip.LoadHumanoidClip();
                object selection = FindFixtureSelection(animator);
                object contract = BuildSurfaceContract(selection);
                Type contractType = contract.GetType();
                Array contracts = Array.CreateInstance(contractType, 1);
                contracts.SetValue(contract, 0);
                Invoke(
                    controller,
                    "PrepareWithArmDirectionReference",
                    animator,
                    clip,
                    AssetDatabase.LoadAssetAtPath<GameObject>(_historicalClip.ClipAssetPath));
                MethodInfo buildMethod = RequireProductType(
                        "NativeSkinningCorrectionPreprocessor")
                    .GetMethod(
                        "TryBuild",
                        BindingFlags.Static | BindingFlags.Public |
                        BindingFlags.NonPublic);
                Assert.That(buildMethod, Is.Not.Null);
                int frameCount = Mathf.RoundToInt(clip.length * clip.frameRate) + 1;
                Func<int, SkinnedMeshRenderer, Vector3[]> frameReader =
                    (frameIndex, renderer) =>
                    {
                        Assert.That(
                            (bool)Invoke(
                                controller,
                                "Seek",
                                frameIndex / clip.frameRate),
                            Is.True,
                            $"frame {frameIndex} Seek에 실패했습니다.");
                        NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, bakedMesh);
                        return bakedMesh.vertices;
                    };
                object[] arguments =
                {
                    frameCount,
                    contracts,
                    frameReader,
                    null,
                    null
                };

                Assert.That((bool)buildMethod.Invoke(null, arguments), Is.True);
                object result = arguments[4];
                string message =
                    $"frames={ReadProperty<int>(result, "FrameCount")}, " +
                    $"corrected={ReadProperty<int>(result, "CorrectedFrameCount")}, " +
                    $"fallback={ReadProperty<int>(result, "FallbackFrameCount")}, " +
                    $"entries={ReadProperty<int>(result, "CorrectionEntryCount")}";
                Assert.That(
                    ReadProperty<int>(result, "FrameCount"),
                    Is.EqualTo(12468),
                    message);
                Assert.That(
                    ReadProperty<int>(result, "CorrectedFrameCount"),
                    Is.EqualTo(7222),
                    message);
                Assert.That(
                    ReadProperty<int>(result, "FallbackFrameCount"),
                    Is.EqualTo(20),
                    message);
                // 원형 재붕괴·strict 위반 DQ 후보 제외 후 같은 입력에서 확인한 희소 보정 수를 고정함.
                Assert.That(
                    ReadProperty<int>(result, "CorrectionEntryCount"),
                    Is.EqualTo(522446),
                    message);
            }
            finally
            {
                DisposeController(controller);
                UnityEngine.Object.DestroyImmediate(bakedMesh);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static object FindFixtureSelection(Animator animator)
        {
            MethodInfo method = RequireProductType("NativeSkinningArmSurfaceSelector")
                .GetMethod(
                    "FindAll",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            IList selections = (IList)method.Invoke(null, new object[] { animator });
            object selection = selections.Cast<object>().FirstOrDefault(candidate =>
                ReadProperty<int[]>(candidate, "EvaluatedVertexIndices")
                    .Contains(FixtureSleeveVertexIndex));
            Assert.That(selection, Is.Not.Null);
            return selection;
        }

        private static object BuildSurfaceContract(object selection)
        {
            MethodInfo method = RequireProductType("NativeSkinningSurfaceContractBuilder")
                .GetMethod(
                    "TryBuild",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            object[] arguments = { selection, null };
            Assert.That((bool)method.Invoke(null, arguments), Is.True);
            return arguments[1];
        }

        private static Array CreateContractArray(object contract)
        {
            Array contracts = Array.CreateInstance(contract.GetType(), 1);
            contracts.SetValue(contract, 0);
            return contracts;
        }

        private static object CreateSession(
            int frameCount,
            Array contracts,
            Func<int, SkinnedMeshRenderer, Vector3[]> frameReader)
        {
            MethodInfo method = RequireProductType(
                    "NativeSkinningCorrectionPreprocessor")
                .GetMethod(
                    "TryCreateSession",
                    BindingFlags.Static | BindingFlags.Public |
                    BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            object[] arguments =
            {
                frameCount,
                contracts,
                frameReader,
                null,
                null
            };
            Assert.That((bool)method.Invoke(null, arguments), Is.True);
            Assert.That(arguments[4], Is.Not.Null);
            return arguments[4];
        }

        private static Type RequireProductType(string shortName)
        {
            Type type = typeof(FbxMotion.FBXImporter.FBXMotionPipeline).Assembly.GetType(
                "FbxMotion.FBXImporter." + shortName,
                throwOnError: false);
            Assert.That(type, Is.Not.Null, $"{shortName} 제품 타입이 필요합니다.");
            return type;
        }

        private static object CreateController()
        {
            return Activator.CreateInstance(
                RequireProductType("HumanoidMotionPlaybackController"),
                nonPublic: true);
        }

        private static object Invoke(
            object target,
            string methodName,
            params object[] arguments)
        {
            MethodInfo method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, $"{methodName} 메서드가 필요합니다.");
            return method.Invoke(target, arguments);
        }

        private static T ReadProperty<T>(object target, string propertyName)
        {
            PropertyInfo property = target.GetType().GetProperty(
                propertyName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(property, Is.Not.Null, $"{propertyName} 속성이 필요합니다.");
            return (T)property.GetValue(target);
        }

        private static void DisposeController(object controller)
        {
            if (controller != null)
            {
                Invoke(controller, "Dispose");
            }
        }

        private static GameObject InstantiateTarget()
        {
            GameObject source = AssetDatabase.LoadAssetAtPath<GameObject>(TargetAssetPath);
            Assert.That(source, Is.Not.Null);
            GameObject target = UnityEngine.Object.Instantiate(source);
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
                    !candidate.name.StartsWith("__", StringComparison.Ordinal) &&
                    candidate.humanMotion);
            Assert.That(clip, Is.Not.Null);
            return clip;
        }
    }
}
