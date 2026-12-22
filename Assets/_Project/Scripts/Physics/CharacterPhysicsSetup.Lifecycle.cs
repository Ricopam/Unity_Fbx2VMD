using System.Linq;
using MagicaCloth2;
using UnityEngine;

namespace FbxMotion.ClothPhysics
{
    /// <summary>
    /// 머리카락 스프링 본과 의상 클로스의 초기화·재설정을 관리함.
    /// </summary>
    public partial class CharacterPhysicsSetup
    {
        // MC2의 비동기 빌드에 유예 시간을 주고 Update에서 판정함.
        int integrityCheckDelay;
        int buildWaitRetries;
        const int BuildWaitFrames = 5;
        const int MaxBuildWaitRetries = 60;

        /// <summary>씬 직렬화 클로스에 현재 컴포넌트 파라미터 재적용 예약.</summary>
        bool pendingParamApply;

        void OnEnable()
        {
            if (Application.isPlaying && SpringHairBackend.FindProducts(transform).Any())
            {
                ResolveTorsoAndHead(out float torso, out _);
                ReapplySpringParameters(torso);
            }
            if (Application.isPlaying && generatedCloths.Count > 0)
            {
                graceUntilFrame = Time.frameCount + RebuildGraceFrames;
                integrityCheckDelay = RebuildGraceFrames + 5; // 유예 종료 후 무결성 판정
                buildWaitRetries = 0;
                // 씬에 직렬화된 클로스는 생성 시점 파라미터를 갖는다 —
                // 튜닝/springProfile 변경이 반영되도록 빌드 완료 후 한 번 재적용한다
                pendingParamApply = true;
            }
        }

        void Update()
        {
            // 다른 에셋이 PlayerLoop를 덮어쓰면 MC2 시뮬레이션이 조용히 멈춘다.
            // InitCustomGameLoop는 이미 등록돼 있으면 즉시 반환하는 멱등 호출.
            if (playerLoopGuard && Application.isPlaying && Time.frameCount % 120 == 0)
                MagicaManager.InitCustomGameLoop();

            // 빌드 완료를 기다리던 지연 셋업 — 빌드 중 클로스가 없어지면 실행
            if (deferredSetup && !generatedCloths.Any(c =>
                    c != null && c.Process.IsState(ClothProcess.State_Build)))
            {
                deferredSetup = false;
                SetupInternal();
                return;
            }
            if (integrityCheckDelay <= 0)
                return;
            if (--integrityCheckDelay > 0)
                return;

            CheckIntegrityAndRebuild();
        }

        // 무결성 확인 시점 — 씬 직렬화 클로스의 구 파라미터를 현재 설정으로 한 번 재적용한다.
        private void CheckIntegrityAndRebuild()
        {
            // 빌드 중인 천을 재생성으로 파괴하면 무효 천이 남으므로 빌드가 끝날 때까지 판정을 미룸.
            // 빌드가 끝내 안 끝나는 천 때문에 판정이 영영 미뤄지지 않게 횟수를 제한함.
            if (buildWaitRetries < MaxBuildWaitRetries && IsAnyClothBuilding())
            {
                buildWaitRetries++;
                integrityCheckDelay = BuildWaitFrames;
                return;
            }
            int invalid = 0;
            foreach (var cloth in generatedCloths)
                if (!IsClothAlive(cloth) || HasLostVertexAttributes(cloth))
                    invalid++;
            if (invalid == 0)
            {
                if (pendingParamApply)
                {
                    pendingParamApply = false;
                    ReapplyParameters();
                }
                return;
            }
            pendingParamApply = false; // 재생성 경로는 생성 시점 파라미터를 직접 쓴다
            if (autoRebuildOnEnable)
            {
                Debug.Log($"[CharacterPhysicsSetup] 무효 클로스 {invalid}개 — 자동 재설정 실행", this);
                Rebuild();
            }
            else
            {
                Debug.LogWarning($"[CharacterPhysicsSetup] 무효 클로스 {invalid}개 감지. " +
                    "ContextMenu '자동 물리 설정 실행'으로 재설정하거나 autoRebuildOnEnable을 켜세요.", this);
            }
        }


        private bool IsAnyClothBuilding()
        {
            foreach (var cloth in generatedCloths)
                if (cloth != null && cloth.Process.IsState(ClothProcess.State_Build) && !cloth.Process.IsRunning())
                    return true;
            return false;
        }

        /// <summary>
        /// 씬에 저장됐다가 Play에서 되살아난 MeshCloth인지 판정함. 정점별 고정/이동 속성은 MC2가 저장하지 않아
        /// 이런 천은 유효해 보여도 움직일 입자가 0개라 옷이 본만 따라감(2026-12-11 Main_Recoding 치마 이동 입자 0).
        /// </summary>
        internal static bool HasLostVertexAttributes(MagicaCloth cloth)
        {
            if (cloth == null || cloth.SerializeData.clothType != ClothProcess.ClothType.MeshCloth)
                return false;
            ClothSerializeData2 data = cloth.GetSerializeData2();
            // 미리 구운 데이터나 직접 칠한 선택 데이터로 빌드되는 천은 속성 목록이 없어도 정상임.
            bool buildsFromSavedData = data.preBuildData.UsePreBuild() || data.selectionData.IsValid();
            return cloth.SerializeData.paintMode == ClothSerializeData.PaintMode.Manual &&
                !buildsFromSavedData && data.vertexAttributeList.Count == 0;
        }

        private int ReapplySpringParameters(float torso)
        {
            var springs = SpringHairBackend.FindProducts(transform).ToList();
            foreach (var spring in springs)
                SpringHairBackend.ApplyBodyUnit(spring, torso);
            return springs.Count;
        }

    }
}
