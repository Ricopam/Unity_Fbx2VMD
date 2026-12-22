namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 마지막으로 평가한 프레임의 하체 접지 보정 상태.
    /// </summary>
    internal enum HumanoidFootGroundingStatus
    {
        // 하체 보정을 끔.
        Disabled,
        // 하체 보정을 켰지만 아직 발 계획을 준비하지 않아 보정하지 않음(준비 전).
        Unavailable,
        // 발 계획 준비에 실패해 보정하지 않음(다리 본 누락·자세나 밑창 측정 실패).
        PreparationFailed,
        // 지면을 찾지 못해 보정하지 않음.
        NoGround,
        // 발 계획을 적용함.
        Applied
    }
}
