using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// Unity Humanoid 클립을 Animator에 직접 재생함. 발 IK를 켜면 발을 원본 모션의 위치에 맞추고, 그 밖의 보정은 하지 않음.
    /// </summary>
    internal sealed class NativeHumanoidAnimationPlayer : IDisposable
    {
        private const string PlayableOutputName = "Native Humanoid Animation";

        private PlayableGraph _graph;
        private AnimationClipPlayable _clipPlayable;
        private Animator _targetAnimator;
        private bool _originalApplyRootMotion;
        private AnimatorCullingMode _originalCullingMode;
        private RuntimeAnimatorController _originalAnimatorController;
        private readonly IEditorRootTranslationSampler _rootTranslationSampler =
            HumanoidPlaybackEditorHooks.CreateRootTranslationSampler?.Invoke();
        private Vector3 _rootPositionAnchor;
        private Quaternion _rootRotationAnchor;
        private bool _hasRootTranslationAnchor;
        private readonly HumanoidFootIk _footIk = new HumanoidFootIk();
        // 발 IK를 켜려면 모델을 한 번 움직여야 하므로 첫 평가까지 미룸. 재생 준비가 대기 자세에서 재는 값(밑창 표본)을 바꾸지 않기 위함.
        private bool _isFootIkPending;
        // 재생 동안 루트에 더한 클립 단위 몸 높이 보정값(m). Dispose에서 되돌림.
        private float _verticalOffset;

        internal bool IsInitialized => _graph.IsValid();

        /// <summary>
        /// 모델의 다리 비율이 원본과 달라도 발이 원본 모션의 위치에 놓이게 다리를 맞출지 여부. 다음 Initialize부터 적용됨.
        /// </summary>
        internal bool UseFootIk { get; set; }

        internal float VerticalOffset => _verticalOffset;

        /// <summary>
        /// 재생 동안 루트 높이를 클립 단위 상수만큼 옮김. 다시 부르면 이전 값을 대체하며 누적하지 않음.
        /// 재생기는 루트 XZ만 갱신하므로 Y에 더한 값은 정리할 때까지 그대로 유지됨.
        /// </summary>
        internal void ApplyVerticalOffset(float offset)
        {
            if (!IsInitialized)
                throw new InvalidOperationException("Native Humanoid 재생기를 먼저 초기화해야 합니다.");
            if (float.IsNaN(offset) || float.IsInfinity(offset))
                throw new ArgumentOutOfRangeException(nameof(offset));
            _targetAnimator.transform.position += Vector3.up * (offset - _verticalOffset);
            _verticalOffset = offset;
        }

        internal bool IsFootIkEnabled =>
            IsInitialized && _clipPlayable.GetApplyFootIK();

        internal bool IsPlayableIkEnabled =>
            IsInitialized && _clipPlayable.GetApplyPlayableIK();

        internal void Initialize(Animator targetAnimator, AnimationClip clip, AnimationClip assetClip = null)
        {
            ValidateTarget(targetAnimator);
            ValidateClip(clip);
            Dispose();
            _targetAnimator = targetAnimator;
            _originalApplyRootMotion = targetAnimator.applyRootMotion;
            _originalCullingMode = targetAnimator.cullingMode;
            _originalAnimatorController = targetAnimator.runtimeAnimatorController;
            _rootPositionAnchor = targetAnimator.transform.position;
            _rootRotationAnchor = targetAnimator.transform.rotation;
            _hasRootTranslationAnchor = _rootTranslationSampler != null;
            _rootTranslationSampler?.Initialize(clip, assetClip ?? clip);
            try
            {
                targetAnimator.applyRootMotion = false;
                targetAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                targetAnimator.runtimeAnimatorController = null;
                _graph = PlayableGraph.Create(nameof(NativeHumanoidAnimationPlayer));
                _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                _clipPlayable = AnimationClipPlayable.Create(_graph, clip);
                _clipPlayable.SetApplyFootIK(false);
                _clipPlayable.SetApplyPlayableIK(false);
                AnimationPlayableOutput output = AnimationPlayableOutput.Create( _graph, PlayableOutputName, targetAnimator);
                output.SetSourcePlayable(_clipPlayable);
                _graph.Play();
                _isFootIkPending = UseFootIk;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void EvaluateAt(float timeSeconds)
        {
            if (!IsInitialized)
            {
                throw new InvalidOperationException(
                    "Native Humanoid 재생기를 먼저 초기화해야 합니다.");
            }

            if (float.IsNaN(timeSeconds) || float.IsInfinity(timeSeconds))
            {
                throw new ArgumentOutOfRangeException(nameof(timeSeconds));
            }

            AnimationClip clip = _clipPlayable.GetAnimationClip();
            double evaluationTime = Mathf.Clamp(timeSeconds, 0f, clip.length);
            _clipPlayable.SetTime(evaluationTime);
            if (_isFootIkPending)
            {
                _isFootIkPending = false;
                _footIk.Enable(_graph, _clipPlayable, _targetAnimator);
            }
            _graph.Evaluate(0f);
            _footIk.RestoreLegLengths();
            ApplyEditorRootTranslation((float)evaluationTime);
        }

        public void Dispose()
        {
            if (_graph.IsValid())
            {
                _graph.Destroy();
            }

            if (_targetAnimator != null)
            {
                _targetAnimator.transform.position -= Vector3.up * _verticalOffset;
                RestoreEditorRootTranslationAnchor();
                _targetAnimator.applyRootMotion = _originalApplyRootMotion;
                _targetAnimator.cullingMode = _originalCullingMode;
                _targetAnimator.runtimeAnimatorController = _originalAnimatorController;
            }

            _clipPlayable = default;
            _footIk.Clear();
            _isFootIkPending = false;
            _targetAnimator = null;
            _originalAnimatorController = null;
            _rootTranslationSampler?.Clear();
            _rootPositionAnchor = Vector3.zero;
            _rootRotationAnchor = Quaternion.identity;
            _hasRootTranslationAnchor = false;
            _verticalOffset = 0f;
        }

        private void ApplyEditorRootTranslation(float timeSeconds)
        {
            if (!_hasRootTranslationAnchor ||
                _targetAnimator == null ||
                _rootTranslationSampler == null ||
                !_rootTranslationSampler.TryEvaluateClipSpaceOffset(
                    timeSeconds,
                    out Vector3 clipSpaceOffset))
            {
                return;
            }

            Vector3 expectedPosition =
                _rootPositionAnchor + _rootRotationAnchor * clipSpaceOffset;
            Vector3 currentPosition = _targetAnimator.transform.position;
            _targetAnimator.transform.position = new Vector3(
                expectedPosition.x,
                currentPosition.y,
                expectedPosition.z);
        }

        private void RestoreEditorRootTranslationAnchor()
        {
            if (!_hasRootTranslationAnchor || _targetAnimator == null)
            {
                return;
            }

            Vector3 currentPosition = _targetAnimator.transform.position;
            _targetAnimator.transform.position = new Vector3(
                _rootPositionAnchor.x,
                currentPosition.y,
                _rootPositionAnchor.z);
        }

        private static void ValidateTarget(Animator targetAnimator)
        {
            if (targetAnimator == null)
            {
                throw new ArgumentNullException(nameof(targetAnimator));
            }

            Avatar avatar = targetAnimator.avatar;
            if (avatar == null || !avatar.isValid || !avatar.isHuman)
            {
                throw new InvalidOperationException(
                    "Unity Native Humanoid 재생에는 유효한 Humanoid Avatar가 필요합니다.");
            }

            // 꺼진 모델은 재생 그래프가 본을 쓰지 않아 멈춘 자세로 준비가 끝나므로 미리 막음.
            if (!targetAnimator.gameObject.activeInHierarchy)
            {
                throw new InvalidOperationException(
                    "비활성 모델은 재생할 수 없습니다. 대상 캐릭터를 켠 뒤 다시 시도해 주세요.");
            }
        }

        private static void ValidateClip(AnimationClip clip)
        {
            if (clip == null)
            {
                throw new ArgumentNullException(nameof(clip));
            }

            if (!clip.humanMotion)
            {
                throw new InvalidOperationException(
                    "Unity Native Humanoid 재생에는 Humanoid AnimationClip이 필요합니다.");
            }
        }
    }
}
