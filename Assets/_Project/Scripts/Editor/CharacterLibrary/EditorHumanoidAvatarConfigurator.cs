using System;
using System.Linq;
using FbxMotion.FBXImporter;
using UnityEngine;

namespace FbxMotion.CharacterLibrary
{
    /// <summary>
    /// 모델 FBX를 Humanoid(CreateFromThisModel)로 설정한다.
    /// 모션 클립 검증이 포함된 EnsureHumanoid와 달리 캐릭터는 클립을 쓰지 않으므로 파일에 든 동작을 빼고 가져온다.
    /// 알려진 본 명명 규칙 폴백 매핑과 기준 자세를 만드는 코드는 재사용한다.
    /// </summary>
    internal static class EditorHumanoidAvatarConfigurator
    {
        internal static void EnsureHumanoidAvatar(string assetPath)
        {
            if (!(UnityEditor.AssetImporter.GetAtPath(assetPath) is UnityEditor.ModelImporter importer))
            {
                throw new InvalidOperationException(
                    $"ModelImporter를 찾을 수 없습니다: {assetPath}");
            }

            HumanDescription stored = importer.humanDescription;
            // 이전 버전이 첫 프레임을 기준 자세로 저장했는지는 동작을 빼기 전에만 비교할 수 있음.
            bool needsReferencePose = EditorHumanoidReferencePose.NeedsRebuild(
                UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(assetPath), stored);
            ExcludeMotion(importer, hasWrongReferencePose: needsReferencePose);

            bool shouldReimport = EnableHumanoid(importer);
            // 잘못된 기준 자세와 함께 지워진 본 연결과 제한값을 되돌림. 기준 자세는 아래에서 새로 만듦.
            if (needsReferencePose)
                importer.humanDescription = stored;
            HumanDescription description = importer.humanDescription;
            GameObject model = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (EditorHumanoidClipImportConfigurator.TryResolveHumanBoneNames(
                    model, description.human, out HumanBone[] resolved) &&
                !ReferenceEquals(description.human, resolved))
            {
                description.human = resolved;
                importer.humanDescription = description;
                shouldReimport = true;
            }
            else if ((description.human == null || description.human.Length == 0) &&
                     EditorHumanoidClipImportConfigurator.TryBuildFallbackHumanDescription(
                         model, description, out HumanDescription fallback))
            {
                // MMD 계열 본 명명 등 자동 매핑이 비는 리그에 프로젝트 명명 규칙 매핑을 적용한다.
                importer.humanDescription = fallback;
                needsReferencePose = true;
                shouldReimport = true;
            }

            // 프로젝트 본 템플릿과 계층이 일치하는 리그에서 소실된 Chest 역할만 보완한다.
            description = importer.humanDescription;
            if (description.human != null && !description.human.Any(bone => bone.humanName == "Chest") &&
                EditorHumanoidClipImportConfigurator.TryCompleteTemplateChestMapping(
                    model, description.human,
                    FBXImportController.LoadBoneMappingRuntime(), out HumanBone[] completed))
            {
                description.human = completed;
                importer.humanDescription = description;
                shouldReimport = true;
            }

            // 위의 명명 규칙 매핑과 이전 버전이 저장한 파일은 모델이 놓인 자세가 T자세인지 확인하지 않고 기준으로 들어 있음.
            if (needsReferencePose)
            {
                EditorHumanoidReferencePose.StoreOriginalPose(importer, importer.humanDescription);
                shouldReimport = true;
            }

            if (shouldReimport)
            {
                importer.SaveAndReimport();
            }
        }

        // 동작을 함께 가져오면 모델이 첫 프레임 자세로 놓여, 기준 자세와 재생 전에 서 있는 자세가 모두 어긋남.
        private static void ExcludeMotion(UnityEditor.ModelImporter importer, bool hasWrongReferencePose)
        {
            if (!importer.importAnimation || importer.importedTakeInfos.Length == 0)
                return;

            importer.importAnimation = false;
            // 잘못된 기준 자세를 남긴 채 멈추면 다음 실행이 사람이 맞춘 값으로 잘못 봄.
            // Humanoid를 풀면 Unity가 그 값을 지우므로, 다음 실행이 동작 없는 새 파일로 이어짐.
            if (hasWrongReferencePose)
                importer.animationType = UnityEditor.ModelImporterAnimationType.Generic;
            importer.SaveAndReimport();
        }

        // 설정을 바꿨으면 true를 반환함.
        private static bool EnableHumanoid(UnityEditor.ModelImporter importer)
        {
            bool hasChanged = false;
            // 의상 클로스 자동 생성이 스커트 정점을 읽으므로 씬 기본 캐릭터처럼 Read/Write를 켬.
            if (!importer.isReadable)
            {
                importer.isReadable = true;
                hasChanged = true;
            }
            if (importer.animationType != UnityEditor.ModelImporterAnimationType.Human)
            {
                importer.animationType = UnityEditor.ModelImporterAnimationType.Human;
                hasChanged = true;
            }
            if (importer.avatarSetup != UnityEditor.ModelImporterAvatarSetup.CreateFromThisModel)
            {
                importer.avatarSetup = UnityEditor.ModelImporterAvatarSetup.CreateFromThisModel;
                hasChanged = true;
            }

            return hasChanged;
        }
    }
}
