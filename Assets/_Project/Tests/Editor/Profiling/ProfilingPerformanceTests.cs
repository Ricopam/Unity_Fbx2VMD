using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Fbx2Vmd.Profiling;
using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine;

namespace Fbx2Vmd.Tests.Editor.Profiling
{
    /// <summary>
    /// 프로파일링 계측 자체의 비용과, 대표 파이프라인 구간(FBX 파싱, 본 매핑 로드)의 성능 회귀를 감시합니다.
    /// 픽스처(Assets/Plugins/VMDRecorderSample/Models/TestModel/test.fbx)는 VMDRecorderSample 에셋의 샘플 모델이라 저장소에 없으며, 없으면 건너뜁니다.
    /// 단, Assimp 네이티브 임포트 회귀는 Windows 에디터 전용입니다(Linux CI에서는 스킵).
    /// </summary>
    public class ProfilingPerformanceTests
    {
        // 저장소에 올리지 않는 로컬 전용 픽스처(VMDRecorderSample 에셋의 샘플 모델).
        private const string TestFbxPath = "Assets/Plugins/VMDRecorderSample/Models/TestModel/test.fbx";

        [Test]
        public void RunRecord_StageTiming_WritesJsonReport()
        {
            PipelineRunProfiler.BeginRun("editmode-selftest");
            using (PerfScope.Measure("SelfTest.Scope"))
            {
                System.Threading.Thread.Sleep(5);
            }
            PipelineRunProfiler.NoteStage("StageA", "첫 스테이지", isTerminal: false);
            PipelineRunProfiler.NoteStage("StageB", "둘째 스테이지", isTerminal: false);
            PipelineRunProfiler.NoteStage("Success", "종료", isTerminal: true);

            string path = PipelineRunProfiler.LastWrittenReportPath;
            Assert.IsTrue(File.Exists(path), $"리포트가 생성되지 않았습니다: {path}");

            ProfilingRunRecord record = ProfilingReportWriter.Load(path);
            Assert.IsNotNull(record);
            Assert.AreEqual("Success", record.outcome);
            Assert.GreaterOrEqual(record.stages.Count, 3, "스테이지 샘플이 누락되었습니다.");
            Assert.GreaterOrEqual(record.metrics.Count, 1, "PerfScope 지표가 누락되었습니다.");
            Assert.Greater(record.totalMs, 0f);
        }

        [Test]
        public void PerfScope_NoActiveRun_DoesNotRecord()
        {
            PipelineRunProfiler.AbortRun();
            using (PerfScope.Measure("NoRun.Scope")) { }
            Assert.IsFalse(PipelineRunProfiler.IsRunActive);
        }

        [Test, Performance]
        public void PerfScope_PerCall_Overhead()
        {
            PipelineRunProfiler.AbortRun();
            const int iterations = 200;
            // 워밍업: 마커 캐시와 JIT 비용을 제외한다.
            for (int i = 0; i < iterations; i++)
            {
                using (PerfScope.Measure("Bench.Warmup")) { }
            }

            var watch = Stopwatch.StartNew();
            for (int i = 0; i < iterations; i++)
            {
                using (PerfScope.Measure("Bench.Scope")) { }
            }
            watch.Stop();

            float perCallMicroseconds = (float)watch.Elapsed.TotalMilliseconds / iterations * 1000f;
            Measure.Custom(
                new SampleGroup("PerfScope.PerCall", SampleUnit.Microsecond),
                perCallMicroseconds);

            // 계측 자체가 측정 대상을 왜곡하지 않도록 절대 상한을 둡니다(베이스라인 무관, 머신 독립적 안전장치).
            Assert.Less(
                perCallMicroseconds, 100f,
                $"PerfScope 1회 호출 비용이 {perCallMicroseconds:F1}µs로 상한(100µs)을 초과했습니다.");

            // µs 이하 마이크로 벤치는 머신 부하로 수 배 흔들려 상대 베이스라인 게이팅이 불안정하다.
            // 절대 상한이 실질 게이트이며, 베이스라인 비교는 추세 관측용 경고로만 남긴다.
            if (!PerfBaselineGuard.Check("PerfScope.PerCall", perCallMicroseconds, out string message, tolerance: 0.5f))
            {
                UnityEngine.Debug.LogWarning($"[Profiling] {message} (경고 전용)");
            }
        }

