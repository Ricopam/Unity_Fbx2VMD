using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class NativeSkinningCorrectionCacheKeyTests
    {
        // 솔버가 미터 공간에서 풀어 렌더러 스케일이 보정량을 바꾸므로 키도 갈라져야 한다.
        [Test]
        public void Given_RendererScaleChange_When_ComputingRuntimeKey_Then_SeparatesCache()
        {
            const string modelPath =
                "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
            GameObject target = UnityEngine.Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(modelPath));
            target.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                Animator animator = target.GetComponentInChildren<Animator>(true);
                Assert.That(animator, Is.Not.Null);
                FbxMotion.FBXImporter.NativeSkinningSurfaceContract[] contracts =
                    FbxMotion.FBXImporter.NativeSkinningArmSurfaceSelector.FindAll(animator)
                        .Select(selection =>
                        {
                            Assert.That(FbxMotion.FBXImporter.NativeSkinningSurfaceContractBuilder.TryBuild(
                                selection, out FbxMotion.FBXImporter.NativeSkinningSurfaceContract contract), Is.True);
                            return contract;
                        })
                        .ToArray();
                Assert.That(contracts, Is.Not.Empty);
                string sourcePath = Path.GetFullPath(modelPath);

                byte[] Key()
                {
                    Assert.That(FbxMotion.FBXImporter.NativeSkinningCorrectionCacheKey.TryComputeRuntime(
                        sourcePath, "motion", 10, 30f, animator, contracts, "pose",
                        out byte[] hash, out string error), Is.True, error);
                    return hash;
                }

                byte[] unitScaleKey = Key();
                contracts[0].Renderer.transform.localScale *= 0.01f;

                Assert.That(Key(), Is.Not.EqualTo(unitScaleKey));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        public void Given_MetaOnlyImporterChange_When_ComputingAssetIdentity_Then_InvalidatesPreviousIdentity()
        {
            string path = "Assets/NativeSkinningCacheIdentity_" + Guid.NewGuid().ToString("N") + ".anim";
            var clip = new AnimationClip();
            try
            {
                AssetDatabase.CreateAsset(clip, path);
                byte[] source = File.ReadAllBytes(path);
                string guid = AssetDatabase.AssetPathToGUID(path);
                Hash128 dependencyHash = AssetDatabase.GetAssetDependencyHash(path);
                string before = GetIdentity(clip);
                Assert.That(GetIdentity(clip), Is.EqualTo(before));

                AssetImporter importer = AssetImporter.GetAtPath(path);
                importer.userData = "임포트 설정 변경 검증";
                importer.SaveAndReimport();
                clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);

                Assert.That(File.ReadAllBytes(path), Is.EqualTo(source), "원본 내용 변경과 메타 변경을 구분해야 함");
                Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(guid));
                Assert.That(AssetDatabase.GetAssetDependencyHash(path), Is.Not.EqualTo(dependencyHash));
                string after = GetIdentity(clip);
                Assert.That(after, Is.Not.EqualTo(before), "같은 원본이라도 임포트 설정 변경 시 캐시를 분리해야 함");
                Assert.That(GetIdentity(clip), Is.EqualTo(after));
            }
            finally
            {
                if (AssetDatabase.LoadMainAssetAtPath(path) != null)
                    Assert.That(AssetDatabase.DeleteAsset(path), Is.True, "검증용 에셋 정리 실패");
                else if (clip != null)
                    UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        private static string GetIdentity(UnityEngine.Object asset)
        {
            Type type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("FbxMotion.FBXImporter.NativeSkinningCorrectionCacheKey"))
                .First(candidate => candidate != null);
            MethodInfo method = type.GetMethod("GetAssetIdentity", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null);
            return (string)method.Invoke(null, new object[] { asset });
        }
    }
}
