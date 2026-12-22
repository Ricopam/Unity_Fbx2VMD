using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.Settings
{
    // 재현: 스케일된 스킨 메시의 카메라 맞춤 경계가 스케일을 두 번 곱해 실제보다 크게 잡혔음.
    public class GraphicSettingCameraFramingBoundsTests
    {
        private const string CameraFramingApplierTypeName =
            "FbxMotion.Settings.EditorTools.GraphicSettingCameraFramingApplier, Assembly-CSharp-Editor";

        [Test]
        public void Given_ScaledSkinnedRenderer_When_MeasuringFramingBounds_Then_UsesTrueWorldSize()
        {
            var root = new GameObject("카메라 맞춤 경계 테스트");
            var mesh = new Mesh();
            try
            {
                Transform bone = new GameObject("본").transform;
                bone.SetParent(root.transform, false);
                var skin = root.AddComponent<SkinnedMeshRenderer>();
                mesh.vertices = new[]
                {
                    new Vector3(-0.05f, 0f, -0.1f), new Vector3(0.05f, 0f, -0.1f),
                    new Vector3(-0.05f, 0.2f, 0.3f), new Vector3(0.05f, 0.2f, 0.3f)
                };
                mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
                mesh.boneWeights = new[]
                {
                    new BoneWeight { weight0 = 1f }, new BoneWeight { weight0 = 1f },
                    new BoneWeight { weight0 = 1f }, new BoneWeight { weight0 = 1f }
                };
                mesh.bindposes = new[] { bone.worldToLocalMatrix };
                skin.sharedMesh = mesh;
                skin.bones = new[] { bone };
                root.transform.position = new Vector3(1f, 2f, 3f);
                root.transform.localScale = Vector3.one * 2f;

                Type applier = Type.GetType(CameraFramingApplierTypeName);
                Assert.That(applier, Is.Not.Null);
                MethodInfo method = applier.GetMethod("TryGetRendererWorldBounds", BindingFlags.Static | BindingFlags.NonPublic);
                object[] args = { skin, null };
                Assert.That(method.Invoke(null, args), Is.EqualTo(true));
                var bounds = (Bounds)args[1];

                // 메시 크기(0.1 × 0.2 × 0.4)에 스케일 2를 한 번만 곱한 크기여야 함.
                Assert.That(bounds.size.x, Is.EqualTo(0.2f).Within(0.0001f));
                Assert.That(bounds.size.y, Is.EqualTo(0.4f).Within(0.0001f));
                Assert.That(bounds.size.z, Is.EqualTo(0.8f).Within(0.0001f));
                Assert.That(bounds.min.y, Is.EqualTo(2f).Within(0.0001f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
        }
    }
}
