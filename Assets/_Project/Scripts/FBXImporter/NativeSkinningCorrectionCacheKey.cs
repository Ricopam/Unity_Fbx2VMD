using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 표면 보정 캐시의 재사용 키를 계산함. 캐릭터·모션·메시·알고리즘 버전이
    /// 전부 일치할 때만 같은 키가 나오도록 해시 입력을 구성한다.
    /// </summary>
    internal static partial class NativeSkinningCorrectionCacheKey
    {
        // 표면 솔버와 지지 해제 계산을 독립적으로 버전 관리함.
        // 36: 기준 정점을 렌더러 로컬(스케일 제외) 공간으로 통일해 스케일된 모델의 이전 캐시와 분리함.
        // 37: 미채택 headroom·wide 후보 보관 복원으로 블렌드·신장 복원·리시드 결과가 달라져 이전 캐시와 분리함.
        // 38: 솔버를 미터 공간에서 풀어 스케일된 모델의 보정 결과가 바뀜(렌더러 스케일도 키에 포함).
        internal const int AlgorithmVersion = 38;
        // 2: 접지 발끝 방향을 경사 변화량으로 옮겨 접지 구간 발 자세가 바뀌어 이전 캐시와 분리함.
        // 3: 앞꿈치 지지 발끝 하향 상한이 원본 경사를 50도까지 따라 접지 구간 발 자세가 바뀌어 이전 캐시와 분리함.
        // 4: 목표 IK 경로 발끝 하향 상한도 원본 경사를 50도까지 따라 접지 구간 발 자세가 바뀔 수 있어 이전 캐시와 분리함.
        // 5: 신발 혼합 띠가 넓은 모델의 발가락 젖힘 한계를 줄여 발가락·접지 자세가 바뀌어 이전 캐시와 분리함.
        // 6: 발가락 젖힘 한계 하한을 30→40도로 올려 발가락·접지 자세가 바뀌어 이전 캐시와 분리함.
        // 7: 발가락 젖힘 한계를 없애고 신발 혼합 띠 가중치를 재배치해 발가락·밑창·접지 자세가 바뀌어 이전 캐시와 분리함.
        // 8: 앞꿈치 지지 발끝 하향 원본 추종 한계를 50→60도로 올려 접지 자세가 바뀌어 이전 캐시와 분리함.
        // 9: 원본 클립의 한 프레임 튐·멈춤 구간을 보간한 정리 클립으로 재생해 자세가 바뀌어 이전 캐시와 분리함.
        // 10: 뒤꿈치 해제 시 발끝 상한·지지면 보조 정렬을 뒤꿈치 가중치에 따라 연속으로 섞어 접지 자세가 바뀌어 이전 캐시와 분리함.
        // 11: 손이 몸통·머리에 파묻힌 만큼 팔을 다시 풀어 손 자세가 바뀌어 이전 캐시와 분리함.
        // 12: 원본 클립 손·팔뚝 급전환을 앞뒤 프레임에 나눠 손 자세가 바뀌어 이전 캐시와 분리함.
        // 13: 소매 날개 본을 몸통·머리 밖으로 돌려 소매 모습이 바뀌어 이전 캐시와 분리함.
        // 14: 골반을 따르는 치마 재질 정점(허리띠·끈)을 손·소매 접촉 표면에 넣어 손 자세가 바뀌어 이전 캐시와 분리함.
        // 15: 손 접촉 표면에 다리를 넣어 허벅지에 파묻힌 손을 빼 손 자세가 바뀌어 이전 캐시와 분리함.
        // 16: 소매 날개가 팔 교차 시 반대쪽 팔·소매 밖으로도 돌아 소매 모습이 바뀌어 이전 캐시와 분리함.
        // 17: 손·팔뚝 급전환 창에서 함께 크게 바뀐 위팔 곡선도 나눠 원본 정리 클립이 바뀌어 이전 캐시와 분리함.
        // 18: 부위별 한 프레임 멈춤(중복 프레임)을 원본 정리에서 채워 정리 클립이 바뀌어 이전 캐시와 분리함.
        // 19: 손을 밀 때 거의 편 팔의 팔꿈치를 모델 기준 쪽으로 굽혀 팔 자세가 바뀌어 이전 캐시와 분리함.
        // 20: 170도를 넘는 팔뚝 비틀림을 위팔로 옮겨 원본 정리 클립이 바뀌어 이전 캐시와 분리함.
        // 21: 신발이 접히는 띠를 넓히고 접히는 선을 비스듬히 바꿔 밑창 모양이 달라져 이전 캐시와 분리함.
        private const int GroundingReleaseVersion = 21;
        // 기존 키에는 사람 표식 적용 여부가 없어 이전 캐시와 분리함.
        private const string PoseIdentityPrefix = "pose-v2:";

        internal readonly struct RendererIdentity
        {
            internal RendererIdentity(
                string rendererPath,
                string meshAssetId,
                int vertexCount,
                string vertexHash,
                float metersPerLocalUnit)
            {
                RendererPath = rendererPath;
                MeshAssetId = meshAssetId;
                VertexCount = vertexCount;
                VertexHash = vertexHash;
                MetersPerLocalUnit = metersPerLocalUnit;
            }

            internal string RendererPath { get; }
            internal string MeshAssetId { get; }
            internal int VertexCount { get; }
            internal string VertexHash { get; }
            // 솔버는 미터 공간에서 풀므로 같은 메시라도 렌더러 스케일이 다르면 보정량이 다르다.
            internal float MetersPerLocalUnit { get; }
        }

#if UNITY_EDITOR
        internal static bool TryCompute(
            AnimationClip motionClip,
            string motionName,
            int frameCount,
            float frameRate,
            GameObject sourceModelAsset,
            Animator animator,
            NativeSkinningSurfaceContract[] contracts,
            string poseIdentity,
            out byte[] keyHash,
            out string errorMessage)
        {
            keyHash = null;
            errorMessage = string.Empty;
            if (!TryValidateComputeInputs(animator, contracts, motionClip, ref errorMessage))
            {
                return false;
            }

            try
            {
                var segments = BuildBaseSegments( poseIdentity, motionName, frameCount, frameRate, motionClip, sourceModelAsset, animator);

                // 렌더러 — 경로·메시 에셋·정점 내용. 경로 정렬로 순서를 고정한다.
                if (!TryAppendRendererSegments(segments, animator, contracts, ref errorMessage))
                {
                    return false;
                }

                keyHash = ComputeKeyHash(segments);
                return true;
            }
            catch (Exception exception)
            {
                errorMessage = $"보정 캐시 키를 계산하지 못했습니다: {exception.Message}";
                return false;
            }
        }

        // 계산 대상과 클립 영속성을 검증한다 — 비영속 클립은 파일 해시를 잡을 수 없어 캐시 비활성.
        static bool TryValidateComputeInputs(
            Animator animator, NativeSkinningSurfaceContract[] contracts,
            AnimationClip motionClip, ref string errorMessage)
        {
            if (animator == null || contracts == null || contracts.Length == 0)
            {
                errorMessage = "보정 캐시 키를 계산할 대상이 없습니다.";
                return false;
            }
            if (motionClip != null && string.IsNullOrEmpty(AssetDatabase.GetAssetPath(motionClip)))
            {
                errorMessage = "모션 클립이 에셋이 아니라 보정 캐시를 사용할 수 없습니다.";
                return false;
            }
            return true;
        }

        // 렌더러 정체성을 수집해 세그먼트에 추가한다 — 대상이 없으면 false.
        static bool TryAppendRendererSegments(
            List<string> segments, Animator animator,
            NativeSkinningSurfaceContract[] contracts, ref string errorMessage)
        {
            RendererIdentity[] identities = CollectRendererIdentities(animator, contracts);
            if (identities.Length == 0)
            {
                errorMessage = "보정 캐시 키를 계산할 Renderer가 없습니다.";
                return false;
            }
            AppendRendererSegments(segments, identities);
            return true;
        }

        static List<string> BuildBaseSegments(
            string poseIdentity, string motionName, int frameCount,
            float frameRate, AnimationClip motionClip,
            GameObject sourceModelAsset, Animator animator)
        {
            return new List<string>
            {
                "v" + AlgorithmVersion,
                "grounding-release:" + GroundingReleaseVersion,
                PoseIdentityPrefix + poseIdentity,
                Application.unityVersion,
                "motion:" + (motionName ?? string.Empty),
                "frames:" + frameCount,
                "rate:" + frameRate.ToString("R"),
                "clip:" + GetAssetIdentity(motionClip),
                "clipFile:" + GetAssetFileHash(motionClip),
                "sourceModel:" + GetAssetIdentity(sourceModelAsset),
                // 가중치·바인드포즈만 바뀐 재임포트는 정점 수가 같아
                // stale 히트가 되므로 소스 파일 내용 해시도 키에 넣는다.
                "sourceModelFile:" + GetAssetFileHash(sourceModelAsset),
                "avatar:" + GetAssetIdentity(animator.avatar)
            };
        }

        static RendererIdentity[] CollectRendererIdentities(
            Animator animator, NativeSkinningSurfaceContract[] contracts)
        {
            return contracts
                .Select(contract => contract.Renderer)
                .Where(renderer => renderer != null)
                .Distinct()
                .Select(renderer => BuildIdentity(
                    animator,
                    renderer,
                    GetAssetIdentity(renderer.sharedMesh)))
                .Where(identity => identity.HasValue)
                .Select(identity => identity.Value)
                .OrderBy(identity => identity.RendererPath,
                         StringComparer.Ordinal)
                .ToArray();
        }

#endif

        // 런타임 키 경로가 호출 — 에디터 전용 자산이 아니므로 UNITY_EDITOR 가드 밖에 둠.
        static RendererIdentity[] CollectRuntimeRendererIdentities(
            Animator animator, NativeSkinningSurfaceContract[] contracts)
        {
            return contracts
                .Select(contract => contract.Renderer)
                .Where(renderer => renderer != null)
                .Distinct()
                .Select(renderer => BuildIdentity(
                    animator,
                    renderer,
                    GetRuntimeMeshIdentity(renderer.sharedMesh)))
                .Where(identity => identity.HasValue)
                .Select(identity => identity.Value)
                .OrderBy(identity => identity.RendererPath,
                         StringComparer.Ordinal)
                .ToArray();
        }

        static void AppendRendererSegments(
            List<string> segments, RendererIdentity[] identities)
        {
            foreach (RendererIdentity identity in identities)
            {
                segments.Add("renderer:" + identity.RendererPath);
                segments.Add("mesh:" + identity.MeshAssetId);
                segments.Add("verts:" + identity.VertexCount);
                segments.Add("vhash:" + identity.VertexHash);
                segments.Add("mpl:" + identity.MetersPerLocalUnit.ToString("R"));
            }
        }

        /// <summary>
        /// 빌드 환경용 캐시 키 — 에셋 식별자 대신 소스 FBX 파일 경로+내용 해시를
        /// 모션·소스 모델 식별자로 쓰고, 메시는 정점 내용 해시로 식별한다.
        /// </summary>
        internal static bool TryComputeRuntime( string sourceFilePath, string motionName, int frameCount, float frameRate, Animator animator, NativeSkinningSurfaceContract[] contracts, string poseIdentity, out byte[] keyHash, out string errorMessage)
        {
            keyHash = null;
            errorMessage = string.Empty;
            if (string.IsNullOrEmpty(sourceFilePath) || animator == null || contracts == null || contracts.Length == 0)
            {
                errorMessage = "보정 캐시 키를 계산할 대상이 없습니다.";
                return false; }
            try
            {
                string sourceFileHash = ComputeFileHash(sourceFilePath);
                if (string.IsNullOrEmpty(sourceFileHash))
                {
                    errorMessage = "소스 FBX 파일을 읽을 수 없어 보정 캐시를 사용할 수 없습니다.";
                    return false; }
                var segments = new List<string> {
                    "v" + AlgorithmVersion, "grounding-release:" + GroundingReleaseVersion, PoseIdentityPrefix + poseIdentity, Application.unityVersion, "runtime", "motion:" + (motionName ?? string.Empty), "frames:" + frameCount, "rate:" + frameRate.ToString("R"), "sourceFile:" + Path.GetFullPath(sourceFilePath), "sourceFileHash:" + sourceFileHash, "avatar:" + (animator.avatar == null ? string.Empty : animator.avatar.name) };
                RendererIdentity[] identities = CollectRuntimeRendererIdentities(animator, contracts);
                if (identities.Length == 0)
                {
                    errorMessage = "보정 캐시 키를 계산할 Renderer가 없습니다.";
                    return false; }
                AppendRendererSegments(segments, identities);
                keyHash = ComputeKeyHash(segments);
                return true; } catch (Exception exception)
            {
                errorMessage = $"보정 캐시 키를 계산하지 못했습니다: {exception.Message}";
                return false; } }

        private static byte[] ComputeKeyHash(List<string> segments)
        {
            using (var hash = SHA256.Create())
            {
                byte[] source = Encoding.UTF8.GetBytes(
                    string.Join("\n", segments));
                byte[] full = hash.ComputeHash(source);
                var key = new byte[
                    NativeSkinningCorrectionCacheFileStore.KeyHashLength];
                Buffer.BlockCopy(full, 0, key, 0, key.Length);
                return key;
            }
        }

        // 정점 내용 해시가 곧 메시 실체 — 에셋 경로가 없는 런타임 메시도 식별된다.
        internal static string GetRuntimeMeshIdentity(Mesh mesh)
        {
            if (mesh == null)
            {
                return string.Empty;
            }
            return "vhash:" + ComputeVertexHash(mesh);
        }

        // Animator 루트 기준 상대 경로 — 씬 렌더러와 캐시 항목의 재바인딩 키.
        internal static string GetRendererPath(
            Animator animator,
            SkinnedMeshRenderer renderer)
        {
            if (animator == null || renderer == null)
            {
                return string.Empty;
            }
            Transform root = animator.transform;
            Transform current = renderer.transform;
            var segments = new List<string>();
            while (current != null && current != root)
            {
                // 동명 sibling이 허용되므로 이름만으론 경로가 충돌한다 —
                // sibling 인덱스를 붙여 계층이 안정적인 동안 1:1 매칭을 보장한다.
                segments.Add(current.name + "#" + current.GetSiblingIndex());
                current = current.parent;
            }
            if (current != root)
            {
                segments.Add(root.name + "#" + root.GetSiblingIndex());
            }
            segments.Reverse();
            return string.Join("/", segments);
        }

        private static RendererIdentity? BuildIdentity(
            Animator animator,
            SkinnedMeshRenderer renderer,
            string meshAssetId)
        {
            Mesh mesh = renderer.sharedMesh;
            if (mesh == null)
            {
                return null;
            }
            return new RendererIdentity(
                GetRendererPath(animator, renderer),
                meshAssetId,
                mesh.vertexCount,
                ComputeVertexHash(mesh),
                NativeSkinningMeterSpace.ResolveMetersPerLocalUnit(
                    renderer.transform.lossyScale, out _));
        }

    }
}
