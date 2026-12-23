using System;
using System.IO;
using System.Linq;
using FbxMotion.CharacterLibrary;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using Tests.Editor.FBXImporter;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.CharacterLibrary
{
    /// <summary>
    /// 라이브러리 캐릭터 임포트 설정을 검증함.
    /// Read/Write가 꺼지면 의상 클로스가 스커트 정점을 못 읽어 생성되지 않던 회귀와
    /// 첫 프레임이나 A자세가 T자세 기준으로 저장돼 재생할 때 팔이 어긋나던 회귀 방지.
    /// </summary>
    public class EditorHumanoidAvatarConfiguratorTests
    {
        private const string SourceModel = "Assets/MagicaCloth2/Example (Can be deleted)/UnityChan/SD_Kohaku_chanz/Utc_sum_humanoid.fbx";
        private const float HipsHeight = 100f;

        private string _folder;
        private string _modelPath;

        private ModelImporter Importer => (ModelImporter)AssetImporter.GetAtPath(_modelPath);
        private GameObject Model => AssetDatabase.LoadAssetAtPath<GameObject>(_modelPath);

        [SetUp]
        public void CreateFolder()
        {
            string folderName = "HumanoidAvatar_" + Guid.NewGuid().ToString("N");
            Assert.That(AssetDatabase.CreateFolder("Assets", folderName), Is.Not.Empty);
            _folder = "Assets/" + folderName;
            _modelPath = _folder + "/model.fbx";
        }

        [TearDown]
        public void DeleteFolder()
        {
            if (_folder != null) Assert.That(AssetDatabase.DeleteAsset(_folder), Is.True, "검증용 에셋 정리 실패");
            _folder = null;
        }

        [Test]
        public void Given_UnreadableModel_When_EnsuringAvatar_Then_EnablesReadWriteAndHumanoid()
        {
            if (!File.Exists(SourceModel)) Assert.Ignore("검증용 사람형 FBX가 없습니다.");
            File.Copy(SourceModel, _modelPath);
            AssetDatabase.ImportAsset(_modelPath, ImportAssetOptions.ForceSynchronousImport);
            ModelImporter importer = Importer;
            importer.isReadable = false;
            importer.SaveAndReimport();

            EditorHumanoidAvatarConfigurator.EnsureHumanoidAvatar(_modelPath);

            Assert.That(Importer.isReadable, Is.True);
            Assert.That(Importer.animationType, Is.EqualTo(ModelImporterAnimationType.Human));
        }

        // 본 이름이 프로젝트의 명명 규칙에 맞지 않으면 Unity가 스스로 본을 연결함.
        [TestCase("", true)]
        [TestCase("Rig_", false)]
        public void Given_FileWithMotion_When_EnsuringAvatar_Then_UsesOriginalPoseInsteadOfFirstFrame(
            string bonePrefix, bool matchesNamingRule)
        {
            ImportWithMotion(bonePrefix);
            Assert.That(MeasureLargestTurn(ReadModelPose()), Is.GreaterThan(20f), "첫 프레임이 원래 자세와 달라야 회귀를 확인할 수 있음");
            Assert.That(TryConnectBonesByName(out _), Is.EqualTo(matchesNamingRule));

            EditorHumanoidAvatarConfigurator.EnsureHumanoidAvatar(_modelPath);

            Assert.That(Model.GetComponent<Animator>().isHuman, Is.True);
            Assert.That(MeasureLargestTurn(Importer.humanDescription.skeleton), Is.LessThan(0.1f));
            Assert.That(MeasureLargestTurn(ReadModelPose()), Is.LessThan(0.1f), "재생 전 캐릭터도 첫 프레임이 아닌 원래 자세로 서 있어야 함");
            AssertRunningAgainKeepsSettings();
        }

        [Test]
        public void Given_FileInAPoseWithoutMotion_When_EnsuringAvatar_Then_StoresTPoseOnlyAsReference()
        {
            ImportInAPose();

            EditorHumanoidAvatarConfigurator.EnsureHumanoidAvatar(_modelPath);

            Assert.That(MeasureLargestTurn(Importer.humanDescription.skeleton), Is.LessThan(0.1f));
            Assert.That(MeasureLargestTurn(ReadModelPose()), Is.GreaterThan(40f), "캐릭터가 서 있는 원래 자세는 바꾸지 않아야 함");
            Assert.That(Importer.importAnimation, Is.True, "동작이 없는 파일은 설정을 바꿔 다시 계산하게 하지 않아야 함");
            AssertRunningAgainKeepsSettings();
        }

        // 이전 버전은 이름 규칙으로 연결할 때 모델이 놓인 자세를 그대로 기준 자세로 저장했음.
        [TestCase(true)]
        [TestCase(false)]
        public void Given_ModelPoseStoredAsReference_When_EnsuringAvatar_Then_RebuildsOnlyReferencePose(bool hasMotion)
        {
            if (hasMotion) ImportWithMotion();
            else ImportInAPose();
            Assert.That(TryConnectBonesByName(out HumanDescription before), Is.True);
            before.upperArmTwist = 0.4f;
            before.human[0].limit = new HumanLimit { min = Vector3.one * -12f, max = Vector3.one * 14f, axisLength = 0.2f };
            Store(before);

            EditorHumanoidAvatarConfigurator.EnsureHumanoidAvatar(_modelPath);

            HumanDescription after = Importer.humanDescription;
            Assert.That(MeasureLargestTurn(after.skeleton), Is.LessThan(0.1f));
            Assert.That(after.human, Is.EqualTo(before.human));
            Assert.That(after.upperArmTwist, Is.EqualTo(before.upperArmTwist));
            AssertRunningAgainKeepsSettings();
        }

        [Test]
        public void Given_RebuildStoppedAfterFirstSave_When_EnsuringAvatar_Then_FinishesRebuild()
        {
            ImportWithMotion();
            Assert.That(TryConnectBonesByName(out HumanDescription wrong), Is.True);
            Store(wrong);
            StopAfterFirstSave();
            Assert.That(Importer.importAnimation, Is.False, "동작을 빼고 저장한 직후의 상태여야 함");

            EditorHumanoidAvatarConfigurator.EnsureHumanoidAvatar(_modelPath);

            Assert.That(MeasureLargestTurn(Importer.humanDescription.skeleton), Is.LessThan(0.1f));
            AssertRunningAgainKeepsSettings();
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Given_HandTunedReference_When_EnsuringAvatar_Then_KeepsIt(bool hasMotion)
        {
            if (hasMotion) ImportWithMotion();
            else ImportInAPose();
            Assert.That(TryConnectBonesByName(out HumanDescription tuned), Is.True);
            // 모델이 놓인 자세와 다른 기준 자세는 T자세가 아니어도 사람이 맞춘 값으로 봄.
            int tunedIndex = Array.FindIndex(tuned.skeleton, bone => bone.name == "LeftUpperArm");
            tuned.skeleton[tunedIndex].rotation *= Quaternion.Euler(0f, 0f, 10f);
            Store(tuned);
            SkeletonBone[] stored = Importer.humanDescription.skeleton;

            EditorHumanoidAvatarConfigurator.EnsureHumanoidAvatar(_modelPath);

            Assert.That(Importer.humanDescription.skeleton, Is.EqualTo(stored));
            AssertRunningAgainKeepsSettings();
        }

        // 원래 자세는 모든 마디의 회전이 0인 T자세이고, 첫 프레임은 팔을 내리고 비틀며 발을 돌린 자세임.
        private void ImportWithMotion(string bonePrefix = "")
        {
            TestMotionFbx.Write(_modelPath, HipsHeight,
                ("LeftUpperArm", new Vector3(30f, 0f, -45f)),
                ("RightUpperArm", new Vector3(30f, 0f, 45f)),
                ("LeftFoot", new Vector3(0f, 25f, 0f)));
            File.WriteAllText(_modelPath, File.ReadAllText(_modelPath).Replace("Model::", "Model::" + bonePrefix));
            AssetDatabase.ImportAsset(_modelPath, ImportAssetOptions.ForceSynchronousImport);
        }

        private void ImportInAPose()
        {
            TestMotionFbx.WriteWithoutMotion(_modelPath, HipsHeight,
                ("LeftUpperArm", new Vector3(0f, 0f, -45f)),
                ("RightUpperArm", new Vector3(0f, 0f, 45f)));
            AssetDatabase.ImportAsset(_modelPath, ImportAssetOptions.ForceSynchronousImport);
        }

        private bool TryConnectBonesByName(out HumanDescription description)
        {
            return EditorHumanoidClipImportConfigurator.TryBuildFallbackHumanDescription(
                Model, Importer.humanDescription, out description);
        }

        private void Store(HumanDescription description)
        {
            ModelImporter importer = Importer;
            importer.isReadable = true;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.humanDescription = description;
            importer.SaveAndReimport();
        }

        // 원래 자세를 읽었다는 기록은 첫 저장과 마지막 저장 사이에 나오므로, 그때의 설정 파일로 되돌림.
        private void StopAfterFirstSave()
        {
            string firstSave = null;
            void KeepFirstSave(string message, string stackTrace, LogType type)
            {
                if (message.Contains("기준 자세를 만듦")) firstSave = File.ReadAllText(_modelPath + ".meta");
            }

            Application.logMessageReceived += KeepFirstSave;
            try
            {
                EditorHumanoidAvatarConfigurator.EnsureHumanoidAvatar(_modelPath);
            }
            finally
            {
                Application.logMessageReceived -= KeepFirstSave;
            }

            string finished = File.ReadAllText(_modelPath + ".meta");
            Assert.That(firstSave, Is.Not.Null.And.Not.EqualTo(finished), "마지막 저장 전의 설정을 읽지 못함");
            File.WriteAllText(_modelPath + ".meta", firstSave);
            AssetDatabase.ImportAsset(_modelPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        }

        private void AssertRunningAgainKeepsSettings()
        {
            string settings = File.ReadAllText(_modelPath + ".meta");
            EditorHumanoidAvatarConfigurator.EnsureHumanoidAvatar(_modelPath);
            Assert.That(File.ReadAllText(_modelPath + ".meta"), Is.EqualTo(settings), "재실행 시 같은 설정을 변경하지 않아야 함");
        }

        private SkeletonBone[] ReadModelPose()
        {
            return Model.GetComponentsInChildren<Transform>(true)
                .Select(bone => new SkeletonBone { name = bone.name, rotation = bone.localRotation }).ToArray();
        }

        private static float MeasureLargestTurn(SkeletonBone[] skeleton)
        {
            return skeleton.Max(bone => Quaternion.Angle(bone.rotation, Quaternion.identity));
        }
    }
}
