using System.Collections;
using FbxMotion.ClothPhysics;
using MagicaCloth2;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tests.Editor.ClothPhysics
{
    /// <summary>재생 중 천을 다시 만들 때의 상태 전이 검증.</summary>
    public class CharacterPhysicsSetupRebuildTests
    {
        // 천 빌드는 비동기라 프레임 수가 아닌 실제 시간으로 기다림.
        const double MaxBuildSeconds = 15;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (EditorApplication.isPlaying)
                yield return new ExitPlayMode();
        }

        static Transform Bone(string name, Transform parent, Vector3 position)
        {
            var bone = new GameObject(name).transform;
            bone.SetParent(parent, false);
            bone.position = position;
            return bone;
        }

        /// <summary>이름 패턴으로 해석되는 최소 신체와 3단 스커트 체인, 스커트 메시를 만듦.</summary>
        static (CharacterPhysicsSetup setup, SkinnedMeshRenderer skirt) BuildSkirtModel()
        {
            var root = new GameObject("SkirtModel");
            root.AddComponent<Animator>();
            var hips = Bone("Hips", root.transform, new Vector3(0f, 0.9f, 0f));
            var spine = Bone("Spine", hips, new Vector3(0f, 1.05f, 0f));
            var chest = Bone("Chest", spine, new Vector3(0f, 1.2f, 0f));
            var neck = Bone("Neck", chest, new Vector3(0f, 1.4f, 0f));
            Bone("Head", neck, new Vector3(0f, 1.5f, 0f));

            var chain = new Transform[3];
            Transform parent = hips;
            for (int depth = 0; depth < chain.Length; depth++)
                parent = chain[depth] = Bone($"skirt_{depth}", parent, new Vector3(0f, 0.9f - 0.1f * depth, 0.2f));

            var skirt = new GameObject("Skirt").AddComponent<SkinnedMeshRenderer>();
            skirt.transform.SetParent(root.transform, false);
            skirt.bones = chain;
            skirt.sharedMesh = BuildSkirtMesh(chain);
            return (root.AddComponent<CharacterPhysicsSetup>(), skirt);
        }

        static Mesh BuildSkirtMesh(Transform[] chain)
        {
            const int Columns = 4;
            var vertices = new Vector3[chain.Length * Columns];
            var weights = new BoneWeight[vertices.Length];
            var triangles = new System.Collections.Generic.List<int>();
            for (int v = 0; v < vertices.Length; v++)
            {
                int row = v / Columns, column = v % Columns;
                vertices[v] = new Vector3(-0.15f + 0.1f * column, 0.9f - 0.1f * row, 0.2f);
                weights[v] = new BoneWeight { boneIndex0 = row, weight0 = 1f };
                if (row == 0 || column == 0)
                    continue;
                triangles.AddRange(new[] { v, v - 1, v - Columns, v - 1, v - Columns - 1, v - Columns });
            }
            var mesh = new Mesh { name = "SkirtRest", vertices = vertices, triangles = triangles.ToArray(), boneWeights = weights };
            mesh.bindposes = System.Array.ConvertAll(chain, bone => bone.worldToLocalMatrix);
            mesh.uv = new Vector2[vertices.Length];
            mesh.RecalculateNormals();
            return mesh;
        }

        [UnityTest]
        public IEnumerator Given_RunningSkirtCloth_When_Rebuilt_Then_OldClothIsGoneFirst()
        {
            yield return new EnterPlayMode();
            var (setup, skirt) = BuildSkirtModel();
            Mesh rest = skirt.sharedMesh;
            setup.Rebuild();
            double deadline = EditorApplication.timeSinceStartup + MaxBuildSeconds;
            while (skirt.sharedMesh == rest && EditorApplication.timeSinceStartup < deadline)
                yield return null;
            Assert.That(skirt.sharedMesh, Is.Not.SameAs(rest),
                "시뮬레이션이 시작되면 천 메시로 바뀌어야 재현 조건이 성립함. " + setup.generatedCloths[0].Process.Result.GetResultString());

            MagicaCloth oldCloth = setup.generatedCloths[0];
            setup.Rebuild();

            // 옛 천이 남아 있으면 새 천이 옛 천의 자세 정보를 물려받아 옷이 접히고 찢어짐.
            Assert.That(oldCloth == null, Is.True, "새 천을 만들기 전에 옛 천이 사라져야 함.");
            Assert.That(skirt.sharedMesh, Is.SameAs(rest), "새 천은 원본 메시에서 시작해야 함.");
        }
    }
}
