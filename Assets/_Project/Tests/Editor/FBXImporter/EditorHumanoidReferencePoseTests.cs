using System;
using System.Linq;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    /// <summary>
    /// 모션 FBX의 첫 프레임을 T자세로 저장해 팔이 원본과 어긋나던 회귀를 막음.
    /// </summary>
    public class EditorHumanoidReferencePoseTests
    {
        private const float OriginalHipsHeight = 100f;
        private const float LoweredArmDegrees = 70f;

        private string _folder;
        private string _motionPath;

        private ModelImporter Importer => (ModelImporter)AssetImporter.GetAtPath(_motionPath);
        private GameObject Model => AssetDatabase.LoadAssetAtPath<GameObject>(_motionPath);

        [SetUp]
        public void CreateFolder()
        {
            string folderName = "HumanoidReferencePose_" + Guid.NewGuid().ToString("N");
            Assert.That(AssetDatabase.CreateFolder("Assets", folderName), Is.Not.Empty);
            _folder = "Assets/" + folderName;
            _motionPath = _folder + "/motion.fbx";
        }

        [TearDown]
        public void DeleteFolder()
        {
            if (_folder != null) Assert.That(AssetDatabase.DeleteAsset(_folder), Is.True, "검증용 에셋 정리 실패");
            _folder = null;
        }

        // 팔을 내린 첫 프레임과, 팔 방향은 T자세지만 비틀려 있는 첫 프레임.
        [TestCase(LoweredArmDegrees)]
        [TestCase(0f)]
        public void Given_NewMotionFile_When_EnsuringHumanoid_Then_StoresOriginalPoseInsteadOfFirstFrame(float loweredDegrees)
        {
            ImportMotion(OriginalHipsHeight, loweredDegrees);

            Assert.That(EditorHumanoidClipImportConfigurator.EnsureHumanoid(_motionPath), Is.True);

            Assert.That(MeasureLargestTurn(ReadFirstFramePose()), Is.GreaterThan(20f), "첫 프레임이 원래 자세와 달라야 회귀를 확인할 수 있음");
            Assert.That(MeasureLargestTurn(Importer.humanDescription.skeleton), Is.LessThan(0.1f));
            Assert.That(HumanoidClipImportPolicy.HasRootPoseContract(Importer.clipAnimations), Is.True);
            Assert.That(EditorHumanoidClipImportConfigurator.EnsureHumanoid(_motionPath), Is.False,
                "재실행 시 같은 설정을 변경하지 않아야 함");
        }

        [Test]
        public void Given_OriginalPoseWithHipsAtOrigin_When_EnsuringHumanoid_Then_KeepsHumanSize()
        {
            ImportMotion(0f, LoweredArmDegrees);

            EditorHumanoidClipImportConfigurator.EnsureHumanoid(_motionPath);

            // 기준 자세가 바닥에 묻히면 사람 크기가 0에 가까워져 재생할 때 캐릭터가 떠오름.
            Assert.That(Model.GetComponentInChildren<Animator>().humanScale, Is.InRange(0.8f, 1.2f));
            Assert.That(EditorHumanoidClipImportConfigurator.EnsureHumanoid(_motionPath), Is.False,
                "재실행 시 같은 설정을 변경하지 않아야 함");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Given_FirstFrameStoredAsReference_When_EnsuringHumanoid_Then_RebuildsOnlyReferencePose(
            bool wasInterrupted)
        {
            ImportMotion(OriginalHipsHeight, LoweredArmDegrees);
            EditorHumanoidClipImportConfigurator.EnsureHumanoid(_motionPath);
            HumanDescription before = Importer.humanDescription;
            before.skeleton = ReadFirstFramePose();
            before.upperArmTwist = 0.4f;
            before.human[0].limit = new HumanLimit { min = Vector3.one * -12f, max = Vector3.one * 14f, axisLength = 0.2f };
            ModelImporterClipAnimation[] clips = Importer.clipAnimations;
            clips[0].lastFrame = 10f;
            Store(before, clips);
            if (wasInterrupted) InterruptRebuild();

            Assert.That(EditorHumanoidClipImportConfigurator.EnsureHumanoid(_motionPath), Is.True);

            HumanDescription after = Importer.humanDescription;
            Assert.That(MeasureLargestTurn(after.skeleton), Is.LessThan(0.1f));
            Assert.That(after.human, Is.EqualTo(before.human));
            Assert.That(after.upperArmTwist, Is.EqualTo(before.upperArmTwist));
            Assert.That(Importer.clipAnimations.Single().lastFrame, Is.EqualTo(10f));
            Assert.That(HumanoidClipImportPolicy.HasRootPoseContract(Importer.clipAnimations), Is.True);
            Assert.That(EditorHumanoidClipImportConfigurator.EnsureHumanoid(_motionPath), Is.False,
                "재실행 시 같은 설정을 변경하지 않아야 함");
        }

        [Test]
        public void Given_HandTunedReference_When_EnsuringHumanoid_Then_KeepsIt()
        {
            ImportMotion(OriginalHipsHeight, LoweredArmDegrees);
            EditorHumanoidClipImportConfigurator.EnsureHumanoid(_motionPath);
            HumanDescription tuned = Importer.humanDescription;
            // 첫 프레임과 다른 기준 자세는 T자세가 아니어도 사람이 맞춘 값으로 봄.
            tuned.skeleton = ReadFirstFramePose();
            int tunedIndex = Array.FindIndex(tuned.skeleton, bone => bone.name == "LeftUpperArm");
            tuned.skeleton[tunedIndex].rotation *= Quaternion.Euler(0f, 0f, 10f);
            Store(tuned, Importer.clipAnimations);
            SkeletonBone[] stored = Importer.humanDescription.skeleton;

            Assert.That(EditorHumanoidClipImportConfigurator.EnsureHumanoid(_motionPath), Is.False);

            Assert.That(Importer.humanDescription.skeleton, Is.EqualTo(stored));
        }

        // 원래 자세는 모든 마디의 회전이 0인 T자세이고, 첫 프레임은 팔을 내리고 비틀며 발을 돌린 자세임.
        private void ImportMotion(float originalHipsHeight, float loweredDegrees)
        {
            TestMotionFbx.Write(_motionPath, originalHipsHeight,
                ("LeftUpperArm", new Vector3(30f, 0f, -loweredDegrees)),
                ("RightUpperArm", new Vector3(30f, 0f, loweredDegrees)),
                ("LeftFoot", new Vector3(0f, 25f, 0f)));
            AssetDatabase.ImportAsset(_motionPath, ImportAssetOptions.ForceSynchronousImport);
        }

        private void Store(HumanDescription description, ModelImporterClipAnimation[] clips)
        {
            ModelImporter importer = Importer;
            importer.humanDescription = description;
            importer.clipAnimations = clips;
            importer.SaveAndReimport();
        }

        // 기준 자세를 다시 만들려고 애니메이션 없이 가져온 직후 편집기가 종료된 상태로 만듦.
        private void InterruptRebuild()
        {
            ModelImporter importer = Importer;
            importer.importAnimation = false;
            importer.SaveAndReimport();
        }

        // 애니메이션을 함께 가져온 모델은 첫 프레임 자세로 놓임.
        private SkeletonBone[] ReadFirstFramePose()
        {
            return Model.GetComponentsInChildren<Transform>(true).Select(bone => new SkeletonBone
            {
                name = bone.name, position = bone.localPosition, rotation = bone.localRotation, scale = bone.localScale
            }).ToArray();
        }

        private static float MeasureLargestTurn(SkeletonBone[] skeleton)
        {
            return skeleton.Max(bone => Quaternion.Angle(bone.rotation, Quaternion.identity));
        }
    }
}