        [Test, Performance]
        public void AssimpInspect_TestFbx_Regression()
        {
            if (!File.Exists(TestFbxPath))
            {
                Assert.Ignore("FBX 픽스처가 없습니다. Assets/Plugins/VMDRecorderSample/Models/TestModel/test.fbx를 확인하세요.");
            }

            Type importerType = Type.GetType(
                "Fbx2Vmd.FBXImporter.AssimpFBXImporter, Fbx2Vmd.FBXImporter");
            Assert.IsNotNull(importerType, "AssimpFBXImporter 타입을 찾지 못했습니다.");
            MethodInfo inspectMethod = importerType.GetMethod(
                "InspectAnimationFile",
                BindingFlags.Static | BindingFlags.Public);
            Assert.IsNotNull(inspectMethod, "InspectAnimationFile을 찾지 못했습니다.");

            const int runs = 5;
            // 워밍업 겸 환경 검사: assimp 네이티브 DLL이 없는 플랫폼(Linux CI 등)에서는
            // 임포트가 실패해 에러 경로 시간을 잴 뿐이므로 회귀 측정 자체를 스킵한다.
            object warmupReport = inspectMethod.Invoke(null, new object[] { TestFbxPath });
            FieldInfo importSucceeded = warmupReport?.GetType().GetField("ImportSucceeded");
            if (importSucceeded == null || !(bool)importSucceeded.GetValue(warmupReport))
            {
                object error = warmupReport?.GetType().GetField("ErrorMessage")?.GetValue(warmupReport);
                Assert.Ignore($"이 환경에서는 Assimp 임포트를 사용할 수 없습니다. {error}");
            }

            float median = MedianOf(runs, () =>
                inspectMethod.Invoke(null, new object[] { TestFbxPath }));

            Measure.Custom(new SampleGroup("Assimp.Inspect.TestFbx", SampleUnit.Millisecond), median);
            Assert.IsTrue(
                PerfBaselineGuard.Check("Assimp.Inspect.TestFbx", median, out string message),
                message);
        }

