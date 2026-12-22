using System;
using System.Text.RegularExpressions;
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

            string message = ShortenTrailingPath(status);
            return isFailed ? ErrorPrefix + message : message;
        }

        // 좁은 화면에서 전체 경로가 잘리지 않도록 파일 이름만 남김.
        private static string ShortenTrailingPath(string status)
        {
            const string Separator = ": ";
            int separatorIndex = status.LastIndexOf(Separator, StringComparison.Ordinal);
            if (separatorIndex < 0)
            {
                return status;
            }

            string tail = status.Substring(separatorIndex + Separator.Length);
            bool isAbsolutePath = Regex.IsMatch(tail, @"^([A-Za-z]:[\\/]|\\\\|/)");
            if (!isAbsolutePath)
            {
                return status;
            }

            int fileNameStart = tail.LastIndexOfAny(new[] { '\\', '/' }) + 1;
            return status.Substring(0, separatorIndex + 1) + "\n" + tail.Substring(fileNameStart);
        }
    }
}
