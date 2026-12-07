namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// 마지막으로 평가한 프레임의 하체 접지 보정 상태.
    /// </summary>
    internal enum HumanoidFootGroundingStatus
    {
        // 하체 보정을 끔.
        Disabled,
        // 하체 보정을 켰지만 발 계획이 없어 보정하지 않음(준비 전·준비 실패).
        Unavailable,
        // 지면을 찾지 못해 보정하지 않음.
        NoGround,
        // 발 계획을 적용함.
        Applied
    }
}
