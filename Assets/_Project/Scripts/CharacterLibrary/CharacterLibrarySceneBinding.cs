using System.Collections.Generic;
using FbxMotion.FBXImporter;
using UniGLTF;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace FbxMotion.CharacterLibrary
{
    /// <summary>
    /// 로드된 라이브러리 캐릭터와 FBXMotionPipeline.targetCharacter 사이의
    /// 교체/복원을 담당하는 세션 상태. 에디터 창과 런타임 매니저가 공용한다.
    /// 복원에 필요한 이전 타겟은 CharacterLibraryInstance 마커에 직렬화로 보관한다.
    /// </summary>
    public static class CharacterLibrarySceneBinding
    {
        private const string DefaultRootName = "Library Character";
        /// <summary>
        /// 커밋 완료 후 (스왑 전 씬 캐릭터, 새 루트)로 알림. 물리 설정처럼
        /// 이 어셈블리가 참조할 수 없는 기능이 새 캐릭터에 다시 붙을 수 있게 함.
        /// </summary>
        public static event System.Action<GameObject, GameObject> CharacterCommitted;

        /// <summary>
        /// 검증이 끝난 인스턴스를 활성 캐릭터로 커밋한다.
        /// 기존 라이브러리 캐릭터는 파괴하고, 씬 소유 캐릭터는 비활성화로 보존한다.
        /// gltfInstance가 있으면 glTF 지연 표시 메시를 먼저 드러낸다(FBX 경로는 null).
        /// </summary>
        public static void Commit(
            FBXMotionPipeline pipeline, string entryId, GameObject newRoot,
            RuntimeGltfInstance gltfInstance = null, string displayName = null)
        {
            if (pipeline == null || newRoot == null)
            {
                return;
            }

            GameObject previousTarget = pipeline.targetCharacter;
            CharacterLibraryInstance previousLibrary = FindMarkerOn(previousTarget);

            bool previousDeactivated = ResolveCommitMarker(
                newRoot, entryId, previousTarget, previousLibrary);

            ApplyCommitSwap(pipeline, newRoot, previousTarget, previousDeactivated, gltfInstance, displayName);
            CleanupLibraryLeftovers(pipeline, newRoot);
            NotifyCommitted(newRoot);
        }

        // 구독자 실패가 이미 끝난 캐릭터 교체를 되돌리지 않게 구독자별로 격리함.
        private static void NotifyCommitted(GameObject newRoot)
        {
            if (CharacterCommitted == null)
            {
                return;
            }
            var marker = newRoot.GetComponent<CharacterLibraryInstance>();
            GameObject sceneSource = marker != null ? marker.previousSceneTarget : null;
            foreach (System.Action<GameObject, GameObject> handler in CharacterCommitted.GetInvocationList())
            {
                try { handler(sceneSource, newRoot); }
                catch (System.Exception error) { Debug.LogException(error); }
            }
        }

        // 신규 루트에 마커를 보장하고 이전 타겟 계승·보존을 처리함.
        // 반환값은 이전 씬 타겟을 비활성화했는지 여부.
        private static bool ResolveCommitMarker(
            GameObject newRoot, string entryId, GameObject previousTarget,
            CharacterLibraryInstance previousLibrary)
        {
            var marker = newRoot.GetComponent<CharacterLibraryInstance>();
            if (marker == null)
            {
                marker = newRoot.AddComponent<CharacterLibraryInstance>();
            }
            marker.entryId = entryId ?? string.Empty;

            if (previousLibrary != null)
            {
                // 다른 라이브러리 캐릭터를 교체하는 경우 원본 씬 캐릭터를 계승한다.
                marker.previousSceneTarget = previousLibrary.previousSceneTarget;
                return false;
            }
            if (previousTarget != null && previousTarget != newRoot)
            {
                // 씬 소유 캐릭터는 파괴하지 않고 비활성화로 보존한다.
                previousTarget.SetActive(false);
                marker.previousSceneTarget = previousTarget;
                return true;
            }
            return false;
        }

        static void ApplyCommitSwap(
            FBXMotionPipeline pipeline, GameObject newRoot, GameObject previousTarget,
            bool previousDeactivated, RuntimeGltfInstance gltfInstance, string displayName)
        {
            try
            {
                ApplySwapVisuals(pipeline, newRoot, gltfInstance, displayName);
            }
            catch
            {
                // 커밋 도중 실패하면 이전 캐릭터를 원래 상태로 되돌린다.
                if (pipeline.targetCharacter == newRoot)
                {
                    pipeline.targetCharacter = previousTarget;
                }
                if (previousDeactivated && previousTarget != null)
                {
                    previousTarget.SetActive(true);
                }
                throw;
            }
        }

        // 배치·툰 룩·활성화·타겟 교체를 한 번에 적용함.
        private static void ApplySwapVisuals(
            FBXMotionPipeline pipeline, GameObject newRoot, RuntimeGltfInstance gltfInstance, string displayName)
        {
            // 설정창이 대상 오브젝트 이름을 현재 캐릭터로 보여 주므로 라이브러리 표시 이름을 씀.
            // 이전 루트 정리는 CharacterLibraryInstance 표식으로 찾아 이름과 무관함.
            newRoot.name = string.IsNullOrWhiteSpace(displayName) ? DefaultRootName : displayName;
            newRoot.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            gltfInstance?.ShowMeshes();

            // VRM은 MToon 머티리얼로 로드되므로 다른 캐릭터 경로와 같은 툰 룩을 입힌다.
            // 프리셋이 없으면 0을 돌려 원본 머티리얼이 유지된다.
            ToonMaterialConverter.ApplyTo(newRoot);

            newRoot.SetActive(true);

            // 검증·배치가 모두 끝난 뒤에 타겟을 한 번만 교체한다.
            pipeline.targetCharacter = newRoot;
            pipeline.RebindIdlePoseGuard();
        }

        // 같은 씬의 이전 라이브러리 캐릭터가 남아 있으면 정리한다.
        // 다른 열린 씬/프리팹 편집 단계의 마커는 건드리지 않는다.
        static void CleanupLibraryLeftovers(FBXMotionPipeline pipeline, GameObject newRoot)
        {
            List<GameObject> leftovers = FindAllLibraryRoots(pipeline.gameObject.scene);
            for (int i = 0; i < leftovers.Count; i++)
            {
                if (leftovers[i] != null && leftovers[i] != newRoot)
                {
                    DestroyObject(leftovers[i]);
                }
            }
        }

        /// <summary>
        /// 라이브러리 캐릭터를 제거하고 스왑 전 씬 캐릭터로 되돌린다.
        /// 이전 타겟이 없으면 라이브러리 루트만 제거하고 false를 돌려준다.
        /// rebindGuard=false면 파이프라인의 유휴 가드 재초기화를 생략한다(씬 저장 콜백용).
        /// </summary>
        public static bool Restore( FBXMotionPipeline pipeline, out bool removedLibraryCharacter, bool rebindGuard = true)
        {
            GameObject libraryRoot = FindActiveLibraryRoot(pipeline);
            removedLibraryCharacter = libraryRoot != null;
            if (libraryRoot == null)
            {
                return false; }
            CharacterLibraryInstance marker = libraryRoot.GetComponent<CharacterLibraryInstance>();
            GameObject previous = marker != null ? marker.previousSceneTarget : null;
            // FindActiveLibraryRoot와 같은 기준: 타겟이 루트 자체이거나 그 자식이면
            // 라이브러리 캐릭터를 가리키는 것으로 본다.
            bool targetsLibrary = pipeline != null && pipeline.targetCharacter != null && pipeline.targetCharacter.transform.root == libraryRoot.transform;
            bool targetFree = pipeline != null && pipeline.targetCharacter == null;
            if (pipeline != null && (targetsLibrary || targetFree))
            {
                pipeline.targetCharacter = previous;
                if (rebindGuard)
                {
                    pipeline.RebindIdlePoseGuard(); } }
            DestroyObject(libraryRoot);
            // 파이프라인이 없거나 타겟이 비어 있거나 라이브러리를 가리키던 경우에만
            // 비활성 보존된 이전 캐릭터를 되살린다. 제3자가 다른 캐릭터를 가리키는
            // 동안에는 활성 캐릭터가 2개가 되는 것을 막기 위해 보류한다.
            bool canReactivate = previous != null && (pipeline == null || targetFree || targetsLibrary);
            if (canReactivate)
            {
                previous.SetActive(true);
                return true; }
            return false; }

        /// <summary>
        /// 파이프라인 씬(없으면 활성 씬)에서 라이브러리 표식이 붙은 루트를 찾는다.
        /// 파이프라인이 가리키는 루트를 우선하고, 없으면 첫 마커 루트를 돌려준다.
        /// </summary>
        public static GameObject FindActiveLibraryRoot(FBXMotionPipeline pipeline = null)
        {
            Scene scene = pipeline != null
                ? pipeline.gameObject.scene
                : SceneManager.GetActiveScene();
            List<GameObject> roots = FindAllLibraryRoots(scene);
            if (roots.Count == 0)
            {
                return null;
            }

            if (pipeline != null && pipeline.targetCharacter != null)
            {
                GameObject target = pipeline.targetCharacter;
                for (int i = 0; i < roots.Count; i++)
                {
                    if (roots[i] == target || roots[i].transform == target.transform.root)
                    {
                        return roots[i];
                    }
                }
            }
            return roots[0];
        }

        /// <summary>
        /// 지정한 씬에 존재하는 모든 라이브러리 마커 루트를 돌려준다(프리팹 에셋 제외).
        /// </summary>
        public static List<GameObject> FindAllLibraryRoots(Scene scene)
        {
            var roots = new List<GameObject>();
            CharacterLibraryInstance[] markers =
                Resources.FindObjectsOfTypeAll<CharacterLibraryInstance>();
            for (int i = 0; i < markers.Length; i++)
            {
                CharacterLibraryInstance marker = markers[i];
                if (marker == null ||
                    !marker.gameObject.scene.IsValid() ||
                    marker.gameObject.scene != scene)
                {
                    continue;
                }
                roots.Add(marker.gameObject);
            }
            return roots;
        }

        /// <summary>
        /// 라이브러리 루트를 파괴한다. 씬 저장 전 정리 훅에서도 사용한다.
        /// </summary>
        public static void DestroyLibraryRoot(GameObject root)
        {
            if (root == null || root.GetComponent<CharacterLibraryInstance>() == null)
            {
                return;
            }
            DestroyObject(root);
        }

        private static CharacterLibraryInstance FindMarkerOn(GameObject target)
        {
            if (target == null)
            {
                return null;
            }

            return target.GetComponent<CharacterLibraryInstance>() ??
                   target.GetComponentInParent<CharacterLibraryInstance>();
        }

        private static void DestroyObject(GameObject target)
        {
            if (target == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Object.Destroy(target);
            }
            else
            {
                Object.DestroyImmediate(target);
            }
        }
    }
}
