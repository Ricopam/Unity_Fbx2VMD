using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>현재 제품과 시제품의 지표 비교표(index.md)와 프레임별 값(frames.csv)을 증거 폴더에 씀.</summary>
    internal static class ClipFootTrialReport
    {
        // 사용자가 보고한 지지 발 해제 순간 스냅 프레임.
        private static readonly int[] FocusFrames = { 458, 10990 };
        private const int FocusRadiusFrames = 3;
        private static readonly MotionQualityIssueKind[] LegKinds =
        {
            MotionQualityIssueKind.RotationFlip, MotionQualityIssueKind.AddedAcceleration,
            MotionQualityIssueKind.AnkleJump, MotionQualityIssueKind.FootSlide,
        };

        internal static void Write(string directory, string clip, ClipFootSolveInput input, ClipFootPlan plan,
            ClipFootTrialTrack source, ClipFootTrialTrack current, ClipFootTrialTrack trial,
            IReadOnlyList<string> boneNames, IReadOnlyList<string> muscleNames, string timing)
        {
            Directory.CreateDirectory(directory);
            var text = new StringBuilder();
            text.AppendLine($"# 전체 클립 발 풀이 시제품 비교 — {clip}").AppendLine();
            text.AppendLine($"- 프레임 {source.Poses.Count}개, {input.FrameRate:F0}fps, 체형 배율 {input.BodyScale:F3}, 표면 보정 끔");
            text.AppendLine($"- 접지 프레임(속도 기반 판정, 도착 구간·느린 미끄럼 포함): 왼발 {plan.Contact[0].Count(c => c)}, 오른발 {plan.Contact[1].Count(c => c)}");
            text.AppendLine($"- 골반 하강: 최대 {plan.PelvisDrop.Max() * 1000f:F1}mm, 상한에 걸린 프레임 {plan.PelvisCappedFrames}");
            text.AppendLine($"- 소요 시간: {timing}").AppendLine();
            AppendMetricTable(text, source, current, trial, plan.Contact, boneNames);
            AppendWindowTable(text, source, current, trial, boneNames, muscleNames);
            AppendFocusTable(text, source, current, trial, boneNames);
            File.WriteAllText(Path.Combine(directory, "index.md"), text.ToString(), Encoding.UTF8);
            File.WriteAllText(Path.Combine(directory, "frames.csv"),
                FrameCsv(plan, source, current, trial, boneNames), Encoding.UTF8);
        }

        private static void AppendMetricTable(StringBuilder text, ClipFootTrialTrack source,
            ClipFootTrialTrack current, ClipFootTrialTrack trial, bool[][] contact, IReadOnlyList<string> boneNames)
        {
            double[] before = ClipFootTrialMetrics.Compute(source, source, contact, boneNames);
            double[] product = ClipFootTrialMetrics.Compute(source, current, contact, boneNames);
            double[] prototype = ClipFootTrialMetrics.Compute(source, trial, contact, boneNames);
            text.AppendLine("## 하체 지표 (접지 구간은 세 방식 모두 같은 속도 기반 판정, 도착 구간·느린 미끄럼 포함)").AppendLine();
            text.AppendLine("| 지표 | 보정 전 | 현재 제품 | 시제품 |").AppendLine("|---|---:|---:|---:|");
            for (int index = 0; index < ClipFootTrialMetrics.Names.Length; index++)
                text.AppendLine($"| {ClipFootTrialMetrics.Names[index]} | {Number(before[index])} | " +
                    $"{Number(product[index])} | {Number(prototype[index])} |");
            text.AppendLine();
        }

        // 기존 품질 검사기가 찾는 문제 구간 중 하체 부위만 세어, 제품 검사와 같은 기준으로도 비교함.
        private static void AppendWindowTable(StringBuilder text, ClipFootTrialTrack source,
            ClipFootTrialTrack current, ClipFootTrialTrack trial,
            IReadOnlyList<string> boneNames, IReadOnlyList<string> muscleNames)
        {
            List<MotionQualityWindow> product = MotionQualityAnalyzer.Analyze(source.Poses, current.Poses, boneNames, muscleNames);
            List<MotionQualityWindow> prototype = MotionQualityAnalyzer.Analyze(source.Poses, trial.Poses, boneNames, muscleNames);
            text.AppendLine("## 기존 품질 검사기의 하체 문제 구간 (구간 수 / 프레임 수)").AppendLine();
            text.AppendLine("| 문제 종류 | 현재 제품 | 시제품 |").AppendLine("|---|---:|---:|");
            foreach (MotionQualityIssueKind kind in LegKinds)
                text.AppendLine($"| {kind} | {WindowCount(product, kind)} | {WindowCount(prototype, kind)} |");
            text.AppendLine();
        }

        private static string WindowCount(List<MotionQualityWindow> windows, MotionQualityIssueKind kind)
        {
            List<MotionQualityWindow> legs = windows.Where(window => window.Kind == kind && IsLegPart(window.Part)).ToList();
            return $"{legs.Count} / {legs.Sum(window => window.FrameCount)}";
        }

        private static bool IsLegPart(string part) =>
            part == "Hips" || part.Contains("Leg") || part.Contains("Foot") || part.Contains("Ankle") || part.Contains("Toes");

        private static void AppendFocusTable(StringBuilder text, ClipFootTrialTrack source,
            ClipFootTrialTrack current, ClipFootTrialTrack trial, IReadOnlyList<string> boneNames)
        {
            text.AppendLine($"## 알려진 해제 스냅 프레임 (앞뒤 {FocusRadiusFrames}프레임 안의 최대값)").AppendLine();
            text.AppendLine("| 프레임 | 값 | 보정 전 | 현재 제품 | 시제품 |").AppendLine("|---|---|---:|---:|---:|");
            foreach (int focus in FocusFrames.Where(frame => frame < source.Poses.Count))
            {
                text.AppendLine($"| f{focus} | 정강이 회전 변화(도/프레임) | {Number(ShinStep(source, focus, boneNames))} | " +
                    $"{Number(ShinStep(current, focus, boneNames))} | {Number(ShinStep(trial, focus, boneNames))} |");
                text.AppendLine($"| f{focus} | 발목 이동(mm/프레임) | {Number(AnkleStep(source, focus))} | " +
                    $"{Number(AnkleStep(current, focus))} | {Number(AnkleStep(trial, focus))} |");
            }
            text.AppendLine();
        }

        private static double ShinStep(ClipFootTrialTrack track, int focus, IReadOnlyList<string> boneNames)
        {
            double largest = 0d;
            for (int bone = 0; bone < boneNames.Count; bone++)
            {
                if (!boneNames[bone].EndsWith("LowerLeg", StringComparison.Ordinal)) continue;
                float[] steps = MotionQualityAnalyzer.RotationSteps(track.Poses, bone);
                largest = Math.Max(largest, FocusRange(focus, steps.Length).Max(frame => steps[frame]));
            }
            return largest;
        }

        private static double AnkleStep(ClipFootTrialTrack track, int focus) =>
            FocusRange(focus, track.Poses.Count).Where(frame => frame > 0).Max(frame => Enumerable.Range(0, 2).Max(side =>
                Vector3.Distance(track.Poses[frame].Ankles[side], track.Poses[frame - 1].Ankles[side]))) * 1000d;

        private static IEnumerable<int> FocusRange(int focus, int count) =>
            Enumerable.Range(focus - FocusRadiusFrames, FocusRadiusFrames * 2 + 1).Where(frame => frame >= 0 && frame < count);

        private static string FrameCsv(ClipFootPlan plan, ClipFootTrialTrack source, ClipFootTrialTrack current,
            ClipFootTrialTrack trial, IReadOnlyList<string> boneNames)
        {
            var csv = new StringBuilder("frame,pelvis_drop_mm");
            foreach (string side in new[] { "left", "right" })
                csv.Append($",{side}_contact,{side}_offset_x_mm,{side}_offset_y_mm,{side}_offset_z_mm," +
                    $"{side}_sole_before_mm,{side}_sole_product_mm,{side}_sole_trial_mm," +
                    $"{side}_shin_added_product_deg,{side}_shin_added_trial_deg");
            csv.AppendLine();
            double[][] product = { ClipFootTrialMetrics.ShinAddedSteps(source, current, 0, boneNames), ClipFootTrialMetrics.ShinAddedSteps(source, current, 1, boneNames) };
            double[][] prototype = { ClipFootTrialMetrics.ShinAddedSteps(source, trial, 0, boneNames), ClipFootTrialMetrics.ShinAddedSteps(source, trial, 1, boneNames) };
            for (int frame = 0; frame < source.Poses.Count; frame++)
            {
                csv.Append(frame).Append(',').Append(Number(plan.PelvisDrop[frame] * 1000f));
                for (int side = 0; side < 2; side++)
                {
                    Vector3 offset = plan.FootOffsets[side][frame] * 1000f;
                    csv.Append($",{(plan.Contact[side][frame] ? 1 : 0)},{Number(offset.x)},{Number(offset.y)},{Number(offset.z)}," +
                        $"{Number(source.SoleHeights[side][frame] * 1000f)},{Number(current.SoleHeights[side][frame] * 1000f)}," +
                        $"{Number(trial.SoleHeights[side][frame] * 1000f)},{Number(product[side][frame])},{Number(prototype[side][frame])}");
                }
                csv.AppendLine();
            }
            return csv.ToString();
        }

        private static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
