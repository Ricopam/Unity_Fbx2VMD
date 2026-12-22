using System;
using FbxMotion.FBXImporter;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FbxMotion.Settings
{
    /// <summary>
    /// FBX 가져오기 세션의 진행률과 안내 문구를 화면에 표시함.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FbxSessionProgressView : MonoBehaviour
    {
        private const string IdleMessage = "FBX를 선택하세요";
        private const string ErrorPrefix = "오류: ";
        private const string MissingFilePrefix = "FBX 파일을 찾을 수 없습니다: ";

        [SerializeField] private FBXMotionPipeline _pipeline;
        [SerializeField] private Slider _progressSlider;
        [SerializeField] private TextMeshProUGUI _statusLabel;

        private string _shownMessage;

        private void Update()
        {
            Refresh();
        }

        public void Refresh()
        {
            if (_pipeline == null)
            {
                return;
            }

            if (_progressSlider != null)
            {
                _progressSlider.value = _pipeline.SessionProgress;
            }

            string message = BuildMessage(
                _pipeline.SessionStatusMessage,
                _pipeline.SessionState == FBXMotionPipeline.FBXSessionState.Failed);
            if (_statusLabel == null || message == _shownMessage)
            {
                return;
            }

            _shownMessage = message;
            _statusLabel.text = message;
            KoreanUiTextFallback.Apply(_statusLabel);
        }

        private static string BuildMessage(string status, bool isFailed)
        {
            if (string.IsNullOrEmpty(status))
            {
                return IdleMessage;
            }

            return isFailed ? ErrorPrefix + ShortenMissingFilePath(status) : status;
        }

        // 좁은 화면에서 전체 경로가 문구를 밀어내지 않도록 파일 이름만 남김.
        private static string ShortenMissingFilePath(string status)
        {
            if (!status.StartsWith(MissingFilePrefix, StringComparison.Ordinal))
            {
                return status;
            }

            int fileNameStart = status.LastIndexOfAny(new[] { '\\', '/' }) + 1;
            return "FBX 파일을 찾을 수 없습니다.\n" +
                status.Substring(Math.Max(fileNameStart, MissingFilePrefix.Length));
        }
    }
}
