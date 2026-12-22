using FbxMotion.FBXImporter;
using FbxMotion.Settings;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Tests.Editor.Settings
{
    public class FbxSessionProgressViewTests
    {
        private GameObject _root;
        private FBXMotionPipeline _pipeline;
        private Slider _slider;
        private TextMeshProUGUI _label;
        private FbxSessionProgressView _view;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Session Progress Test", typeof(RectTransform), typeof(Canvas));
            _pipeline = CreateChild("Pipeline").AddComponent<FBXMotionPipeline>();
            _slider = CreateChild("Slider").AddComponent<Slider>();
            _label = CreateChild("Label").AddComponent<TextMeshProUGUI>();
            _view = _root.AddComponent<FbxSessionProgressView>();
            var serialized = new SerializedObject(_view);
            serialized.FindProperty("_pipeline").objectReferenceValue = _pipeline;
            serialized.FindProperty("_progressSlider").objectReferenceValue = _slider;
            serialized.FindProperty("_statusLabel").objectReferenceValue = _label;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
        }

        [Test]
        public void Given_NoSessionMessage_When_Refreshing_Then_ShowsSelectionGuide()
        {
            _view.Refresh();

            Assert.That(_slider.value, Is.Zero);
            Assert.That(_label.text, Is.EqualTo("FBX를 선택하세요"));
        }

        [Test]
        public void Given_SessionStateChanges_When_Refreshing_Then_ShowsLatestProgressAndMessage()
        {
            _pipeline.SetSessionState(FBXMotionPipeline.FBXSessionState.Copied, "복제 완료", 0.15f, shouldLog: false);
            _view.Refresh();
            Assert.That(_slider.value, Is.EqualTo(0.15f).Within(0.0001f));
            Assert.That(_label.text, Is.EqualTo("복제 완료"));

            _pipeline.SetSessionState(FBXMotionPipeline.FBXSessionState.Failed, "불러오기 실패", 0f, shouldLog: false);
            _view.Refresh();
            Assert.That(_slider.value, Is.Zero);
            Assert.That(_label.text, Is.EqualTo("오류: 불러오기 실패"));
        }

        [Test]
        public void Given_MissingFileFailure_When_Refreshing_Then_ShowsOnlyFileName()
        {
            _pipeline.SetSessionState(
                FBXMotionPipeline.FBXSessionState.Failed,
                "FBX 파일을 찾을 수 없습니다: C:\\motion\\dance.fbx",
                0f,
                shouldLog: false);

            _view.Refresh();

            Assert.That(_label.text, Is.EqualTo("오류: FBX 파일을 찾을 수 없습니다:\ndance.fbx"));
        }

        [TestCase("영상 저장 완료: D:\\Video\\2026\\dance.mp4", "영상 저장 완료:\ndance.mp4")]
        [TestCase("재생 속도: 1.5배", "재생 속도: 1.5배")]
        public void Given_ReadyMessage_When_Refreshing_Then_ShortensOnlyTrailingPath(string status, string expected)
        {
            _pipeline.SetSessionState(
                FBXMotionPipeline.FBXSessionState.Ready, status, 1f, shouldLog: false);

            _view.Refresh();

            Assert.That(_label.text, Is.EqualTo(expected));
        }

        private GameObject CreateChild(string name)
        {
            var child = new GameObject(name, typeof(RectTransform));
            child.transform.SetParent(_root.transform, false);
            return child;
        }
    }
}
