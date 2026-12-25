using System;
using System.Linq;
using System.Reflection;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Tests.Editor.FBXImporter
{
    /// <summary>
    /// 앞꿈치로 디딘 신발의 모양(버틸 때 곧게, 옮길 때 상한까지만 접힘)이 실제 재생 자세에 적용되고 깨끗이 되돌려지는지 검증함.
    /// 각을 정하는 규칙 자체는 ClipFootRollSolverTests가 계산 단위로 검증함.
    /// </summary>
    // 12,468프레임 클립을 한 번만 준비해 함께 쓰지만, 전 프레임 탐색이 기본 제한 180초를 넘길 수 있어 제한을 늘림.
    [Timeout(900000)]
    public class ClipFootRollPlaybackTests
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static |
            BindingFlags.Public | BindingFlags.NonPublic;
        private const string LongClipPath = "Assets/Resources/Import_FBX/satisfaction_2.fbx";
        private const string FlexibleShoeModelPath =
            "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";
        private const string ShortClipPath = "Assets/Resources/Import_FBX/Snake Hip Hop Dance.fbx";
        private const string BoneKeepingModelPath = "Assets/_ManualReference/Models/TestModel/testPrefab.prefab";
        // 꺾인 각이 33도부터 발이 부러진 것처럼 보인다는 판정(2026-12-25)보다 낮게 둔 상한.
        private const float BendLimitDegrees = 30f;

        private Playback _playback;

        [OneTimeSetUp]
        public void PreparePlayback() => _playback = new Playback(FlexibleShoeModelPath, LongClipPath);

        [OneTimeTearDown]
        public void ReleasePlayback() => _playback?.Dispose();

        // 고치기 전에는 발가락만 바닥에 붙은 채 신발이 발볼에서 21~51도 꺾여 있던 장면들.
        [TestCase(0, 449)]
        [TestCase(0, 1400)]
        [TestCase(0, 2107)]
        [TestCase(1, 1215)]
        [TestCase(1, 1620)]
        [TestCase(1, 4930)]
        [TestCase(1, 12100)]
        public void Given_FootHeldOnBall_When_Seeking_Then_ShoeIsStraight(int side, int frame)
        {
            _playback.Seek(frame);
            float bend = _playback.MeasureBend(side);
            float sourceBend = _playback.MeasureUncorrected(() => _playback.MeasureBend(side));

            Assert.That(sourceBend, Is.GreaterThan(20f), "보정 전에는 발볼이 크게 꺾여 있어야 의미 있는 장면임");
            Assert.That(Mathf.Abs(bend), Is.LessThan(1f), "앞꿈치로 버티는 동안 신발이 곧아야 함");
        }

        [Test]
        public void Given_AllFrames_When_Seeking_Then_BendStaysBetweenStraightAndLimit()
        {
            float worst = 0f, worstSource = 0f, worstCurl = 0f;
            int worstFrame = -1, curlFrame = -1;
            for (int frame = 0; frame <= _playback.LastFrame; frame++)
            {
                _playback.Seek(frame);
                for (int side = 0; side < 2; side++)
                {
                    float bend = _playback.MeasureBend(side);
                    if (bend > worst) { worst = bend; worstFrame = frame; }
                    bool isOutsideUsualRange = bend > BendLimitDegrees - 1f || bend < -0.5f;
                    if (!isOutsideUsualRange) continue;
                    float source = _playback.MeasureUncorrected(() => _playback.MeasureBend(side));
                    worstSource = Mathf.Max(worstSource, source);
                    // 원본에서 이미 바닥 쪽으로 굽은 발가락은 그대로 두므로, 그보다 더 굽은 양만 셈.
                    float curl = Mathf.Min(source, 0f) - bend;
                    if (curl > worstCurl) { worstCurl = curl; curlFrame = frame; }
                }
            }

            Assert.That(worst, Is.LessThan(BendLimitDegrees + 0.5f), $"f{worstFrame}에서 발볼이 상한보다 꺾임");
            Assert.That(worstSource, Is.GreaterThan(BendLimitDegrees), "보정 전에 상한을 넘던 장면이 있어야 의미 있는 검증임");
            Assert.That(worstCurl, Is.LessThan(0.5f), $"f{curlFrame}에서 발가락이 원본보다 바닥 쪽으로 굽음");
        }

        [Test]
        public void Given_AllFrames_When_Seeking_Then_ShoeNeverSinksBelowFloor()
        {
            // 이 클립의 왼발은 뒤꿈치를 든 채 시작함. 그 자세에서 밑창 점을 고르던 때는 뒤꿈치가 빠져,
            // 뒤꿈치부터 딛는 장면(f3074, f5990)에서 1cm 넘게 박혔음.
            float lowest = 0f;
            int lowestFrame = -1;
            for (int frame = 0; frame <= _playback.LastFrame; frame++)
            {
                _playback.Seek(frame);
                float height = Mathf.Min(_playback.MeasureLowestShoePoint(0), _playback.MeasureLowestShoePoint(1));
                if (height < lowest) { lowest = height; lowestFrame = frame; }
            }

            Assert.That(lowest, Is.GreaterThan(-0.002f), $"f{lowestFrame}에서 신발이 바닥에 박힘");
        }

        [Test]
        public void Given_GroundResponseOff_When_Seeking_Then_FootAndToesReturnToUncorrectedPose()
        {
            _playback.Seek(449);
            Quaternion[] corrected = _playback.CaptureFootRotations();
            Quaternion[] uncorrected = null;
            _playback.MeasureUncorrected(() => { uncorrected = _playback.CaptureFootRotations(); return 0f; });
            Assert.That(MaximumAngle(corrected, uncorrected), Is.GreaterThan(10f), "보정이 발이나 발가락을 실제로 돌리는 장면이어야 함");

            _playback.Invoke("SetGroundResponseEnabled", false);
            Assert.That(MaximumAngle(_playback.CaptureFootRotations(), uncorrected), Is.LessThan(0.01f),
                "하체 보정을 끄면 발과 발가락도 보정 전 자세여야 함");

            _playback.Invoke("SetGroundResponseEnabled", true);
            Assert.That(MaximumAngle(_playback.CaptureFootRotations(), corrected), Is.LessThan(0.01f),
                "다시 켜면 보정한 발과 발가락 자세로 돌아와야 함");
        }

        [Test]
        public void Given_ModelKeepingUnchangedBones_When_SeekingRepeatedly_Then_FootAndToesDoNotAccumulate()
        {
            // 재생기는 값이 바뀌지 않은 본을 다시 쓰지 않으므로, 더한 각을 되돌리지 않으면 같은 프레임을 볼 때마다 쌓임.
            using var playback = new Playback(BoneKeepingModelPath, ShortClipPath);
            int frame = Enumerable.Range(0, playback.LastFrame + 1).OrderByDescending(candidate =>
            {
                playback.Seek(candidate);
                Quaternion[] corrected = playback.CaptureFootRotations();
                return playback.MeasureUncorrected(() => MaximumAngle(corrected, playback.CaptureFootRotations()));
            }).First();
            playback.Seek(frame);
            Quaternion[] first = playback.CaptureFootRotations();
            Assert.That(playback.MeasureUncorrected(() => MaximumAngle(first, playback.CaptureFootRotations())),
                Is.GreaterThan(3f), "보정이 발이나 발가락을 실제로 돌리는 장면이어야 함");

            for (int i = 0; i < 20; i++)
                playback.Seek(frame);
            Assert.That(MaximumAngle(playback.CaptureFootRotations(), first), Is.LessThan(0.01f), "같은 프레임을 다시 봐도 각이 쌓이지 않아야 함");

            playback.Seek(0);
            playback.Invoke("RestoreCurrentPose");
            playback.Seek(frame);
            Assert.That(MaximumAngle(playback.CaptureFootRotations(), first), Is.LessThan(0.01f), "다른 프레임에 다녀와도 같은 자세여야 함");
        }

        private static float MaximumAngle(Quaternion[] a, Quaternion[] b) =>
            Enumerable.Range(0, a.Length).Max(i => Quaternion.Angle(a[i], b[i]));

        // 실제 재생 경로로 준비한 캐릭터 하나. 신발이 꺾인 각은 메시가 만들어진 자세의 앞쪽 방향으로 잼.
        private sealed class Playback : IDisposable
        {
            private readonly GameObject _floor, _pipelineObject, _target, _imported;
            private readonly object _controller;
            private readonly Transform[] _feet, _toes;
            private readonly Vector3[] _footForwards = new Vector3[2], _toesForwards = new Vector3[2], _footUps = new Vector3[2];
            private readonly HumanoidShoeVertices[] _shoes;
            private readonly float _frameRate;

            internal int LastFrame { get; }

            internal Playback(string modelPath, string clipPath)
            {
                GameObject clipModelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(clipPath);
                GameObject modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
                if (clipModelAsset == null || modelAsset == null)
                    Assert.Ignore("로컬 FBX 입력이 없는 환경에서는 회귀 검증을 생략함");
                AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(clipPath).OfType<AnimationClip>()
                    .First(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal));
                _frameRate = clip.frameRate;
                LastFrame = Mathf.FloorToInt(clip.length * clip.frameRate);

                _floor = new GameObject("디딘 신발 모양 검증 바닥") { hideFlags = HideFlags.HideAndDontSave };
                _floor.transform.position = new Vector3(0f, -0.05f, 0f);
                _floor.AddComponent<BoxCollider>().size = new Vector3(40f, 0.1f, 40f);
                _pipelineObject = new GameObject("디딘 신발 모양 검증") { hideFlags = HideFlags.HideAndDontSave };
                var pipeline = _pipelineObject.AddComponent<FBXMotionPipeline>();
                _target = Object.Instantiate(modelAsset);
                // 비활성으로 저장된 모델은 Animator가 본을 쓰지 않아 멈춘 자세만 검증하게 되므로 켬.
                _target.SetActive(true);
                _imported = Object.Instantiate(clipModelAsset);
                _target.hideFlags = _imported.hideFlags = HideFlags.HideAndDontSave;
                foreach (MonoBehaviour script in _target.GetComponentsInChildren<MonoBehaviour>(true))
                    script.enabled = false;
                Animator animator = _target.GetComponentInChildren<Animator>(true);
                animator.enabled = true;
                pipeline.targetCharacter = _target;
                InvokeOn(pipeline, "PrepareRuntimeHumanoidPlayback", animator, clip, "runtime-motion", _imported, clipPath);
                _controller = typeof(FBXMotionPipeline).GetField("_humanoidMotionPlaybackController", Flags).GetValue(pipeline);
                bool isPlanActive = (bool)_controller.GetType().GetProperty("IsClipFootPlanActive", Flags).GetValue(_controller);
                Assert.That(isPlanActive, Is.True, "클립 전체 발 계획 경로가 실제로 쓰여야 함");

                _feet = new[] { animator.GetBoneTransform(HumanBodyBones.LeftFoot), animator.GetBoneTransform(HumanBodyBones.RightFoot) };
                _toes = new[] { animator.GetBoneTransform(HumanBodyBones.LeftToes), animator.GetBoneTransform(HumanBodyBones.RightToes) };
                for (int side = 0; side < 2; side++)
                    CaptureShoeDirections(animator, side);
                SkinnedMeshRenderer[] renderers = animator.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                _shoes = new[]
                {
                    HumanoidShoeVertices.Collect(animator, renderers, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes),
                    HumanoidShoeVertices.Collect(animator, renderers, HumanBodyBones.RightFoot, HumanBodyBones.RightToes),
                };
            }

            internal void Seek(int frame) => Invoke("Seek", frame / _frameRate);

            internal object Invoke(string name, params object[] args) => InvokeOn(_controller, name, args);

            // 발 쪽과 발가락 쪽 신발의 앞 방향이 옆에서 볼 때 벌어진 각(도). 양수면 발등 쪽으로 꺾임.
            internal float MeasureBend(int side)
            {
                Vector3 forward = _feet[side].TransformDirection(_footForwards[side]);
                Vector3 lateral = Vector3.Cross(_feet[side].TransformDirection(_footUps[side]), forward);
                Vector3 toesForward = Vector3.ProjectOnPlane(_toes[side].TransformDirection(_toesForwards[side]), lateral);
                return -Vector3.SignedAngle(forward, toesForward, lateral);
            }

            // 신발 정점 전체에서 가장 낮은 점의 높이(m). 바닥은 0임.
            internal float MeasureLowestShoePoint(int side)
            {
                HumanoidShoeVertices shoe = _shoes[side];
                Matrix4x4 foot = _feet[side].localToWorldMatrix * shoe.FootBind.inverse;
                Matrix4x4 toes = _toes[side].localToWorldMatrix * shoe.ToesBind.inverse;
                float lowest = float.PositiveInfinity;
                for (int i = 0; i < shoe.Worlds.Count; i++)
                    lowest = Mathf.Min(lowest, Mathf.Lerp(foot.MultiplyPoint3x4(shoe.Worlds[i]).y,
                        toes.MultiplyPoint3x4(shoe.Worlds[i]).y, shoe.ToeShares[i]));
                return lowest;
            }

            internal Quaternion[] CaptureFootRotations() =>
                new[] { _feet[0].rotation, _toes[0].rotation, _feet[1].rotation, _toes[1].rotation };

            // 발 계획을 적용하기 전 자세에서 값을 재고, 적용한 자세로 돌려놓음.
            internal float MeasureUncorrected(Func<float> measure)
            {
                float value = 0f;
                Action capture = () => value = measure();
                Assert.That((bool)Invoke("TryCapturePoseBeforeFootStabilization", capture), Is.True);
                return value;
            }

            public void Dispose()
            {
                Object.DestroyImmediate(_imported);
                Object.DestroyImmediate(_target);
                Object.DestroyImmediate(_pipelineObject);
                Object.DestroyImmediate(_floor);
            }

            private void CaptureShoeDirections(Animator animator, int side)
            {
                Vector3 up = animator.transform.up;
                foreach (SkinnedMeshRenderer renderer in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    int foot = Array.IndexOf(renderer.bones, _feet[side]), toes = Array.IndexOf(renderer.bones, _toes[side]);
                    if (renderer.sharedMesh == null || foot < 0 || toes < 0) continue;
                    Matrix4x4[] bindposes = renderer.sharedMesh.bindposes;
                    Vector3 meshUp = renderer.transform.InverseTransformDirection(up);
                    Vector3 toToes = bindposes[toes].inverse.GetColumn(3) - bindposes[foot].inverse.GetColumn(3);
                    Vector3 meshForward = Vector3.ProjectOnPlane(toToes, meshUp);
                    _footForwards[side] = bindposes[foot].MultiplyVector(meshForward).normalized;
                    _footUps[side] = bindposes[foot].MultiplyVector(meshUp).normalized;
                    _toesForwards[side] = bindposes[toes].MultiplyVector(meshForward).normalized;
                    return;
                }
                Assert.Fail("발과 발가락 뼈를 함께 쓰는 신발 메시를 찾지 못함");
            }

            private static object InvokeOn(object target, string name, params object[] args) =>
                target.GetType().GetMethod(name, Flags).Invoke(target, args);
        }
    }
}
