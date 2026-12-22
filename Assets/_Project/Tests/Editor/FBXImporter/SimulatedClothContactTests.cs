using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class SimulatedClothContactTests
    {
        [Test]
        public void Given_InwardFacingLining_When_OutwardNormal_Then_FlipsAwayFromBodyAxis()
        {
            var axis = new Vector3(0f, 1f, 0f);
            var vertex = new Vector3(0.2f, 0.8f, 0f);
            Assert.That(SimulatedClothContact.OutwardNormal(vertex, Vector3.left, axis), Is.EqualTo(Vector3.right), "안감 법선은 뒤집음");
            Assert.That(SimulatedClothContact.OutwardNormal(vertex, Vector3.right, axis), Is.EqualTo(Vector3.right), "겉감 법선은 그대로");
        }

        [Test]
        public void Given_VertexBoundToRendererItself_When_CheckingSimulatedBone_Then_OnlyThatBoneIsSimulated()
        {
            var root = new GameObject("renderer");
            var bone = new GameObject("bone");
            try
            {
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                Assert.IsTrue(HumanoidContactVertices.IsSimulatedBone(root.transform, renderer), "천 물리가 넘겨받은 정점");
                Assert.IsFalse(HumanoidContactVertices.IsSimulatedBone(bone.transform, renderer), "일반 본 정점은 유지");
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(bone);
            }
        }

        [Test]
        public void Given_VertexUsedByNoTriangle_When_FindingExclusions_Then_AlwaysExcluded()
        {
            var root = new GameObject("renderer");
            var mesh = new Mesh();
            try
            {
                mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up, Vector3.one };
                mesh.triangles = new[] { 0, 1, 2 };
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                HumanoidContactVertices.MaterialExclusion[] exclusions = HumanoidContactVertices.FindMaterialExclusions(renderer, mesh);
                Assert.AreEqual(HumanoidContactVertices.MaterialExclusion.None, exclusions[0], "면에 쓰인 정점은 유지");
                Assert.AreEqual(HumanoidContactVertices.MaterialExclusion.Always, exclusions[3], "면이 없는 정점은 화면에 없으므로 제외");
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void Given_PointBehindCloth_When_CoveredDepth_Then_ReturnsDepthOnlyUnderVertex()
        {
            var hit = new HumanoidContactHit(new Vector3(0.2f, 0.8f, 0f), Vector3.right, 0f);
            Assert.That(SimulatedClothContact.CoveredDepth(hit, new Vector3(0.19f, 0.805f, 0f)), Is.EqualTo(0.01f).Within(1e-5f), "정점 바로 아래는 깊이");
            Assert.That(SimulatedClothContact.CoveredDepth(hit, new Vector3(0.21f, 0.8f, 0f)), Is.EqualTo(0f), "바깥쪽 점은 0");
            Assert.That(SimulatedClothContact.CoveredDepth(hit, new Vector3(0.19f, 0.75f, 0f)), Is.EqualTo(0f), "가장자리 밖으로 비스듬히 벗어난 점은 0");
        }

        [Test]
        public void Given_SegmentThroughCloth_When_LengthPastFirstCrossing_Then_OnlyPiercingSegmentHasLength()
        {
            // x=0.2 평면에 놓인 천 조각. 치맛단(아래 끝)은 y=0.8.
            var cloth = new SimulatedClothTriangles();
            cloth.Add(new Vector3(0.2f, 0.8f, -0.1f), new Vector3(0.2f, 0.8f, 0.1f), new Vector3(0.2f, 1.0f, 0f));
            var wrist = new Vector3(0.3f, 0.85f, 0f);

            Assert.That(cloth.LengthPastFirstCrossing(wrist, new Vector3(0.15f, 0.85f, 0f)), Is.EqualTo(0.05f).Within(1e-5f),
                "천 면을 지난 뒤의 길이");
            Assert.That(cloth.LengthPastFirstCrossing(wrist, new Vector3(0.25f, 0.85f, 0f)), Is.EqualTo(0f), "천에 닿지 않은 점은 0");
            Assert.That(cloth.LengthPastFirstCrossing(new Vector3(0.3f, 0.7f, 0f), new Vector3(0.15f, 0.75f, 0f)), Is.EqualTo(0f),
                "치맛단 아래로 돌아 들어간 점은 0");
            Assert.That(cloth.LengthPastFirstCrossing(new Vector3(0.2f, 0.85f, 0f), new Vector3(0.2f, 0.95f, 0f)), Is.EqualTo(0f),
                "면과 나란한 선분은 0");

            // 쥔 손 사이에 낀 천: 곧은 길은 천을 지나지만 뼈를 따라 치맛단 밑으로 도는 길은 지나지 않음.
            var around = new[] { wrist, new Vector3(0.3f, 0.7f, 0f), new Vector3(0.15f, 0.75f, 0f), new Vector3(0.15f, 0.85f, 0f) };
            Assert.That(cloth.LengthPastFirstCrossing(around), Is.EqualTo(0f), "천을 돌아간 꺾은선은 0");
            var through = new[] { wrist, new Vector3(0.25f, 0.85f, 0f), new Vector3(0.15f, 0.85f, 0f), new Vector3(0.15f, 0.9f, 0f) };
            Assert.That(cloth.LengthPastFirstCrossing(through), Is.EqualTo(0.1f).Within(1e-5f), "지난 뒤의 마디 길이까지 더함");

            // 겹친 천은 담긴 순서와 상관없이 바깥쪽(먼저 만나는) 면부터 잼. 안쪽 면을 먼저 담아 확인함.
            var layered = new SimulatedClothTriangles();
            layered.Add(new Vector3(0.18f, 0.8f, -0.1f), new Vector3(0.18f, 0.8f, 0.1f), new Vector3(0.18f, 1.0f, 0f));
            layered.Add(new Vector3(0.2f, 0.8f, -0.1f), new Vector3(0.2f, 0.8f, 0.1f), new Vector3(0.2f, 1.0f, 0f));
            Assert.That(layered.LengthPastFirstCrossing(wrist, new Vector3(0.15f, 0.85f, 0f)), Is.EqualTo(0.05f).Within(1e-5f),
                "겹친 천은 첫 면 기준");
        }
    }
}
