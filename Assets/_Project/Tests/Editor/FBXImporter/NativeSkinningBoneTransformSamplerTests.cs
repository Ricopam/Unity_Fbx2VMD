using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    // 굽힌 기준 정점과 스키닝 행렬 LBS 결과가 같은 렌더러 로컬 공간인지 검증함.
    public class NativeSkinningBoneTransformSamplerTests
    {
        private GameObject _root;
        private Mesh _mesh;

        [TearDown]
        public void TearDown()
        {
            if (_mesh != null) Object.DestroyImmediate(_mesh);
            if (_root != null) Object.DestroyImmediate(_root);
        }

        // 재현: 렌더러 lossyScale이 1이 아니면 기준 정점(BakeMesh false)만 스케일이 반영돼 LBS·실제 월드와 어긋났음.
        [TestCase(1f)]
        [TestCase(2f)]
        public void Given_ScaledRenderer_When_ComputingLbs_Then_MatchesBakeMesh(float rootScale)
        {
            SkinnedMeshRenderer renderer = CreatePosedRenderer(rootScale);
            var baked = new Mesh();
            try
            {
                NativeSkinningBoneTransformSampler.BakeLocalVertices(renderer, baked);
                Vector3[] bakedVertices = baked.vertices;
                Assert.That(NativeSkinningBoneTransformSampler.TrySample(renderer, out Matrix4x4[] matrices), Is.True);
                var lbs = new Vector3[_mesh.vertexCount];
                Assert.That(NativeSkinningLinearBlendCalculator.TryComputeBaseline(
                    _mesh.vertices, _mesh.boneWeights, matrices, lbs), Is.True);

                float deviation = NativeSkinningLinearBlendCalculator.MaxDeviation(lbs, bakedVertices);
                Assert.That(deviation, Is.LessThanOrEqualTo(NativeSkinningLinearBlendCalculator.BaselineMaxDeviationMeters),
                    $"스케일 {rootScale}: LBS-BakeMesh 편차 {deviation:F6}");

                // 렌더러 변환을 곱하면 본 행렬로 직접 계산한 실제 월드 좌표여야 표시 위치도 맞음.
                Matrix4x4 boneSkin = _root.transform.Find("Bone0/Bone1").localToWorldMatrix * _mesh.bindposes[1];
                Vector3 expectedWorld = boneSkin.MultiplyPoint3x4(_mesh.vertices[5]);
                Vector3 bakedWorld = renderer.transform.localToWorldMatrix.MultiplyPoint3x4(bakedVertices[5]);
                Assert.That(Vector3.Distance(bakedWorld, expectedWorld), Is.LessThan(0.00001f),
                    $"스케일 {rootScale}: 기준 정점 월드 {bakedWorld} 기대 {expectedWorld}");
            }
            finally
            {
                Object.DestroyImmediate(baked);
            }
        }

        // 루트 스케일·회전·위치와 굽힌 두 번째 본을 가진 두 본 막대 메시를 만든다.
        private SkinnedMeshRenderer CreatePosedRenderer(float rootScale)
        {
            _root = new GameObject("Sampler Test Root") { hideFlags = HideFlags.HideAndDontSave };
            Transform rootBone = new GameObject("Bone0").transform;
            rootBone.SetParent(_root.transform, false);
            Transform childBone = new GameObject("Bone1").transform;
            childBone.SetParent(rootBone, false);
            childBone.localPosition = Vector3.up;
            var rendererObject = new GameObject("Renderer");
            rendererObject.transform.SetParent(_root.transform, false);
            var renderer = rendererObject.AddComponent<SkinnedMeshRenderer>();

            _mesh = new Mesh { name = "Sampler Test Mesh" };
            _mesh.vertices = new[]
            {
                new Vector3(-0.1f, 0f, 0f), new Vector3(0.1f, 0f, 0f),
                new Vector3(-0.1f, 1f, 0f), new Vector3(0.1f, 1f, 0f),
                new Vector3(-0.1f, 2f, 0f), new Vector3(0.1f, 2f, 0f)
            };
            _mesh.triangles = new[] { 0, 2, 1, 1, 2, 3, 2, 4, 3, 3, 4, 5 };
            _mesh.boneWeights = new[]
            {
                Weight(0, 1f), Weight(0, 1f), Weight(0, 0.5f), Weight(0, 0.5f), Weight(1, 1f), Weight(1, 1f)
            };
            Matrix4x4 rendererToWorld = rendererObject.transform.localToWorldMatrix;
            _mesh.bindposes = new[]
            {
                rootBone.worldToLocalMatrix * rendererToWorld,
                childBone.worldToLocalMatrix * rendererToWorld
            };
            _mesh.RecalculateBounds();
            renderer.sharedMesh = _mesh;
            renderer.bones = new[] { rootBone, childBone };
            renderer.rootBone = rootBone;

            // 바인드 포즈 이후 자세·배치를 바꿔 스키닝 결과가 실제로 움직이게 한다.
            childBone.localRotation = Quaternion.Euler(0f, 0f, 40f);
            _root.transform.SetPositionAndRotation(new Vector3(0.3f, 0.5f, -0.2f), Quaternion.Euler(0f, 30f, 0f));
            _root.transform.localScale = Vector3.one * rootScale;
            return renderer;
        }

        private static BoneWeight Weight(int firstBone, float firstWeight)
        {
            return firstWeight >= 1f
                ? new BoneWeight { boneIndex0 = firstBone, weight0 = 1f }
                : new BoneWeight { boneIndex0 = firstBone, weight0 = firstWeight, boneIndex1 = 1, weight1 = 1f - firstWeight };
        }
    }
}
