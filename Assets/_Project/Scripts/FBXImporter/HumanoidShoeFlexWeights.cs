using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 신발의 발·발가락 혼합 띠가 넓은 모델에서 렌더러 메시 사본의 발↔발가락 가중치 비율만 다시 나눠
    /// 밑창이 발볼에서 접히게 함. 원본 메시 에셋은 바꾸지 않고, 준비 동안 사본으로 바꿨다가 복원함.
    /// </summary>
    internal sealed class HumanoidShoeFlexWeights
    {
        // 발 계열 가중치 합이 이 이상인 정점만 신발 정점으로 봄(밑창 표본기와 같은 기준).
        private const float MinimumFootWeight = 0.5f;
        // 높이 범위는 발볼 근처(이 진행 위치 앞) 신발 정점에서 잼.
        private const float HeightSampleProgress = 0.55f;
        private const float MinimumShareChange = 0.0001f;

        // 외부 코드가 준비 중 메시 참조를 보관해도 유효하도록 사본은 원본이 살아 있는 동안 파괴하지 않고 재사용함.
        private readonly Dictionary<Mesh, (Mesh Copy, int Count)> _copies = new Dictionary<Mesh, (Mesh, int)>();
        private readonly List<(SkinnedMeshRenderer Renderer, Mesh Original, Mesh Copy)> _applied =
            new List<(SkinnedMeshRenderer, Mesh, Mesh)>();

        internal int RewrittenVertexCount { get; private set; }

        private sealed class Side
        {
            internal Transform Foot, Toes;
            internal Vector3 Up, Forward, Origin;
            internal float Back, Length, Low, Height, Center;
            internal float Progress(Vector3 world) => (Vector3.Dot(world - Origin, Forward) - Back) / Length;
            internal float NormalizedHeight(Vector3 world) => Mathf.Clamp01((Vector3.Dot(world, Up) - Low) / Height);
        }

        internal void Apply(Animator animator)
        {
            Restore();
            if (animator == null || !animator.isHuman) return;
            SkinnedMeshRenderer[] renderers = animator.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var sides = new List<Side>();
            AddSideIfWide(animator, renderers, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes, sides);
            AddSideIfWide(animator, renderers, HumanBodyBones.RightFoot, HumanBodyBones.RightToes, sides);
            if (sides.Count == 0) return;
            ReleaseOrphanCopies();
            HashSet<Renderer> clothRenderers = HumanoidClothRendererFinder.FindSimulatedRenderers();
            foreach (SkinnedMeshRenderer renderer in renderers)
            {
                Mesh original = renderer != null ? renderer.sharedMesh : null;
                // 천 시뮬레이션은 렌더러 메시를 자체 사본으로 바꿔 매 프레임 쓰므로 교체하면 시뮬레이션이 안 보임.
                if (!CanRead(original) || clothRenderers.Contains(renderer)) continue;
                if (!_copies.TryGetValue(original, out var entry))
                {
                    Mesh created = TryCreateRewrittenCopy(renderer, original, sides, out int count);
                    if (created == null) continue;
                    entry = (created, count);
                    _copies[original] = entry;
                }
                RewrittenVertexCount += entry.Count;
                renderer.sharedMesh = entry.Copy;
                _applied.Add((renderer, original, entry.Copy));
            }
        }

        // 원본 메시가 파괴된(모델이 사라진) 사본만 정리함.
        private void ReleaseOrphanCopies()
        {
            var orphans = new List<Mesh>();
            foreach (var pair in _copies)
                if (pair.Key == null) orphans.Add(pair.Key);
            foreach (Mesh key in orphans)
            {
                Mesh copy = _copies[key].Copy;
                _copies.Remove(key);
                if (copy == null) continue;
                if (Application.isPlaying) Object.Destroy(copy);
                else Object.DestroyImmediate(copy);
            }
        }

        internal void Restore()
        {
            foreach (var entry in _applied)
                if (entry.Renderer != null && entry.Renderer.sharedMesh == entry.Copy)
                    entry.Renderer.sharedMesh = entry.Original;
            _applied.Clear();
            RewrittenVertexCount = 0;
        }

        // 한쪽 발의 신발 정점을 모아 띠 폭을 재고, 기준보다 넓을 때만 정규화 정보를 남김.
        private static void AddSideIfWide(Animator animator, SkinnedMeshRenderer[] renderers,
            HumanBodyBones footBone, HumanBodyBones toesBone, List<Side> sides)
        {
            Transform foot = animator.GetBoneTransform(footBone), toes = animator.GetBoneTransform(toesBone);
            if (foot == null || toes == null || !toes.IsChildOf(foot)) return;
            var side = new Side { Foot = foot, Toes = toes, Up = animator.transform.up };
            var worlds = new List<Vector3>();
            var shares = new List<float>();
            foreach (SkinnedMeshRenderer renderer in renderers)
                CollectShoeVertices(renderer, side, worlds, shares);
            if (worlds.Count == 0 || !TryNormalize(side, worlds)) return;
            var progress = new List<float>(worlds.Count);
            foreach (Vector3 world in worlds) progress.Add(side.Progress(world));
            HumanoidShoeFlexProfile.Band band = HumanoidShoeFlexProfile.MeasureBand(progress, shares);
            if (!HumanoidShoeFlexProfile.NeedsRewrite(band)) return;
            side.Center = HumanoidShoeFlexProfile.MeasureCenter(progress, shares);
            if (float.IsNaN(side.Center)) return;
            sides.Add(side);
        }

        private static bool TryNormalize(Side side, List<Vector3> worlds)
        {
            float back = float.PositiveInfinity, front = float.NegativeInfinity;
            foreach (Vector3 world in worlds)
            {
                float along = Vector3.Dot(world - side.Origin, side.Forward);
                back = Mathf.Min(back, along); front = Mathf.Max(front, along);
            }
            side.Back = back; side.Length = front - back;
            if (side.Length <= 0.000001f) return false;
            float low = float.PositiveInfinity, high = float.NegativeInfinity;
            foreach (Vector3 world in worlds)
            {
                if (side.Progress(world) <= HeightSampleProgress) continue;
                float height = Vector3.Dot(world, side.Up);
                low = Mathf.Min(low, height); high = Mathf.Max(high, height);
            }
            side.Low = low; side.Height = high - low;
            return side.Height > 0.000001f;
        }

        // 바인드 포즈 기준 신발 정점의 월드 위치와 발가락 비율을 모음. 발 방향 기준도 이때 정함.
        private static void CollectShoeVertices(SkinnedMeshRenderer renderer, Side side, List<Vector3> worlds, List<float> shares)
        {
            Mesh mesh = renderer != null ? renderer.sharedMesh : null;
            if (!CanRead(mesh) || !TryResolveBinding(renderer, mesh, side, out Matrix4x4 meshToWorld)) return;
            Transform[] bones = renderer.bones;
            Vector3[] vertices = mesh.vertices;
            byte[] counts = mesh.GetBonesPerVertex().ToArray();
            BoneWeight1[] weights = mesh.GetAllBoneWeights().ToArray();
            int offset = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                SplitShare(bones, weights, offset, counts[i], side, out float total, out float toe);
                offset += counts[i];
                if (total < MinimumFootWeight) continue;
                worlds.Add(meshToWorld.MultiplyPoint3x4(vertices[i]));
                shares.Add(toe / total);
            }
        }

        private static bool TryResolveBinding(SkinnedMeshRenderer renderer, Mesh mesh, Side side, out Matrix4x4 meshToWorld)
        {
            meshToWorld = renderer.transform.localToWorldMatrix;
            Transform[] bones = renderer.bones;
            Matrix4x4[] bindposes = mesh.bindposes;
            int footIndex = System.Array.IndexOf(bones, side.Foot), toesIndex = System.Array.IndexOf(bones, side.Toes);
            if (footIndex < 0 || toesIndex < 0 || bindposes.Length != bones.Length) return false;
            if (side.Forward != Vector3.zero) return true;
            Vector3 footBind = meshToWorld.MultiplyPoint3x4(bindposes[footIndex].inverse.GetColumn(3));
            Vector3 toesBind = meshToWorld.MultiplyPoint3x4(bindposes[toesIndex].inverse.GetColumn(3));
            Vector3 forward = Vector3.ProjectOnPlane(toesBind - footBind, side.Up);
            if (forward.sqrMagnitude < 0.00000001f) return false;
            side.Forward = forward.normalized;
            side.Origin = footBind;
            return true;
        }

        // 정점 영향 중 이 발(발가락 제외)과 발가락 이하 본의 가중치 합을 구함.
        private static void SplitShare(Transform[] bones, BoneWeight1[] weights, int offset, int count, Side side,
            out float total, out float toe)
        {
            total = 0f; toe = 0f;
            for (int k = offset; k < offset + count; k++)
            {
                int kind = Classify(bones, weights[k].boneIndex, side);
                if (kind == 0) continue;
                total += weights[k].weight;
                if (kind == 2) toe += weights[k].weight;
            }
        }

        // 0 = 다른 본, 1 = 발(발가락 제외), 2 = 발가락 이하.
        private static int Classify(Transform[] bones, int index, Side side)
        {
            if (index < 0 || index >= bones.Length || bones[index] == null) return 0;
            Transform bone = bones[index];
            if (bone == side.Toes || bone.IsChildOf(side.Toes)) return 2;
            return bone == side.Foot || bone.IsChildOf(side.Foot) ? 1 : 0;
        }

        // 발 계열 합과 다른 본 영향은 그대로 두고 발↔발가락 비율만 바꾼 메시 사본. 바뀐 정점이 없으면 null.
        private static Mesh TryCreateRewrittenCopy(SkinnedMeshRenderer renderer, Mesh original, List<Side> sides, out int rewritten)
        {
            rewritten = 0;
            Transform[] bones = renderer.bones;
            int[] footIndex = sides.ConvertAll(side => System.Array.IndexOf(bones, side.Foot)).ToArray();
            int[] toesIndex = sides.ConvertAll(side => System.Array.IndexOf(bones, side.Toes)).ToArray();
            Matrix4x4 meshToWorld = renderer.transform.localToWorldMatrix;
            Vector3[] vertices = original.vertices;
            byte[] counts = original.GetBonesPerVertex().ToArray();
            BoneWeight1[] weights = original.GetAllBoneWeights().ToArray();
            var newCounts = new byte[counts.Length];
            var newWeights = new List<BoneWeight1>(weights.Length + 16);
            var influences = new List<BoneWeight1>(8);
            int offset = 0;
            for (int i = 0; i < counts.Length; i++)
            {
                influences.Clear();
                for (int k = offset; k < offset + counts[i]; k++) influences.Add(weights[k]);
                offset += counts[i];
                Vector3 world = meshToWorld.MultiplyPoint3x4(vertices[i]);
                for (int s = 0; s < sides.Count; s++)
                {
                    bool hasBones = footIndex[s] >= 0 && toesIndex[s] >= 0;
                    if (hasBones && TryRewriteVertex(bones, influences, sides[s], world, footIndex[s], toesIndex[s])) { rewritten++; break; }
                }
                newCounts[i] = (byte)influences.Count;
                newWeights.AddRange(influences);
            }
            return rewritten == 0 ? null : CreateCopy(original, newCounts, newWeights);
        }

        private static Mesh CreateCopy(Mesh original, byte[] counts, List<BoneWeight1> weights)
        {
            Mesh copy = Object.Instantiate(original);
            copy.name = original.name + "_ShoeFlex";
            // 편집 모드에서 교체된 채 씬을 저장해도 사본이 씬에 들어가지 않게 함.
            copy.hideFlags = HideFlags.DontSave;
            using (var nativeCounts = new NativeArray<byte>(counts, Allocator.Temp))
            using (var nativeWeights = new NativeArray<BoneWeight1>(weights.ToArray(), Allocator.Temp))
                copy.SetBoneWeights(nativeCounts, nativeWeights);
            return copy;
        }

        private static bool TryRewriteVertex(Transform[] bones, List<BoneWeight1> influences, Side side, Vector3 world,
            int footIndex, int toesIndex)
        {
            float total = 0f, toe = 0f;
            foreach (BoneWeight1 weight in influences)
            {
                int kind = Classify(bones, weight.boneIndex, side);
                if (kind == 0) continue;
                total += weight.weight;
                if (kind == 2) toe += weight.weight;
            }
            if (total < MinimumFootWeight) return false;
            float progress = side.Progress(world);
            float share = toe / total;
            if (!HumanoidShoeFlexProfile.ShouldRewrite(share, progress, side.Center)) return false;
            float newShare = HumanoidShoeFlexProfile.ResolveToeShare(progress, side.NormalizedHeight(world), side.Center);
            if (Mathf.Abs(newShare - share) < MinimumShareChange) return false;
            ScaleFootToeInfluences(bones, influences, side, total, share, newShare, footIndex, toesIndex);
            // Unity는 정점별 영향이 가중치 내림차순이어야 함.
            influences.Sort((a, b) => b.weight.CompareTo(a.weight));
            return true;
        }

        // 발·발가락 쪽 영향은 각자 비율대로 늘리거나 줄여 보조 본 영향과 영향 개수를 보존함.
        // 한쪽 영향이 원래 없으면 그쪽 대표 본(발 또는 발가락)에 새 영향을 1개 더함.
        private static void ScaleFootToeInfluences(Transform[] bones, List<BoneWeight1> influences, Side side,
            float total, float share, float newShare, int footIndex, int toesIndex)
        {
            float footScale = share < 0.999f ? (1f - newShare) / (1f - share) : 0f;
            float toeScale = share > 0.001f ? newShare / share : 0f;
            for (int k = 0; k < influences.Count; k++)
            {
                int kind = Classify(bones, influences[k].boneIndex, side);
                if (kind == 0) continue;
                float scale = kind == 2 ? toeScale : footScale;
                influences[k] = new BoneWeight1 { boneIndex = influences[k].boneIndex, weight = influences[k].weight * scale };
            }
            if (share >= 0.999f && newShare < 1f) influences.Add(new BoneWeight1 { boneIndex = footIndex, weight = total * (1f - newShare) });
            if (share <= 0.001f && newShare > 0f) influences.Add(new BoneWeight1 { boneIndex = toesIndex, weight = total * newShare });
            influences.RemoveAll(weight => weight.weight <= 0f);
        }

        // 빌드에서 Read/Write가 꺼진 메시는 읽을 수 없어 건너뜀(Editor는 읽기 가능).
        private static bool CanRead(Mesh mesh) => mesh != null && (mesh.isReadable || Application.isEditor);
    }
}