        [Test, Performance]
        public void BoneMapping_Load_Regression()
        {
            Type controllerType = Type.GetType(
                "Fbx2Vmd.FBXImporter.FBXImportController, Fbx2Vmd.FBXImporter");
            Assert.IsNotNull(controllerType, "FBXImportController 타입을 찾지 못했습니다.");
            MethodInfo loadMethod = controllerType.GetMethod(
                "LoadBoneMappingRuntime",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(loadMethod, "LoadBoneMappingRuntime을 찾지 못했습니다.");

            loadMethod.Invoke(null, null); // 워밍업
            const int runs = 10;
            float median = MedianOf(runs, () => loadMethod.Invoke(null, null));

            Measure.Custom(new SampleGroup("BoneMapping.Load", SampleUnit.Millisecond), median);

            // 서브밀리초 측정은 머신 부하로 수 배 흔들려 상대 게이팅이 불안정하다.
            // 실질 게이트는 절대 상한이고, 베이스라인 비교는 추세 관측용 경고로만 남긴다.
            Assert.Less(
                median, 5f,
                $"BoneMapping.Load {median:F3}ms가 상한(5ms)을 초과했습니다.");
            if (!PerfBaselineGuard.Check("BoneMapping.Load", median, out string message))
            {
                UnityEngine.Debug.LogWarning($"[Profiling] {message} (경고 전용)");
            }
        }

        [Test]
        public void Analyzer_Bottleneck_FlagsStageOver30Percent()
        {
            var record = new ProfilingRunRecord
            {
                outcome = "Success",
                totalMs = 4000f,
            };
            record.stages.Add(new ProfilingStageSample { stage = "LoadingFbx", deltaMs = 2600f });
            record.stages.Add(new ProfilingStageSample { stage = "Ready", deltaMs = 500f });

            var findings = ProfilingRunAnalyzer.Analyze(record, null);

            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual(ProfilingRunAnalyzer.KindBottleneck, findings[0].kind);
            Assert.AreEqual("LoadingFbx", findings[0].stage);
            Assert.IsNotNull(findings[0].suggestedScopes);
            Assert.IsTrue(
                findings[0].suggestedScopes.Any(s => s.Contains("HumanoidAvatarBuilder")),
                "LoadingFbx 병목에 계측 심화 후보가 있어야 합니다.");
        }

        [Test]
        public void Analyzer_TrendRegression_NeedsHistoryAndFactor()
        {
            var history = new List<ProfilingRunRecord>();
            for (int i = 0; i < 4; i++)
            {
                var past = new ProfilingRunRecord();
                past.stages.Add(new ProfilingStageSample { stage = "Retargeting", deltaMs = 100f });
                history.Add(past);
            }

            var regressed = new ProfilingRunRecord { outcome = "Success", totalMs = 300f };
            regressed.stages.Add(new ProfilingStageSample { stage = "Retargeting", deltaMs = 200f });
            Assert.IsTrue(
                ProfilingRunAnalyzer.Analyze(regressed, history)
                    .Any(f => f.kind == ProfilingRunAnalyzer.KindTrendRegression));

            var normal = new ProfilingRunRecord { outcome = "Success", totalMs = 300f };
            normal.stages.Add(new ProfilingStageSample { stage = "Retargeting", deltaMs = 120f });
            Assert.IsFalse(
                ProfilingRunAnalyzer.Analyze(normal, history)
                    .Any(f => f.kind == ProfilingRunAnalyzer.KindTrendRegression));

            // 이력이 부족하면 회귀 판정하지 않는다.
            Assert.IsFalse(
                ProfilingRunAnalyzer.Analyze(regressed, history.Take(2).ToList())
                    .Any(f => f.kind == ProfilingRunAnalyzer.KindTrendRegression));
        }

        [Test]
        public void Analyzer_Failure_ReportsTerminalStageMessage()
        {
            var record = new ProfilingRunRecord { outcome = "Failed" };
            record.stages.Add(new ProfilingStageSample { stage = "Retargeting", message = "품질 계약 실패" });
            record.stages.Add(new ProfilingStageSample { stage = "Failed", message = "frame 2 계약 실패" });

            var findings = ProfilingRunAnalyzer.Analyze(record, null);

            Assert.AreEqual(1, findings.Count);
            Assert.AreEqual(ProfilingRunAnalyzer.KindFailure, findings[0].kind);
            Assert.AreEqual(ProfilingRunAnalyzer.SeverityError, findings[0].severity);
            StringAssert.Contains("frame 2", findings[0].detail);
        }

        [Test]
        public void Analyzer_FrameSpike_And_SuccessRun_NoFalsePositive()
        {
            var spiky = new ProfilingRunRecord
            {
                outcome = "Success",
                totalMs = 100f,
                sampledFrameCount = 100,
                sampledFrameSumMs = 1600f,   // 평균 16ms
                sampledFrameMaxMs = 80f,     // 평균 5배 스파이크
            };
            Assert.IsTrue(
                ProfilingRunAnalyzer.Analyze(spiky, null)
                    .Any(f => f.kind == ProfilingRunAnalyzer.KindFrameSpike));

            var clean = new ProfilingRunRecord { outcome = "Success", totalMs = 100f };
            Assert.AreEqual(0, ProfilingRunAnalyzer.Analyze(clean, null).Count);
        }

        [Test]
        public void NoteStage_RepeatedSameStage_CoalescesIntoOneSample()
        {
            PipelineRunProfiler.BeginRun("coalesce-selftest");
            PipelineRunProfiler.NoteStage("Selected", "선택", isTerminal: false);
            PipelineRunProfiler.NoteStage("Retargeting", "준비 1/3", isTerminal: false);
            System.Threading.Thread.Sleep(2);
            PipelineRunProfiler.NoteStage("Retargeting", "준비 2/3", isTerminal: false);
            PipelineRunProfiler.NoteStage("Retargeting", "준비 3/3", isTerminal: false);
            PipelineRunProfiler.NoteStage("Ready", "대기", isTerminal: false);
            PipelineRunProfiler.NoteStage("Success", "완료", isTerminal: true);

            ProfilingRunRecord record =
                ProfilingReportWriter.Load(PipelineRunProfiler.LastWrittenReportPath);
            Assert.IsNotNull(record);
            var retargeting = record.stages.Where(s => s.stage == "Retargeting").ToList();
            Assert.AreEqual(1, retargeting.Count, "동일 스테이지의 연속 하트비트가 병합되지 않았습니다.");
            Assert.AreEqual("준비 3/3", retargeting[0].message);
            Assert.Greater(retargeting[0].deltaMs, 0f);
            // 스키마 불변식: 누적 시각 - 소요 = 구간 시작(≥0). trace보내기가 이 불변식에 의존한다.
            Assert.GreaterOrEqual(retargeting[0].sinceRunStartMs - retargeting[0].deltaMs, 0f);
            // 다른 스테이지는 병합되지 않고 각각 남는다.
            Assert.IsTrue(record.stages.Any(s => s.stage == "Selected"));
            Assert.IsTrue(record.stages.Any(s => s.stage == "Ready"));
        }

        [Test]
        public void Analyzer_SlicedStage_AggregatedForBottleneck()
        {
            // 구 버전 리포트 호환: 프레임 단위로 쪼개진 동일 스테이지는 합산해 1건만 판정한다.
            var record = new ProfilingRunRecord { outcome = "Success", totalMs = 4000f };
            for (int i = 0; i < 20; i++)
            {
                record.stages.Add(new ProfilingStageSample { stage = "Retargeting", deltaMs = 130f });
            }
            record.stages.Add(new ProfilingStageSample { stage = "LoadingFbx", deltaMs = 300f });

            var findings = ProfilingRunAnalyzer.Analyze(record, null);

            var bottlenecks = findings.Where(f => f.kind == ProfilingRunAnalyzer.KindBottleneck).ToList();
            Assert.AreEqual(1, bottlenecks.Count, "슬라이스된 스테이지가 건수만큼 finding을 만들면 안 됩니다.");
            Assert.AreEqual("Retargeting", bottlenecks[0].stage);
        }

        [Test]
        public void Analyzer_TrendRegression_ReportsOncePerStage_WithSlicedHistory()
        {
            var history = new List<ProfilingRunRecord>();
            for (int i = 0; i < 4; i++)
            {
                var past = new ProfilingRunRecord();
                for (int k = 0; k < 10; k++)
                {
                    past.stages.Add(new ProfilingStageSample { stage = "Retargeting", deltaMs = 10f });
                }
                history.Add(past); // 런별 합계 100ms
            }

            var current = new ProfilingRunRecord { outcome = "Success", totalMs = 300f };
            for (int k = 0; k < 4; k++)
            {
                current.stages.Add(new ProfilingStageSample { stage = "Retargeting", deltaMs = 50f });
            }
            // 합계 200ms > 과거 100ms x 1.5 이며 +50ms 이상 → 회귀 1건.

            var findings = ProfilingRunAnalyzer.Analyze(current, history)
                .Where(f => f.kind == ProfilingRunAnalyzer.KindTrendRegression).ToList();
            Assert.AreEqual(1, findings.Count, "같은 스테이지 회귀는 1건으로 집계되어야 합니다.");
        }

        [Test]
        public void Analyzer_InteractiveStages_NotFlaggedAsBottleneck()
        {
            var record = new ProfilingRunRecord { outcome = "AbortedByNewRun", totalMs = 3000f };
            record.stages.Add(new ProfilingStageSample { stage = "LoadingFbx", deltaMs = 300f });
            for (int i = 0; i < 100; i++)
            {
                record.stages.Add(new ProfilingStageSample { stage = "PreviewPaused", deltaMs = 20f });
            }
            // PreviewPaused 합계 2000ms는 전체의 66%지만 사용자 대기라 병목이 아니다.

            var findings = ProfilingRunAnalyzer.Analyze(record, null);

            Assert.IsFalse(
                findings.Any(f => f.kind == ProfilingRunAnalyzer.KindBottleneck && f.stage == "PreviewPaused"),
                "사용자 대기 상태가 병목으로 잡혔습니다.");
        }

        [Test]
        public void AggregateStages_SumsDeltasKeepsOrder()
        {
            var stages = new List<ProfilingStageSample>
            {
                new ProfilingStageSample { stage = "A", deltaMs = 10f, gcDeltaBytes = 100 },
                new ProfilingStageSample { stage = "B", deltaMs = 20f, gcDeltaBytes = 50 },
                new ProfilingStageSample { stage = "A", deltaMs = 5f, gcDeltaBytes = 60 },
            };

            var aggregated = ProfilingRunAnalyzer.AggregateStagesByName(stages);

            Assert.AreEqual(2, aggregated.Count);
            Assert.AreEqual("A", aggregated[0].stage);
            Assert.AreEqual(15f, aggregated[0].deltaMs, 0.001f);
            Assert.AreEqual(160, aggregated[0].gcDeltaBytes);
            Assert.AreEqual("B", aggregated[1].stage);
        }

        [Test]
        public void Analyzer_TrendRegression_IgnoresOutcomeStages()
        {
            // 종료 스테이지(Success/Failed/Cancelled)의 소요는 실패·종료 경로 처리 시간이라
            // 런 간 비교 의미가 없으므로 트렌드 판정에서 제외한다.
            var history = new List<ProfilingRunRecord>();
            for (int i = 0; i < 4; i++)
            {
                var past = new ProfilingRunRecord();
                past.stages.Add(new ProfilingStageSample { stage = "Failed", deltaMs = 100f });
                past.stages.Add(new ProfilingStageSample { stage = "Retargeting", deltaMs = 100f });
                history.Add(past);
            }

            var current = new ProfilingRunRecord { outcome = "Failed", totalMs = 600f };
            current.stages.Add(new ProfilingStageSample { stage = "Retargeting", deltaMs = 200f });
            current.stages.Add(new ProfilingStageSample { stage = "Failed", deltaMs = 400f });

            var findings = ProfilingRunAnalyzer.Analyze(current, history)
                .Where(f => f.kind == ProfilingRunAnalyzer.KindTrendRegression).ToList();
            Assert.IsFalse(
                findings.Any(f => f.stage == "Failed"),
                "종료 스테이지가 트렌드 회귀로 잡혔습니다.");
            Assert.IsTrue(
                findings.Any(f => f.stage == "Retargeting"),
                "일반 스테이지 회귀 판정이 함께 꺼졌습니다.");
        }

        [Test]
        public void RunRecord_ContextAndFramePercentiles_AreWritten()
        {
            PipelineRunProfiler.BeginRun("context-selftest");
            PipelineRunProfiler.SetContext(inputBytes: 2048, clipLengthSec: 3.25f, boneCount: 17);
            for (int i = 0; i < 12; i++)
            {
                PipelineRunProfiler.SampleFrame(0.010f + i * 0.001f); // 10~21ms
            }
            PipelineRunProfiler.NoteStage("Success", "완료", isTerminal: true);

            ProfilingRunRecord record =
                ProfilingReportWriter.Load(PipelineRunProfiler.LastWrittenReportPath);
            Assert.IsNotNull(record);
            Assert.AreEqual(2048, record.inputBytes);
            Assert.AreEqual(3.25f, record.clipLengthSec, 0.001f);
            Assert.AreEqual(17, record.boneCount);
            Assert.AreEqual(12, record.sampledFrameCount);
            Assert.Greater(record.frameP50Ms, 0f);
            Assert.LessOrEqual(record.frameP50Ms, record.frameP95Ms);
            Assert.LessOrEqual(record.frameP95Ms, record.frameP99Ms);
        }

        [Test]
        public void RunRecord_FewFrames_LeavesPercentilesZero()
        {
            PipelineRunProfiler.BeginRun("fewframes-selftest");
            PipelineRunProfiler.SetContext(inputBytes: -1);
            for (int i = 0; i < 5; i++)
            {
                PipelineRunProfiler.SampleFrame(0.016f);
            }
            PipelineRunProfiler.NoteStage("Success", "완료", isTerminal: true);

            ProfilingRunRecord record =
                ProfilingReportWriter.Load(PipelineRunProfiler.LastWrittenReportPath);
            Assert.IsNotNull(record);
            Assert.AreEqual(0f, record.frameP50Ms, "표본 10개 미만이면 분위수를 남기지 않아야 합니다.");
            Assert.AreEqual(-1, record.inputBytes, "미기록 센티넬이 유지되어야 합니다.");
        }

        [Test]
        public void Analyzer_RespectsCustomThresholds()
        {
            var record = new ProfilingRunRecord { outcome = "Success", totalMs = 1000f };
            record.stages.Add(new ProfilingStageSample { stage = "LoadingFbx", deltaMs = 210f });

            // 기본값(30% 점유)에서는 21%라 병목 아님 — 임계값을 낮추면 플래그되어야 한다.
            Assert.IsFalse(
                ProfilingRunAnalyzer.Analyze(record, null)
                    .Any(f => f.kind == ProfilingRunAnalyzer.KindBottleneck));

            var strict = new ProfilingAnalysisThresholds { bottleneckShareOfTotal = 0.1f };
            Assert.IsTrue(
                ProfilingRunAnalyzer.Analyze(record, null, strict)
                    .Any(f => f.kind == ProfilingRunAnalyzer.KindBottleneck));
        }

        [Test]
        public void RunRecord_FrameSamples_AreWritten()
        {
            PipelineRunProfiler.AbortRun();
            PipelineRunProfiler.BeginRun("test-frameseries");
            for (int i = 0; i < 12; i++)
            {
                PipelineRunProfiler.SampleFrame(0.020f + i * 0.001f);
            }
            PipelineRunProfiler.EndRun("Success");

            var record = ProfilingReportWriter.Load(PipelineRunProfiler.LastWrittenReportPath);
            Assert.IsNotNull(record);
            Assert.IsNotNull(record.frameSamplesMs);
            Assert.AreEqual(12, record.frameSamplesMs.Length);
            Assert.AreEqual(20f, record.frameSamplesMs[0], 0.01f);
        }

        [Test]
        public void RunRecord_OldReportWithoutFrameSamples_DeserializesEmpty()
        {
            var record = JsonUtility.FromJson<ProfilingRunRecord>("{}");
            Assert.IsNotNull(record.frameSamplesMs);
            Assert.AreEqual(0, record.frameSamplesMs.Length);
        }

        [Test]
        public void Analyzer_FrameStats_ComputesRange()
        {
            float[] samples = { 10f, 20f, 30f, 40f, 50f };
            var stats = ProfilingRunAnalyzer.FrameStats(samples, 1, 4);
            Assert.AreEqual(3, stats.count);
            Assert.AreEqual(30f, stats.meanMs, 0.001f);
            Assert.AreEqual(20f, stats.minMs, 0.001f);
            Assert.AreEqual(40f, stats.maxMs, 0.001f);
            // p95는 기존 분위수와 같은 nearest-rank 규칙 — 3개 표본이면 최대값.
            Assert.AreEqual(40f, stats.p95Ms, 0.001f);

            // 범위 클램프: 경계 역전·초과도 안전해야 한다.
            var clamped = ProfilingRunAnalyzer.FrameStats(samples, 4, 99);
            Assert.AreEqual(1, clamped.count);
            Assert.AreEqual(0, ProfilingRunAnalyzer.FrameStats(null, 0, 5).count);
        }

        [Test]
        public void Thresholds_SaveLoad_Roundtrip()
        {
            string path = Path.Combine(
                Path.GetTempPath(), "analysis-thresholds-test.json");
            var thresholds = new ProfilingAnalysisThresholds
            {
                bottleneckShareOfTotal = 0.5f,
                trendMinHistory = 5,
            };
            ProfilingAnalysisThresholds.Save(thresholds, path);

            var loaded = JsonUtility.FromJson<ProfilingAnalysisThresholds>(
                File.ReadAllText(path));
            Assert.AreEqual(0.5f, loaded.bottleneckShareOfTotal);
            Assert.AreEqual(5, loaded.trendMinHistory);
            File.Delete(path);
        }

        [Test]
        public void Thresholds_Sanitize_FixesInvalidValues()
        {
            var t = new ProfilingAnalysisThresholds
            {
                bottleneckShareOfTotal = float.NaN,
                bottleneckMinAbsMs = float.NegativeInfinity,
                trendRegressionFactor = -1f,
                trendRegressionMinDeltaMs = 0f,
                trendMinHistory = 0,
                frameSpikeFactor = 0.5f,
                frameSpikeMinMs = -10f,
                gcSpikeMinMb = float.PositiveInfinity,
            };
            t.Sanitize();

            Assert.IsFalse(float.IsNaN(t.bottleneckShareOfTotal), "NaN이 통과했습니다.");
            Assert.AreEqual(0.3f, t.bottleneckShareOfTotal, "NaN은 기본값으로 복원되어야 합니다.");
            Assert.AreEqual(200f, t.bottleneckMinAbsMs, "-Infinity는 기본값으로 복원되어야 합니다.");
            Assert.AreEqual(1f, t.trendRegressionFactor, "배율 1 미만은 무의미하므로 보정되어야 합니다.");
            Assert.AreEqual(1f, t.trendRegressionMinDeltaMs);
            Assert.AreEqual(1, t.trendMinHistory);
            Assert.AreEqual(1f, t.frameSpikeFactor);
            Assert.AreEqual(1f, t.frameSpikeMinMs);
            Assert.AreEqual(10f, t.gcSpikeMinMb, "+Infinity는 기본값으로 복원되어야 합니다.");

            // 유효한 값은 유지되어야 한다.
            var valid = new ProfilingAnalysisThresholds { bottleneckShareOfTotal = 0.5f };
            valid.Sanitize();
            Assert.AreEqual(0.5f, valid.bottleneckShareOfTotal);
        }

        [Test]
        public void Writer_TryReadMeta_ReadsOutcomeOnly()
        {
            string dir = ProfilingReportWriter.OutputDirectory;
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "run-metatest-000000-x.json");
            var record = new ProfilingRunRecord
            {
                runId = "metatest-000000",
                label = "x",
                outcome = "Failed",
                startedUtc = "2026-09-29T12:00:00.0000000Z",
            };
            File.WriteAllText(path, JsonUtility.ToJson(record, true));
            try
            {
                Assert.IsTrue(ProfilingReportWriter.TryReadMeta(
                    path, out string outcome, out string startedUtc));
                Assert.AreEqual("Failed", outcome);
                Assert.AreEqual("2026-09-29T12:00:00.0000000Z", startedUtc);
                Assert.IsFalse(ProfilingReportWriter.TryReadMeta(
                    Path.Combine(dir, "run-metatest-missing.json"), out _, out _),
                    "없는 파일은 false를 반환해야 합니다.");
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void Writer_TryGetRunTimestampUtc_ParsesFileName()
        {
            Assert.IsTrue(ProfilingReportWriter.TryGetRunTimestampUtc(
                "C:/x/run-20260929-120000-abcdef-test.fbx.json", out DateTime utc));
            Assert.AreEqual(new DateTime(2026, 9, 29, 12, 0, 0, DateTimeKind.Utc), utc);
            Assert.IsFalse(ProfilingReportWriter.TryGetRunTimestampUtc(
                "C:/x/random-name.json", out _), "규약 외 이름은 false여야 합니다.");
        }

        [Test]
        public void Writer_IsHistoryMatch_RequiresLabelAndDevice()
        {
            var current = new ProfilingRunRecord
            {
                runId = "cur", label = "a.fbx", deviceModel = "RigA",
            };
            Assert.IsTrue(ProfilingReportWriter.IsHistoryMatch(
                current, new ProfilingRunRecord
                { runId = "past", label = "a.fbx", deviceModel = "RigA" }));
            Assert.IsFalse(ProfilingReportWriter.IsHistoryMatch(
                current, new ProfilingRunRecord
                { runId = "cur", label = "a.fbx", deviceModel = "RigA" }),
                "같은 runId(자기 자신)는 제외되어야 합니다.");
            Assert.IsFalse(ProfilingReportWriter.IsHistoryMatch(
                current, new ProfilingRunRecord
                { runId = "past", label = "b.fbx", deviceModel = "RigA" }));
            Assert.IsFalse(ProfilingReportWriter.IsHistoryMatch(
                current, new ProfilingRunRecord
                { runId = "past", label = "a.fbx", deviceModel = "RigB" }));
            Assert.IsFalse(ProfilingReportWriter.IsHistoryMatch(current, null));
        }

        [Test]
        public void Writer_GetHistoryCandidatePaths_FiltersByLabel()
        {
            string dir = ProfilingReportWriter.OutputDirectory;
            Directory.CreateDirectory(dir);
            string match = Path.Combine(dir, "run-20260929-120000-aaaaaa-candtest.fbx.json");
            string other = Path.Combine(dir, "run-20260929-120100-bbbbbb-otherlabel.json");
            File.WriteAllText(match, "{}");
            File.WriteAllText(other, "{}");
            try
            {
                var candidates = ProfilingReportWriter.GetHistoryCandidatePaths(
                    new ProfilingRunRecord { label = "candtest.fbx" });
                CollectionAssert.Contains(candidates, match);
                CollectionAssert.DoesNotContain(candidates, other);
            }
            finally
            {
                File.Delete(match);
                File.Delete(other);
            }
        }

        [Test]
        public void NoteStage_ConsecutiveSameStage_MergesAndCountsCalls()
        {
            PipelineRunProfiler.AbortRun();
            PipelineRunProfiler.BeginRun("test-callcount");
            PipelineRunProfiler.NoteStage("Retargeting", "진행 1", isTerminal: false);
            PipelineRunProfiler.NoteStage("Retargeting", "진행 2", isTerminal: false);
            PipelineRunProfiler.NoteStage("Retargeting", "진행 3", isTerminal: false);
            PipelineRunProfiler.NoteStage("Success", "종료", isTerminal: true);

            var record = ProfilingReportWriter.Load(PipelineRunProfiler.LastWrittenReportPath);
            Assert.IsNotNull(record);
            var retarget = record.stages.First(s => s.stage == "Retargeting");
            Assert.AreEqual(3, retarget.calls, "하트비트 병합 시 호출 수가 누적되어야 합니다.");
        }

        [Test]
        public void AggregateStages_SumsCalls_LegacySampleCountsAsOne()
        {
            var stages = new List<ProfilingStageSample>
            {
                new ProfilingStageSample { stage = "A", deltaMs = 1f, calls = 3 },
                new ProfilingStageSample { stage = "A", deltaMs = 2f }, // 구 스키마: calls=0
                new ProfilingStageSample { stage = "B", deltaMs = 4f },
            };
            var agg = ProfilingRunAnalyzer.AggregateStagesByName(stages);
            Assert.AreEqual(2, agg.Count);
            Assert.AreEqual(4, agg[0].calls, "병합 호출 수는 3+1(구 스키마 1회 간주)이어야 합니다.");
            Assert.AreEqual(1, agg[1].calls);
        }

        [Test]
        public void StageSample_Calls_SurvivesJsonRoundtrip()
        {
            var sample = new ProfilingStageSample { stage = "A", calls = 7 };
            var clone = JsonUtility.FromJson<ProfilingStageSample>(JsonUtility.ToJson(sample));
            Assert.AreEqual(7, clone.calls);
        }

        [Test]
        public void AggregateStages_NullStageName_NormalizesToEmpty()
        {
            // 손상·수동 편집 리포트의 stage:null도 집계 결과가 딕셔너리 키로 쓸 수 있게 정규화한다.
            var stages = new List<ProfilingStageSample>
            {
                new ProfilingStageSample { stage = null, deltaMs = 5f },
                new ProfilingStageSample { stage = null, deltaMs = 3f },
                null, // null 샘플도 건너뛰어야 한다
                new ProfilingStageSample { stage = "A", deltaMs = 1f },
            };

            var agg = ProfilingRunAnalyzer.AggregateStagesByName(stages);

            Assert.AreEqual(2, agg.Count);
            Assert.AreEqual(string.Empty, agg[0].stage, "null 스테이지명은 빈 문자열로 정규화되어야 합니다.");
            Assert.AreEqual(8f, agg[0].deltaMs, 0.001f);
            Assert.AreEqual(2, agg[0].calls);

            // 뷰어가 하는 것과 같은 딕셔너리 키 사용이 예외 없이 동작해야 한다.
            var byStage = new Dictionary<string, ProfilingStageSample>(StringComparer.Ordinal);
            foreach (ProfilingStageSample s in agg)
            {
                byStage[s.stage] = s;
            }
            Assert.IsTrue(byStage.ContainsKey(string.Empty));
        }

        [Test]
        public void Analyze_NullStageName_DoesNotThrow()
        {
            var record = new ProfilingRunRecord { outcome = "Failed", totalMs = 100f };
            record.stages.Add(new ProfilingStageSample { stage = null, deltaMs = 50f, message = null });
            Assert.DoesNotThrow(() => ProfilingRunAnalyzer.Analyze(record, null));
        }

        [Test]
        public void Analyzer_Median_NullOrEmpty_ReturnsZero()
        {
            Assert.AreEqual(0f, ProfilingRunAnalyzer.Median(null));
            Assert.AreEqual(0f, ProfilingRunAnalyzer.Median(new List<float>()));
            Assert.AreEqual(2f, ProfilingRunAnalyzer.Median(new List<float> { 1f, 2f, 3f }));
        }

        [Test]
        public void Window_LoadJevDiagnosis_CachesAndDetectsChange()
        {
            // Assembly-CSharp-Editor 내부 타입이라 리플렉션으로 접근한다(기존 테스트 패턴과 동일).
            Type windowType = Type.GetType(
                "Fbx2Vmd.Profiling.EditorTools.ProfilingReportWindow, Assembly-CSharp-Editor");
            Assert.IsNotNull(windowType, "ProfilingReportWindow 타입을 찾지 못했습니다.");
            MethodInfo loadMethod = windowType.GetMethod(
                "LoadJevDiagnosis", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(loadMethod, "LoadJevDiagnosis를 찾지 못했습니다.");

            string dir = Path.Combine(Path.GetTempPath(), "jevcache-test");
            Directory.CreateDirectory(dir);
            string reportPath = Path.Combine(dir, "run-20260929-120000-jevtest-x.json");
            string jevPath = Path.Combine(dir, "run-20260929-120000-jevtest-x.jev.json");
            File.WriteAllText(reportPath, "{}");
            File.WriteAllText(jevPath, "{\"status\":\"ok\",\"model\":\"m1\",\"entries\":[]}");

            var window = ScriptableObject.CreateInstance(windowType);
            try
            {
                windowType.GetField("_reportFiles",
                        BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(window, new[] { reportPath });

                object first = loadMethod.Invoke(window, new object[] { 0 });
                Assert.IsNotNull(first, "jev.json이 있으면 진단을 반환해야 합니다.");
                Assert.AreEqual("m1", first.GetType().GetField("model").GetValue(first));

                // 캐시 유효 구간(0.5s) 안에서는 파일이 삭제돼도 캐시 값이 반환된다 — 재읽기가 없음의 증거.
                File.Delete(jevPath);
                object cached = loadMethod.Invoke(window, new object[] { 0 });
                Assert.AreSame(first, cached, "스로틀 구간 안에서는 디스크 재읽기 없이 캐시를 써야 합니다.");

                // 스로틀 경과 후 삭제가 감지된다.
                System.Threading.Thread.Sleep(600);
                Assert.IsNull(loadMethod.Invoke(window, new object[] { 0 }),
                    "삭제된 사이드카는 스로틀 경과 후 null이어야 합니다.");

                // 재생성되면 새 내용이 로드된다.
                File.WriteAllText(jevPath, "{\"status\":\"ok\",\"model\":\"m2\",\"entries\":[]}");
                System.Threading.Thread.Sleep(600);
                object reloaded = loadMethod.Invoke(window, new object[] { 0 });
                Assert.IsNotNull(reloaded);
                Assert.AreEqual("m2", reloaded.GetType().GetField("model").GetValue(reloaded));

                // 손상된 JSON은 GUI 스레드에서 예외 없이 처리되어야 한다
                // (JsonUtility는 빈 객체를 반환할 수 있으므로 DrawJevDiagnosis 측이 entries==null을 걸러낸다).
                File.WriteAllText(jevPath, "{ not-json !!");
                System.Threading.Thread.Sleep(600);
                Assert.DoesNotThrow(() => loadMethod.Invoke(window, new object[] { 0 }));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(window);
                File.Delete(reportPath);
                File.Delete(jevPath);
                Directory.Delete(dir);
            }
        }

        private static float MedianOf(int runs, Action action)
        {
            var samples = new float[runs];
            for (int i = 0; i < runs; i++)
            {
                var watch = Stopwatch.StartNew();
                action();
                watch.Stop();
                samples[i] = (float)watch.Elapsed.TotalMilliseconds;
            }

            Array.Sort(samples);
            return samples[runs / 2];
        }
    }
}
