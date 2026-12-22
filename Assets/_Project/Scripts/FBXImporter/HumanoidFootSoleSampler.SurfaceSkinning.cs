using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    // 발 정점만 CPU 선형 블렌드 스키닝으로 계산해 몸 전체 BakeMesh를 피하는 표면 partial.
    // YYB 본체 메시는 정점이 11만 개라 굽기 1회가 약 1.15ms이며, 접지 평가는 프레임마다 여러 번 표본을 뜸.
    internal sealed partial class HumanoidFootSoleSampler
    {
        private sealed partial class Surface
        {
            // 굽기 결과와 CPU 계산의 허용 차이(m). 넘으면 이 표면은 굽기 경로로 고정함.
            private const float CpuSkinningTolerance = 0.00005f;
            // 이 횟수마다 한 번은 굽기로 다시 대조해 메시 내용 변화(천 시뮬레이션 등)를 잡음.
            private const int CpuSkinningRevalidationInterval = 120;

            private enum CpuSkinningState { Unvalidated, Enabled, Disabled }

            private Vector3[] _restPositions;
            private Matrix4x4[] _influenceBindposes;
            private Vector3[] _skinnedWorld;
            private Dictionary<int, int> _footSlots;
            private CpuSkinningState _cpuState;
            private int _samplesSinceValidation;
            private bool _hasCpuSample;

            // 메시가 바뀌면 정지 자세 정점·바인드포즈를 다시 읽고 처음부터 대조함.
            // 발 정점에 블렌드셰이프가 걸리면 가중치가 실행 중 바뀔 수 있어 CPU 계산을 쓰지 않음.
            private void ResetCpuSkinning(Mesh mesh, BoneWeight[] weights)
            {
                _hasCpuSample = false;
                _samplesSinceValidation = 0;
                _footSlots = new Dictionary<int, int>(_footVertices.Length);
                _restPositions = new Vector3[_footVertices.Length];
                _skinnedWorld = new Vector3[_footVertices.Length];
                _influenceBindposes = new Matrix4x4[_influenceBones.Length];
                Vector3[] vertices = mesh.vertices;
                Matrix4x4[] bindposes = mesh.bindposes;
                for (int i = 0; i < _footVertices.Length; i++)
                {
                    int vertex = _footVertices[i];
                    _footSlots[vertex] = i;
                    _restPositions[i] = vertices[vertex];
                    BoneWeight w = weights[vertex];
                    int slot = i * InfluencesPerVertex;
                    _influenceBindposes[slot] = BindposeOrIdentity(bindposes, w.boneIndex0);
                    _influenceBindposes[slot + 1] = BindposeOrIdentity(bindposes, w.boneIndex1);
                    _influenceBindposes[slot + 2] = BindposeOrIdentity(bindposes, w.boneIndex2);
                    _influenceBindposes[slot + 3] = BindposeOrIdentity(bindposes, w.boneIndex3);
                }
                _cpuState = HasFootBlendShape(mesh) ? CpuSkinningState.Disabled : CpuSkinningState.Unvalidated;
            }

            private static Matrix4x4 BindposeOrIdentity(Matrix4x4[] bindposes, int index) =>
                index >= 0 && index < bindposes.Length ? bindposes[index] : Matrix4x4.identity;

            private bool HasFootBlendShape(Mesh mesh)
            {
                if (mesh.blendShapeCount == 0)
                    return false;
                var deltas = new Vector3[mesh.vertexCount];
                for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                {
                    for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
                    {
                        mesh.GetBlendShapeFrameVertices(shape, frame, deltas, null, null);
                        foreach (int vertex in _footVertices)
                            if (deltas[vertex] != Vector3.zero)
                                return true;
                    }
                }
                return false;
            }

            // 검증된 표면은 주기 대조 차례가 아닐 때만 CPU 계산으로 표본을 채움.
            private bool TrySkinOnCpu()
            {
                _hasCpuSample = false;
                bool isDue = ++_samplesSinceValidation >= CpuSkinningRevalidationInterval;
                if (_cpuState != CpuSkinningState.Enabled || isDue)
                    return false;
                SkinFootVertices();
                _hasCpuSample = true;
                return true;
            }

            private void SkinFootVertices()
            {
                for (int i = 0; i < _footVertices.Length; i++)
                {
                    Vector3 world = Vector3.zero;
                    int slot = i * InfluencesPerVertex;
                    for (int k = 0; k < InfluencesPerVertex; k++)
                    {
                        float weight = _influenceWeights[slot + k];
                        Transform bone = _influenceBones[slot + k];
                        if (weight == 0f || bone == null)
                            continue;
                        Matrix4x4 skin = bone.localToWorldMatrix * _influenceBindposes[slot + k];
                        world += skin.MultiplyPoint3x4(_restPositions[i]) * weight;
                    }
                    _skinnedWorld[i] = world;
                }
            }

            // 방금 구운 결과와 CPU 계산을 모든 발 정점에서 비교해 사용 여부를 정함.
            // 통과하면 이 표본도 CPU 결과를 내보내, 대조 프레임에서만 굽기 값이 섞여 접점 정점 선택이 바뀌지 않게 함.
            private void ValidateCpuSkinning()
            {
                _samplesSinceValidation = 0;
                if (_cpuState == CpuSkinningState.Disabled)
                    return;
                SkinFootVertices();
                for (int i = 0; i < _footVertices.Length; i++)
                {
                    float error = Vector3.Distance(_skinnedWorld[i], GetBakedWorldPoint(_footVertices[i]));
                    if (!(error <= CpuSkinningTolerance))
                    {
                        _cpuState = CpuSkinningState.Disabled;
                        Debug.LogWarning($"[FootSoleSampler] {Renderer.name} 발 정점 CPU 스키닝 오차 {error * 1000f:F3}mm로 굽기 경로를 사용함.");
                        return;
                    }
                }
                _cpuState = CpuSkinningState.Enabled;
                _hasCpuSample = true;
            }
        }
    }
}
