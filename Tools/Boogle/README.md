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

## 과거 계측 폴더 분석과 사람 표식

`all-frames.csv`를 만들던 `full-clip` 계열 모드가 없어져 새 계측 폴더는 만들 수 없다. 아래 도구는 `Docs/Workflow/Local/evidence/boogle/` 아래 과거 실행 폴더를 읽을 때만 쓴다.

`playback`, `foot-live`, `full-clip` 실행 폴더의 `human-labels.csv`는 사람이 원본 모션을 먼저 보고 작성한다. `human-labels-template.csv`는 구간 확인용이므로 수정하지 않는다. 표식 완료 후 아래 명령으로 구간·양발·허용 표식·검토자 누락을 확인한다. 구조가 유효해도 원본 관찰 여부와 접지 의도는 자동 합격되지 않는다.

51열 전체 계측이 끝난 과거 폴더는 저장된 CSV만으로 원본 지지·자유발 후보, 불확실 구간, 전환점, 최종 결과와 어긋난 프레임을 추린다. 사람 표식과 Jev API 키는 필요하지 않다.

```powershell
node Tools/Boogle/analyze-contact-events.mjs "Docs/Workflow/Local/evidence/boogle/full-clip/RUN_ID/REQUEST_ID"
```

같은 로컬 실행 폴더에 `contact-events.json`을 기록한다. `full-clip` 외에도 허용된 증거 패밀리인 `full-clip-f14`(하체 전용 F14 경로)와 `vrm-character`의 `<RUN_ID>/<REQUEST_ID>` 폴더도 분석할 수 있고, 각 패밀리의 실행 매니페스트(`full-clip-runs`, `alternate-model-runs`, `vrm-character-runs`)와 경로가 맞지 않으면 거부한다. `review_queue`는 우선 검토할 사건 ID이며 원본 바닥 높이와 물리 이상 임계값은 임시 후보 기준이다. 원본의 XZ·압력 정보가 없어 고정·의도된 이동과 앞꿈치·뒤꿈치 접촉을 확정하지 않는다. 결과 `MANUAL_REVIEW_REQUIRED`는 화면·의도 확인 전의 상태이며 품질 합격을 뜻하지 않는다. `790` 같은 기존 시각 회귀 프레임은 사건이 없어도 다음 국소 캡처에서 별도 확인한다.

```powershell
node Tools/Boogle/validate-human-labels.mjs "Docs/Workflow/Local/evidence/boogle/full-clip/RUN_ID/REQUEST_ID/human-labels.csv"
```

Jev 보조 검토는 47열 이상 `full-clip` 계측 폴더에 별도 명령으로 실행한다. `TYPESAFE_API_KEY`가 없으면 외부 전송 없이 애매한 구간의 영어 요청 초안만 `jev-review.json`에 남긴다. 환경변수에 키가 있는 상태로 명령을 실행하면 구간당 원본 계측 1회, 예비 판정과 최종 지지 역할이 다를 때만 단계별 계측 1회를 Jev API에 보낸다. 키를 파일이나 Git에 저장하지 않는다.

```powershell
node Tools/Boogle/review-contact-intent.mjs "Docs/Workflow/Local/evidence/boogle/full-clip/RUN_ID/REQUEST_ID"
```

결과는 같은 로컬 폴더의 `jev-review.json`·`jev-review.csv`에 저장한다. Jev 응답은 검토 순서 제안이며 E2E 합격이나 제품 보정값을 바꾸지 않는다. 기존 39열 계측은 원본 속도 값이 없어 `BLOCKED`로 반환한다.
