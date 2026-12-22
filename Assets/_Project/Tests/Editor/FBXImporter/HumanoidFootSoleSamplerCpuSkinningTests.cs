using System;
using System.Collections;
using System.Reflection;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    // 밑창 표본의 발 정점 CPU 스키닝이 BakeMesh와 같은 결과를 내고, 맞지 않는 경우 굽기 경로로 돌아가는지 검증함.
    public class HumanoidFootSoleSamplerCpuSkinningTests
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        private const int RevalidationInterval = 120;
        private const float Tolerance = 0.00001f;
        private GameObject _root;
        private Transform _foot;
        private Transform _toes;
        private Mesh _mesh;
        private SkinnedMeshRenderer _skin;
        private object _sampler;

        [SetUp]
        public void CreateSurface()
        {
            _root = new GameObject("밑창 CPU 스키닝 테스트");
            _foot = new GameObject("발").transform;
            _foot.SetParent(_root.transform, false);
            _toes = new GameObject("발가락").transform;
            _toes.SetParent(_foot, false);
            _toes.localPosition = Vector3.forward * 0.2f;
            _skin = _root.AddComponent<SkinnedMeshRenderer>();
            _mesh = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-0.05f, 0f, -0.1f), new Vector3(0.05f, 0f, -0.1f),
                    new Vector3(-0.05f, 0f, 0.3f), new Vector3(0.05f, 0f, 0.3f)
                },
                triangles = new[] { 0, 2, 1, 1, 2, 3 },
                boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 0.6f, boneIndex1 = 1, weight1 = 0.4f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 1, weight0 = 0.7f, boneIndex1 = 0, weight1 = 0.3f }
                }
            };
            _mesh.bindposes = new[] { _foot.worldToLocalMatrix, _toes.worldToLocalMatrix };
            _skin.sharedMesh = _mesh;
            _skin.bones = new[] { _foot, _toes };
        }

        [TearDown]
        public void DisposeSurface()
        {
            (_sampler as IDisposable)?.Dispose();
            UnityEngine.Object.DestroyImmediate(_root);
            UnityEngine.Object.DestroyImmediate(_mesh);
        }

        [Test]
        public void Given_ValidatedSurface_When_PoseChanges_Then_CpuSkinningMatchesBake()
        {
            CreateSampler();
            Assert.That(CpuState(), Is.EqualTo("Enabled"));

            _foot.localRotation = Quaternion.Euler(10f, 20f, -5f);
            _foot.localPosition = new Vector3(0.1f, 0.3f, -0.2f);
            _toes.localRotation = Quaternion.Euler(30f, 0f, 0f);
            Assert.That(Call("TrySample"), Is.EqualTo(true));

            Assert.That(SurfaceField("_hasCpuSample"), Is.EqualTo(true), "검증된 표면은 굽기 없이 CPU 계산을 써야 함");
            AssertMatchesBake();
        }

        [Test]
        public void Given_EnabledSurface_When_RevalidationPasses_Then_StillOutputsCpuResult()
        {
            CreateSampler();
            // 주기 대조 프레임에서도 출력이 CPU 결과여야 표본 순서와 무관하게 같은 접점 정점을 고름.
            for (int i = 0; i < RevalidationInterval; i++)
            {
                _toes.localRotation = Quaternion.Euler(i % 40, 0f, 0f);
                Assert.That(Call("TrySample"), Is.EqualTo(true));
                Assert.That(SurfaceField("_hasCpuSample"), Is.EqualTo(true), $"표본 {i}");
            }
            Assert.That(CpuState(), Is.EqualTo("Enabled"));
            AssertMatchesBake();
        }

        [Test]
        public void Given_FootBlendShape_When_Creating_Then_KeepsBakePath()
        {
            var deltas = new Vector3[4];
            deltas[2] = Vector3.down * 0.03f;
            _mesh.AddBlendShapeFrame("발끝 변형", 100f, deltas, null, null);
            CreateSampler();
            Assert.That(CpuState(), Is.EqualTo("Disabled"));

            _skin.SetBlendShapeWeight(0, 100f);
            Assert.That(Call("TrySample"), Is.EqualTo(true));

            Assert.That(SurfaceField("_hasCpuSample"), Is.EqualTo(false));
            AssertMatchesBake();
        }

        [Test]
        public void Given_RestMeshEditedAfterValidation_When_RevalidationIsDue_Then_SwitchesToBake()
        {
            CreateSampler();
            Assert.That(CpuState(), Is.EqualTo("Enabled"));
            Vector3[] vertices = _mesh.vertices;
            vertices[3] += Vector3.down * 0.02f;
            _mesh.vertices = vertices;

            // 주기 대조 차례가 오면 굽기로 다시 비교해 어긋난 표면을 굽기 경로로 고정함.
            for (int i = 0; i < RevalidationInterval; i++)
                Assert.That(Call("TrySample"), Is.EqualTo(true));

            Assert.That(CpuState(), Is.EqualTo("Disabled"));
            Assert.That(Call("TrySample"), Is.EqualTo(true));
            Assert.That(SurfaceField("_hasCpuSample"), Is.EqualTo(false));
            AssertMatchesBake();
        }

        // 재현: 렌더러(루트) 스케일이 1이 아니면 굽기 좌표에 스케일이 두 번 들어가 밑창 높이가 틀어지고 CPU 경로도 꺼졌음.
        [Test]
        public void Given_ScaledRenderer_When_Sampling_Then_UsesTrueWorldSoleAndCpuSkinning()
        {
            _root.transform.localScale = Vector3.one * 2f;
            _root.transform.position = new Vector3(0.3f, 0.5f, -0.2f);
            CreateSampler();
            Assert.That(CpuState(), Is.EqualTo("Enabled"), "스케일된 렌더러에서도 굽기와 CPU 계산이 같은 월드 좌표여야 함");
            Assert.That(Call("TrySample"), Is.EqualTo(true));

            var points = (Array)SamplerField("_points");
            var world = (Vector3[])SamplerField("_worldPoints");
            Transform[] bones = _skin.bones;
            BoneWeight[] weights = _mesh.boneWeights;
            Matrix4x4[] bindposes = _mesh.bindposes;
            Vector3[] rest = _mesh.vertices;
            for (int i = 0; i < points.Length; i++)
            {
                int vertex = (int)points.GetValue(i).GetType().GetField("Vertex", Flags).GetValue(points.GetValue(i));
                BoneWeight w = weights[vertex];
                Vector3 expected = (bones[w.boneIndex0].localToWorldMatrix * bindposes[w.boneIndex0]).MultiplyPoint3x4(rest[vertex]) * w.weight0 +
                    (w.weight1 > 0f ? (bones[w.boneIndex1].localToWorldMatrix * bindposes[w.boneIndex1]).MultiplyPoint3x4(rest[vertex]) * w.weight1 : Vector3.zero);
                Assert.That(Vector3.Distance(world[i], expected), Is.LessThan(Tolerance), $"정점 {vertex}");
            }
        }

        // 표본 점 월드 좌표가 같은 자세를 직접 구운 결과와 같은지 비교함.
        private void AssertMatchesBake()
        {
            var baked = new Mesh();
            try
            {
                _skin.BakeMesh(baked);
                Vector3[] reference = baked.vertices;
                var points = (Array)SamplerField("_points");
                var world = (Vector3[])SamplerField("_worldPoints");
                Assert.That(points.Length, Is.GreaterThan(0));
                for (int i = 0; i < points.Length; i++)
                {
                    int vertex = (int)points.GetValue(i).GetType().GetField("Vertex", Flags).GetValue(points.GetValue(i));
                    Vector3 expected = Matrix4x4.TRS(_skin.transform.position, _skin.transform.rotation, Vector3.one)
                        .MultiplyPoint3x4(reference[vertex]);
                    Assert.That(Vector3.Distance(world[i], expected), Is.LessThan(Tolerance), $"정점 {vertex}");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(baked);
            }
        }

        private void CreateSampler()
        {
            object[] args = { _foot, _toes, new[] { _skin }, Vector3.up, null };
            Assert.That(SamplerType().GetMethod("TryCreate", Flags).Invoke(null, args), Is.EqualTo(true));
            _sampler = args[4];
        }

        private object Surface() => ((IList)SamplerField("_surfaces"))[0];

        private string CpuState() => SurfaceField("_cpuState").ToString();

        private object SurfaceField(string name) => Surface().GetType().GetField(name, Flags).GetValue(Surface());

        private object SamplerField(string name) => SamplerType().GetField(name, Flags).GetValue(_sampler);

        private object Call(string name, params object[] args) => SamplerType().GetMethod(name, Flags).Invoke(_sampler, args);

        private static Type SamplerType() =>
            typeof(FBXMotionPipeline).Assembly.GetType("FbxMotion.FBXImporter.HumanoidFootSoleSampler", true);
    }
}
