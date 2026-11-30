using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// 접지 지지 가중치(x=뒤꿈치, y=앞꿈치)가 바뀌는 순간 발 회전 보정이 한 프레임에 켜지거나 꺼지지 않도록 세기를 연속으로 정함.
    /// </summary>
    internal static class HumanoidSupportBlendWeights
    {
        // 뒤꿈치가 남아 있는 만큼 앞꿈치 단독 발끝 상한을 덜어, 뒤꿈치 해제 순간 회전이 한 프레임에 켜지지 않게 함.
        internal static float ResolveToeClampWeight(Vector2 activeWeights) =>
            activeWeights.y * (1f - activeWeights.x);

        // 지지 쪽 가중치가 0으로 줄 때 거의 평평한 자세의 보조 가중치로 끊김 없이 넘어감.
        // 더한 혼합은 해제 중 발을 평평하게 더 누르므로 큰 쪽만 써서 기존 감소 램프에서 덜 벗어남.
        internal static float BlendSurfaceWeight(float primary, float fallback) =>
            Mathf.Max(primary, fallback);
    }
}
