using System;
using System.Linq;
using System.Reflection;
using Fbx2Vmd.FBXImporter;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Tests.Editor.Settings
{
    public class HumanoidMotionPlaybackControlsViewTests
    {
        private const string TargetAssetPath =
            "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
        private const string ClipAssetPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";

        [Test]
        public void Given_ImportButtonTemplate_When_BuildingPlaybackControls_Then_CreatesIsolatedKoreanButtons()
        {
            var canvasObject = new GameObject(
                "Playback Controls Canvas",
                typeof(RectTransform),
                typeof(Canvas));
            var pipelineObject = new GameObject("Playback Controls Pipeline");
            pipelineObject.SetActive(false);

            try
            {
                Button template = CreateButtonTemplate(canvasObject.transform);
                Button legacyRecordButton = CreateLegacyRecordButton(canvasObject.transform);
                int importInvocationCount = 0;
                template.onClick.AddListener(() => importInvocationCount++);
                FBXVmdPipeline pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();

                Type viewType = typeof(RecordingSetting).Assembly.GetType(
                    "Fbx2Vmd.Settings.HumanoidMotionPlaybackControlsView",
                    throwOnError: false);
                Assert.That(viewType, Is.Not.Null,
                    "씬 저장 없이 재생 버튼을 만드는 전용 View가 필요합니다.");
                MethodInfo ensureMethod = viewType.GetMethod(
                    "Ensure",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.That(ensureMethod, Is.Not.Null, "Ensure 메서드가 필요합니다.");

                object view = ensureMethod.Invoke(null, new object[] { pipeline, template });

                Assert.That(view, Is.Not.Null);
                Button playPauseButton = FindButton(
                    canvasObject,
                    "FBX_PlayPause_Button");
                Button recordButton = FindButton(canvasObject, "FBX_Record_Button");
                Button stopButton = FindButton(canvasObject, "FBX_Stop_Button");
                Slider timelineSlider = FindSlider(canvasObject, "FBX_Timeline_Slider");
                Assert.That(ReadLabel(playPauseButton), Is.EqualTo("재생"));
                Assert.That(ReadLabel(recordButton), Is.EqualTo("녹화"));
                Assert.That(ReadLabel(stopButton), Is.EqualTo("정지"));
                AssertReadableKoreanLabel(playPauseButton.GetComponentInChildren<TextMeshProUGUI>(true));
                AssertReadableKoreanLabel(recordButton.GetComponentInChildren<TextMeshProUGUI>(true));
                AssertReadableKoreanLabel(stopButton.GetComponentInChildren<TextMeshProUGUI>(true));
                AssertReadableKoreanLabel(
                    timelineSlider.GetComponentInChildren<TextMeshProUGUI>(true));
                Assert.That(recordButton.interactable, Is.False);
                Assert.That(timelineSlider.wholeNumbers, Is.True);
                Assert.That(timelineSlider.interactable, Is.False);
                Assert.That(legacyRecordButton.gameObject.activeSelf, Is.False,
                    "에디터 직접 재생에서는 기존 VMD 녹화 버튼이 중복 노출되면 안 됩니다.");

                playPauseButton.onClick.Invoke();
                recordButton.onClick.Invoke();
                stopButton.onClick.Invoke();
                Assert.That(importInvocationCount, Is.Zero,
                    "복제한 재생 제어가 FBX 임포트 콜백을 함께 실행하면 안 됩니다.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(pipelineObject);
                UnityEngine.Object.DestroyImmediate(canvasObject);
            }
        }

        [Test]
        public void Given_ImportRefreshClearedCallbacks_When_EnsuringAgain_Then_PlayButtonStartsPreparedMotion()
        {
            var canvasObject = new GameObject(
                "Playback Callback Recovery Canvas",
                typeof(RectTransform),
                typeof(Canvas));
            var pipelineObject = new GameObject("Playback Callback Recovery Pipeline");
            pipelineObject.SetActive(false);
            GameObject target = InstantiateTarget();

            try
            {
                Button template = CreateButtonTemplate(canvasObject.transform);
                FBXVmdPipeline pipeline = pipelineObject.AddComponent<FBXVmdPipeline>();
                pipeline.targetCharacter = target;
                Type viewType = typeof(RecordingSetting).Assembly.GetType(
                    "Fbx2Vmd.Settings.HumanoidMotionPlaybackControlsView",
                    throwOnError: true);
                MethodInfo ensureMethod = viewType.GetMethod(
                    "Ensure",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                ensureMethod.Invoke(null, new object[] { pipeline, template });

                MethodInfo prepareMethod = typeof(FBXVmdPipeline).GetMethod(
                    "PrepareEditorHumanoidPlayback",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Assert.That(prepareMethod, Is.Not.Null);
                prepareMethod.Invoke(
                    pipeline,
                    new object[]
                    {
                        RequireHumanoidAnimator(target),
                        LoadHumanoidClip(),
                        "satisfaction_2",
                        null
                    });

                Button playPauseButton = FindButton(
                    canvasObject,
                    "FBX_PlayPause_Button");
                Slider timelineSlider = FindSlider(canvasObject, "FBX_Timeline_Slider");
                playPauseButton.onClick = new Button.ButtonClickedEvent();

                ensureMethod.Invoke(null, new object[] { pipeline, template });
                Assert.That(timelineSlider.interactable, Is.True);
                AssertTimelineLabelSupportsLongText(
                    timelineSlider.GetComponentInChildren<TextMeshProUGUI>(true));
                int requestedFrameIndex = Math.Min(30, pipeline.ImportedMotionLastFrameIndex);
                timelineSlider.value = requestedFrameIndex;
                Assert.That(pipeline.ImportedMotionCurrentFrameIndex,
                    Is.EqualTo(requestedFrameIndex));
                Assert.That(pipeline.IsImportedMotionPlaying, Is.False,
                    "프레임 탐색은 자세 검토를 위해 정지 상태를 유지해야 합니다.");
                playPauseButton.onClick.Invoke();

                Assert.That(
                    pipeline.IsImportedMotionPlaying || pipeline.IsPreparingImportedMotionCorrection,
                    Is.True,
                    "FBX 재임포트로 런타임 콜백이 사라져도 재생 버튼 연결을 복구해야 합니다. " +
                    "Native 표면 보정이 필요한 모델은 준비 큐에 재생 요청이 등록돼야 합니다.");

                if (pipeline.IsPreparingImportedMotionCorrection)
                {
                    // 전체 프레임 준비는 EditMode timeout을 넘기므로 드라이버를
                    // 준비 완료 상태로 두고 pending 요청 소비→재생 전환만 검증한다.
                    ForceNativeSkinningDriverReady(pipeline);
                    TickNativeSkinningCorrectionPreparation(pipeline);
                }
                Assert.That(pipeline.IsImportedMotionPlaying, Is.True,
                    "준비 완료 후에는 등록된 재생 요청이 실제 재생으로 이어져야 합니다.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(pipelineObject);
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(canvasObject);
            }
        }

        private static void ForceNativeSkinningDriverReady(FBXVmdPipeline pipeline)
        {
            Component driver = GetNativeSkinningDriver(pipeline);
            Type driverType = driver.GetType();
            MethodInfo cancelMethod = driverType.GetMethod(
                "CancelPreparation",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(cancelMethod, Is.Not.Null, "드라이버 준비 취소 메서드가 필요합니다.");
            cancelMethod.Invoke(driver, null);

            PropertyInfo isReadyProperty = driverType.GetProperty(
                "IsReady",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(isReadyProperty?.GetSetMethod(true), Is.Not.Null,
                "드라이버 준비 상태 setter가 필요합니다.");
            isReadyProperty.SetValue(driver, true);
        }

        [Test]
        public void SurfaceCorrectionFailure_ExplicitDisableAllowsPlayback_EnableRestoresGate()
        {
            var host = new GameObject("Surface Correction Toggle Test");
            host.SetActive(false);
            GameObject target = InstantiateTarget();
            try
            {
                var pipeline = host.AddComponent<FBXVmdPipeline>();
                pipeline.targetCharacter = target;
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                typeof(FBXVmdPipeline).GetMethod("PrepareEditorHumanoidPlayback", flags).Invoke(pipeline,
                    new object[] { RequireHumanoidAnimator(target), LoadHumanoidClip(), "satisfaction_2", null });
                typeof(FBXVmdPipeline).GetField("_nativeSkinningCorrectionSetupError", flags).SetValue(pipeline, "표면 보정 실패 재현");
                Assert.That(pipeline.TryPlayImportedMotion(), Is.False);
                MethodInfo toggle = typeof(FBXVmdPipeline).GetMethod("TrySetNativeSkinningCorrectionEnabled", flags);
                Assert.That(toggle, Is.Not.Null);
                Assert.That(toggle.Invoke(pipeline, new object[] { false }), Is.EqualTo(true));
                Assert.That(pipeline.TryPlayImportedMotion(), Is.True);
                Assert.That(pipeline.IsImportedMotionPlaying, Is.True);
                Assert.That(pipeline.IsPreparingImportedMotionCorrection, Is.False);
                Assert.That(pipeline.TryPauseImportedMotion(), Is.True);
                Assert.That(pipeline.TryStopImportedMotion(), Is.True);
                Assert.That(pipeline.ImportedMotionCurrentFrameIndex, Is.Zero);
                Assert.That(toggle.Invoke(pipeline, new object[] { true }), Is.EqualTo(true));
                Assert.That(pipeline.TryPlayImportedMotion(), Is.False, "보정 재활성 시 실패 기준을 다시 적용해야 함");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        [Test]
        // 12,468프레임 클립 준비를 두 번 해 약 170초가 걸림(준비 1회 약 80초, 기본 제한 180초에 근접).
        [Timeout(600000)]
        public void SurfaceCorrectionDisabled_WhenPreparingNextMotion_StaysDisabledAndSkipsPreparation()
        {
            var host = new GameObject("Surface Correction Persist Test");
            host.SetActive(false);
            GameObject target = InstantiateTarget();
            try
            {
                var pipeline = host.AddComponent<FBXVmdPipeline>();
                pipeline.targetCharacter = target;
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                MethodInfo prepare = typeof(FBXVmdPipeline).GetMethod("PrepareEditorHumanoidPlayback", flags);
                object[] prepareArgs = { RequireHumanoidAnimator(target), LoadHumanoidClip(), "satisfaction_2", null };
                prepare.Invoke(pipeline, prepareArgs);
                Assert.That(pipeline.TrySetNativeSkinningCorrectionEnabled(false), Is.True);

                // 하체 비교 작업 중 다시 가져와도 사용자가 끈 표면 보정이 다시 켜지지 않아야 함.
                prepare.Invoke(pipeline, prepareArgs);
                Assert.That(pipeline.IsNativeSkinningCorrectionEnabled, Is.False);
                Assert.That(pipeline.TryPlayImportedMotion(), Is.True);
                Assert.That(pipeline.IsPreparingImportedMotionCorrection, Is.False, "끈 상태에서는 표면 보정 사전 계산을 시작하지 않아야 함");
                Assert.That(pipeline.TryStopImportedMotion(), Is.True);
                Assert.That(pipeline.TrySetNativeSkinningCorrectionEnabled(true), Is.True);
                Assert.That(pipeline.IsNativeSkinningCorrectionEnabled, Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static void TickNativeSkinningCorrectionPreparation(FBXVmdPipeline pipeline)
        {
            MethodInfo tickMethod = typeof(FBXVmdPipeline).GetMethod(
                "TickNativeSkinningCorrectionPreparation",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(tickMethod, Is.Not.Null, "준비 진행 메서드가 필요합니다.");
            tickMethod.Invoke(pipeline, null);
        }

        private static Component GetNativeSkinningDriver(FBXVmdPipeline pipeline)
        {
            FieldInfo driverField = typeof(FBXVmdPipeline).GetField(
                "_nativeSkinningCorrectionPlaybackDriver",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(driverField, Is.Not.Null, "보정 드라이버 필드가 필요합니다.");
            Component driver = driverField.GetValue(pipeline) as Component;
            Assert.That(driver, Is.Not.Null, "준비 중인 보정 드라이버가 필요합니다.");
            return driver;
        }

        private static Button CreateButtonTemplate(Transform parent)
        {
            var buttonObject = new GameObject(
                "FBX_Button",
                typeof(RectTransform),
                typeof(Image),
                typeof(Button));
            buttonObject.transform.SetParent(parent, false);
            var labelObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelObject.transform.SetParent(buttonObject.transform, false);
            labelObject.GetComponent<TextMeshProUGUI>().text = "FBX 임포트";
            return buttonObject.GetComponent<Button>();
        }

        private static Button CreateLegacyRecordButton(Transform parent)
        {
            var buttonObject = new GameObject(
                "MMD_Record_Button",
                typeof(RectTransform),
                typeof(Image),
                typeof(Button));
            buttonObject.transform.SetParent(parent, false);
            var labelObject = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            labelObject.transform.SetParent(buttonObject.transform, false);
            labelObject.GetComponent<TextMeshProUGUI>().text = "MMD_Record";
            return buttonObject.GetComponent<Button>();
        }

        private static Button FindButton(GameObject root, string name)
        {
            Button button = root
                .GetComponentsInChildren<Button>(true)
                .FirstOrDefault(candidate => candidate.name == name);
            Assert.That(button, Is.Not.Null, $"{name} 버튼이 필요합니다.");
            return button;
        }

        private static Slider FindSlider(GameObject root, string name)
        {
            Slider slider = root
                .GetComponentsInChildren<Slider>(true)
                .FirstOrDefault(candidate => candidate.name == name);
            Assert.That(slider, Is.Not.Null, $"{name} 슬라이더가 필요합니다.");
            return slider;
        }

        private static string ReadLabel(Button button)
        {
            TMP_Text label = button.GetComponentInChildren<TMP_Text>(true);
            Assert.That(label, Is.Not.Null, $"{button.name}에 TMP 라벨이 필요합니다.");
            return label.text;
        }

        private static void AssertReadableKoreanLabel(TextMeshProUGUI label)
        {
            Assert.That(label, Is.Not.Null, "한글 표시를 검증할 TMP 라벨이 필요합니다.");
            Type fallbackType = typeof(RecordingSetting).Assembly.GetType(
                "Fbx2Vmd.Settings.KoreanUiTextFallback",
                throwOnError: true);
            MethodInfo isReadableMethod = fallbackType.GetMethod(
                "IsReadable",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(isReadableMethod, Is.Not.Null);
            Assert.That(
                (bool)isReadableMethod.Invoke(null, new object[] { label }),
                Is.True,
                $"{label.transform.parent.name}의 한글 라벨이 실제 글리프로 표시되어야 합니다.");
        }

        private static void AssertTimelineLabelSupportsLongText(TextMeshProUGUI label)
        {
            Assert.That(label, Is.Not.Null, "타임라인 TMP 라벨이 필요합니다.");
            if (label.enabled)
            {
                Assert.That(label.enableAutoSizing, Is.True,
                    "긴 타임라인 문구는 표시 영역에 맞춰 자동 축소되어야 합니다.");
                return;
            }

            Text fallbackText = label.GetComponentInChildren<Text>(true);
            Assert.That(fallbackText, Is.Not.Null, "한글 대체 라벨이 필요합니다.");
            Assert.That(fallbackText.resizeTextForBestFit, Is.True,
                "한글 대체 타임라인 문구도 표시 영역에 맞춰 자동 축소되어야 합니다.");
        }

        private static GameObject InstantiateTarget()
        {
            GameObject source = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(
                TargetAssetPath);
            Assert.That(source, Is.Not.Null, $"기준 모델을 찾을 수 없습니다: {TargetAssetPath}");
            GameObject target = UnityEngine.Object.Instantiate(source);
            target.hideFlags = HideFlags.HideAndDontSave;
            target.SetActive(true);
            return target;
        }

        private static Animator RequireHumanoidAnimator(GameObject target)
        {
            Animator animator = target.GetComponentInChildren<Animator>(true);
            Assert.That(animator, Is.Not.Null);
            Assert.That(animator.avatar != null && animator.avatar.isValid && animator.avatar.isHuman,
                Is.True);
            return animator;
        }

        private static AnimationClip LoadHumanoidClip()
        {
            AnimationClip clip = UnityEditor.AssetDatabase
                .LoadAllAssetsAtPath(ClipAssetPath)
                .OfType<AnimationClip>()
                .FirstOrDefault(candidate => candidate.humanMotion);
            Assert.That(clip, Is.Not.Null, $"Humanoid 클립을 찾을 수 없습니다: {ClipAssetPath}");
            return clip;
        }
    }
}
