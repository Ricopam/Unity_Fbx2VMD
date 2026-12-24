using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 클립별 문제 구간 CSV와 전체 요약(summary.csv, index.md)을 세션 폴더에 씀.
    /// 클립마다 바로 갱신해 중간에 멈춰도 끝난 클립 결과는 남김.
    /// </summary>
    internal sealed class MotionQualityReportWriter
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private readonly string _directory;
        private readonly List<string> _summaryRows = new List<string>();
        private readonly List<string> _clipLines = new List<string>();
        private readonly bool _useSurfaceCorrection;

        internal MotionQualityReportWriter(string directory, bool useSurfaceCorrection = true)
        {
            _directory = directory;
            _useSurfaceCorrection = useSurfaceCorrection;
            Directory.CreateDirectory(directory);
        }

        internal string OutputDirectory => _directory;

        internal void WriteClip(string clipName, int frameCount, double preparationSeconds,
            double scanSeconds, IReadOnlyList<MotionQualityWindow> windows)
        {
            string baseName = Path.GetFileNameWithoutExtension(clipName);
            var rows = new List<string> { "kind,part,start_frame,end_frame,peak_frame,peak_final,pre_at_peak,frames" };
            rows.AddRange(windows.Select(window => string.Join(",", window.Kind, Csv(window.Part),
                window.StartFrame, window.EndFrame, window.PeakFrame,
                Number(window.PeakFinal), Number(window.PreAtPeak), window.FrameCount)));
            File.WriteAllLines(Path.Combine(_directory, baseName + "-windows.csv"), rows, Utf8);
            foreach (var group in windows.GroupBy(window => (window.Kind, window.Part)))
                _summaryRows.Add(string.Join(",", Csv(baseName), group.Key.Kind, Csv(group.Key.Part),
                    group.Count(), group.Sum(window => window.FrameCount),
                    Number(group.Max(window => window.PeakFinal))));
            _clipLines.Add(ClipLine(baseName, frameCount, preparationSeconds, scanSeconds, windows));
            WriteSummary();
        }

        internal void WriteFailure(string clipName, string stage, string message)
        {
            _clipLines.Add($"| {Path.GetFileNameWithoutExtension(clipName)} | 실패({stage}) | {message.Replace('|', '/').Replace('\n', ' ')} |");
            WriteSummary();
        }

        private static string ClipLine(string baseName, int frameCount, double preparationSeconds,
            double scanSeconds, IReadOnlyList<MotionQualityWindow> windows)
        {
            string counts = string.Join(" · ", System.Enum.GetValues(typeof(MotionQualityIssueKind))
                .Cast<MotionQualityIssueKind>()
                .Select(kind => $"{kind} {windows.Count(window => window.Kind == kind)}구간/" +
                    $"{windows.Where(window => window.Kind == kind).Sum(window => window.FrameCount)}프레임"));
            return $"| {baseName} | {frameCount}프레임, 준비 {preparationSeconds:F0}초·검사 {scanSeconds:F0}초 | {counts} |";
        }

        private void WriteSummary()
        {
            var summary = new List<string> { "clip,kind,part,windows,frames,peak_final" };
            summary.AddRange(_summaryRows);
            File.WriteAllLines(Path.Combine(_directory, "summary.csv"), summary, Utf8);
            var index = new List<string>
            {
                "# 보정 품질 일괄 검사",
                "",
                "- 도구: Tools/FBXImporter/보정 품질 일괄 검사 (`MotionQualityCheckRunner`)",
                _useSurfaceCorrection
                    ? "- 표면 보정: 켬(제품 기본)"
                    : "- 표면 보정: 끔(메시만 바꾸고 본에는 쓰지 않음 — 2026-12-02 satisfaction_2 켬/끔 본 지표 일치). 준비 시간은 켬 결과와 비교하지 않음.",
                "- 보정 전 = 접지·접촉 보정 직전 자세(원본 정리·발 IK·팔 방향 참조는 이미 적용됨), 보정 후 = 제품 최종 자세.",
                $"- 항상 문제: RotationFlip(프레임당 {MotionQualityAnalyzer.FlipDegrees}도 초과), MuscleOutOfRange(몸통·팔다리·머리 근육 절대값 {MotionQualityAnalyzer.MuscleLimit} 초과, 손가락 제외). 시작 {MotionQualityAnalyzer.StartSettleFrames}프레임 제외.",
                $"- 악화만 문제: AddedAcceleration(+{MotionQualityAnalyzer.AddedAccelerationDegrees}도), AnkleJump(+{MotionQualityAnalyzer.AnkleJumpAddedMillimeters}mm), FootSlide(접지 중 +{MotionQualityAnalyzer.FootSlideAddedMillimeters}mm).",
                "- 클립별 구간: `<클립>-windows.csv`, 부위별 합계: `summary.csv`.",
                "",
                "| 클립 | 길이·소요 시간 | 종류별 구간/프레임 |",
                "|---|---|---|",
            };
            index.AddRange(_clipLines);
            File.WriteAllLines(Path.Combine(_directory, "index.md"), index, Utf8);
        }

        private static string Number(float value) => value.ToString("F2", CultureInfo.InvariantCulture);

        private static string Csv(string value) =>
            value.IndexOfAny(new[] { ',', '"' }) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
