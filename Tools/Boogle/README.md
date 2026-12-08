# FBX2VMD E2E 테스트 도구

[프로젝트 요구사항](2026-09-24-FBX2VMD-E2E-테스트-적용-요구사항.md)을 이 폴더에서 관리한다. 이 폴더의 `boogle-sdk-0.1.0-beta.0.tgz`는 공용 SDK이며, FBX2VMD 테스트 설정과 시나리오는 별도로 작성한다.

## 첫 Unity 테스트 연결

Node.js 24와 `Assets/_Project/Tools/MainRecordingSettings`의 SDK 설치가 필요하다. 대상 프로젝트를 열고 있는 Unity Editor를 종료한 뒤 실행한다.

```powershell
node Tools/Boogle/run-unity-test.mjs "C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Unity.exe"
```

기본 실행 대상은 기존 `FbxPlaybackSmokeAutomationStoreTests`의 EditMode 테스트 한 건이다. 다른 기존 EditMode 테스트는 두 번째 인수에 테스트 전체 이름을 전달한다. SDK 실행 ID와 Unity 결과 요약은 `Docs/Workflow/Local/evidence/boogle/` 아래 봉인된다. 출력 JSON의 `runId`로 실행을 조회할 수 있다.

```powershell
cd Assets/_Project/Tools/MainRecordingSettings
npm run boogle -- detail f2f44dc8-83ef-46d0-9d26-b0e52d1c4d20 RUN_ID --data-root "D:\Project\02_Magical_Play\01_Develop\Unity_Fbx2VMD\Docs\Workflow\Local\evidence\boogle"
```

이 연결은 SDK와 기존 Unity 테스트의 연동 확인용이다. `F01`~`F15` 제품 E2E 판정은 요구사항 문서의 실제 자동 경로와 Game View 근거가 연결된 뒤 수행한다. SDK Unity 어댑터는 현재 원시 XML·에디터 로그를 저장하지 않고 결과 요약만 보존한다.

## 제품 E2E

제품 E2E는 `Assets/_Project/Tools/MainRecordingSettings/tests-e2e/unity`의 테스트로 실행한다. 이 폴더에 있던 `run-product-smoke.mjs`는 2026-12-08에 삭제했다. 삭제된 씬을 전제로 했고, 계측 모드가 부르던 Unity 명령도 기존 접지 계층 정리와 함께 없어졌기 때문이다.

```powershell
cd Assets/_Project/Tools/MainRecordingSettings
npm run test:e2e -- --config e2e.unity.config.ts
```

Unity Editor에서 대상 프로젝트를 열어 둔 상태로 실행한다. `--config`를 빼면 설정창용 기본 설정이 쓰여 Unity 테스트가 돌지 않는다.

전체 회귀(208초 4K)와 구간 3종(앞·중간·끝 31초) 실행은 대체 테스트가 없다. Unity 쪽 명령(`FbxPlaybackSmokeRunner`)은 남아 있으므로 필요해지면 위 테스트 폴더에 추가한다. 2초 VMD smoke(F06)와 전체 VMD 산출(F12)은 VMD 변환 보류로 Unity 명령이 없어 테스트가 건너뛰어진다.

삭제한 스크립트의 `recover <runId>`와 시간 초과 뒤 3분 대기 복구는 대체가 없다. 새 테스트는 시도 종료 때 Play 종료와 `satisfaction_2.vmd`/`.vrm` 백업 복원만 수행한다.

이 폴더의 Markdown 문서는 로컬 전용이며 Git 추적 대상에서 제외된다.

## 과거 계측 폴더

`all-frames.csv`를 만들던 `full-clip` 계열 모드와, 그 파일을 읽던 분석·표식 도구(접촉 사건 분석, 자세 결함 계측, 사람 표식 검증·평가, Jev 보조 검토 등 12개)는 삭제했다. 평가 대상이던 프레임 단위 접지 계층이 없어져 새 계측으로는 같은 열을 만들 수 없기 때문이다.

`Docs/Workflow/Local/evidence/boogle/` 아래 과거 실행 폴더와 `human-labels.csv`는 그대로 남아 있다. 과거 수치를 다시 뽑아야 하면 도구가 들어 있는 마지막 커밋 `f065fb6c`에서 해당 파일을 꺼내 같은 폴더에 실행한다(이 폴더는 Git 추적 대상이 아니라 작업한 PC에만 있다).

`human-labels.csv`의 열은 `from_frame,to_frame,side,contact_label,motion_label,reviewer,notes`이다. 접촉 표식은 `앞꿈치`, `뒤꿈치`, `발 전체`, `공중`, `불확실`, 이동 표식은 `고정`, `구르기`, `의도된 이동`, `불확실`을 쓴다.

영상 기준 집계(`baseline-inventory`, `video-calibration-stats`), 외부 접지 채점기 연결(`underpressure-score.py`), 정점 덤프 확인용 `analyze_prep_dump.py`도 삭제했다. 호출자가 없고 일회성이거나 평가 대상이 사라졌기 때문이며, 필요하면 커밋 `c2d46dc3`에서 꺼낸다. 외부 채점기 클론 `Tools/Boogle/external/`은 추적 제외 폴더라 PC에 그대로 있다. 정점 덤프를 쓰는 기능(`NativeSkinningCorrectionPreprocessor`, `native-prep-dump.flag`가 있을 때 동작)은 남아 있고, `NativeSkinningPreparationFailureDiagnosticsTests`가 그 덤프를 읽어 실패 프레임을 재현한다. 파일 형식은 int32 정점 수 뒤에 float32 xyz가 반복되는 구조다.

`pose-novelty.mjs`는 근육 공간에서 자세가 낯선 정도를 점수화하는 도구로 남겨 두었다. 입력 `pose-muscles.jsonl`을 기록하는 계측은 현재 없어 과거 실행 폴더의 파일에만 쓸 수 있다.
