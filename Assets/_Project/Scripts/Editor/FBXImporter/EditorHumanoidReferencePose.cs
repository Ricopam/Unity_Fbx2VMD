using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 모션·캐릭터 FBX의 Humanoid 기준 자세(T자세)를 파일에 저장된 원래 자세에서 만듦.
    /// 애니메이션을 함께 가져온 모델은 첫 프레임 자세로 놓이므로, 그 값을 기준으로 쓰면 팔이 그만큼 어긋남.
    /// </summary>
    internal static class EditorHumanoidReferencePose
    {
        // 메타 파일에 글자로 저장될 때 생기는 반올림 차이는 같은 자세로 봄.
        private const float SamePoseToleranceDegrees = 0.2f;

        /// <summary>
        /// 저장된 기준 자세를 다시 만들어야 하는지 확인함. 모델이 놓인 자세가 T자세가 아닌데 그대로 저장된 경우에 해당함.
        /// 사람이 따로 맞춘 기준 자세는 모델이 놓인 자세와 다르므로 T자세가 아니어도 해당하지 않음.
        /// </summary>
        internal static bool NeedsRebuild(GameObject model, HumanDescription description)
        {
            if (model == null || description.human == null || description.skeleton == null ||
                !HasSamePose(model, description))
                return false;

            return StraightenCopy(model, description.human, out _).Count > 0;
        }

        /// <summary>
        /// Humanoid로 설정된 모션의 기준 자세만 다시 만듦. 본 연결·제한값·클립 설정은 유지함.
        /// 원래 자세를 읽느라 애니메이션을 끄고 한 번 가져오므로, 끝나면 호출자가 저장하고 다시 가져와야 함.
        /// </summary>
        internal static void Rebuild(ModelImporter importer)
        {
            HumanDescription description = importer.humanDescription;

            // 애니메이션 없이 가져와야 모델이 첫 프레임이 아닌 파일의 원래 자세로 놓임.
            // Humanoid 유형은 바꾸지 않음. 바꾸면 Unity가 본 연결과 제한값을 지워 중단됐을 때 되돌릴 수 없음.
            importer.importAnimation = false;
            importer.SaveAndReimport();

            StoreOriginalPose(importer, description);
            importer.importAnimation = true;
        }

        /// <summary>
        /// 애니메이션 없이 가져온 모델의 자세를 T자세로 세워 기준 자세로 넣음. 저장하고 다시 가져오는 일은 호출자가 해야 함.
        /// </summary>
        internal static void StoreOriginalPose(ModelImporter importer, HumanDescription description)
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(importer.assetPath);
            List<string> straightened = StraightenCopy(model, description.human, out description.skeleton);
            Debug.Log(
                $"[FBXImport] 파일의 원래 자세로 기준 자세를 만듦. " +
                $"T자세로 세운 마디 {straightened.Count}개({string.Join(", ", straightened)}): {importer.assetPath}");

            importer.humanDescription = description;
        }

        // 메타 파일의 골격은 계층 순서와 다르게 저장되므로 이름으로 찾아 비교함.
        private static bool HasSamePose(GameObject model, HumanDescription description)
        {
            Transform[] bones = model.GetComponentsInChildren<Transform>(true);
            ILookup<string, Quaternion> storedRotations =
                description.skeleton.ToLookup(bone => bone.name, bone => bone.rotation);
            return description.human.All(entry =>
                HumanoidAvatarBuilder.TryFindUniqueMappedTransform(bones, entry.boneName, out Transform bone) &&
                storedRotations[bone.name].Any(rotation =>
                    Quaternion.Angle(rotation, bone.localRotation) <= SamePoseToleranceDegrees));
        }

        // 원본 에셋을 바꾸지 않도록 복제본을 T자세로 세워 골격 값을 읽음. 세운 마디의 역할 이름을 반환함.
        private static List<string> StraightenCopy(GameObject model, HumanBone[] human, out SkeletonBone[] skeleton)
        {
            GameObject copy = Object.Instantiate(model);
            try
            {
                copy.name = model.name;
                List<string> straightened = HumanoidTPose.Straighten(copy.transform, human);
                skeleton = HumanoidAvatarBuilder.CreateSkeleton(copy.transform);
                return straightened;
            }
            finally
            {
                Object.DestroyImmediate(copy);
            }
        }
    }
}
