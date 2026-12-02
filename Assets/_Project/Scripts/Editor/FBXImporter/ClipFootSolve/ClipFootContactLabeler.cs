using System;
using System.Collections.Generic;
using UnityEngine;

namespace Fbx2Vmd.FBXImporter
{
    /// <summary>
    /// 발끝 속도와 밑창 높이만으로 프레임별 접지 여부를 판정함. 사람이 붙인 표식은 입력으로 쓰지 않음.
    /// </summary>
    internal static class ClipFootContactLabeler
    {
        // 모션캡처 접지 판정에 쓰이는 발끝 속도 0.1~0.5 m/s 범위의 중간값. 사람 크기(humanScale 1) 기준이라 체형 배율을 곱함.
        internal const float SpeedLimitPerBodyScale = 0.25f;
        // 멈춰 있지만 공중에 든 발을 접지로 보지 않기 위한 밑창 높이 상한.
        internal const float HeightLimitPerBodyScale = 0.05f;
        // 한두 프레임짜리 켜짐·꺼짐을 지우는 다수결 창(60fps 기준 5프레임).
        internal const int VoteWindowFrames = 5;

        internal static bool[] Label(IReadOnlyList<Vector3> toes, IReadOnlyList<float> soleHeights,
            float frameRate, float bodyScale)
        {
            if (toes == null || soleHeights == null) throw new ArgumentNullException(nameof(toes));
            if (toes.Count != soleHeights.Count) throw new ArgumentException("발끝과 밑창 높이의 프레임 수가 다릅니다.");
            if (frameRate <= 0f || bodyScale <= 0f) throw new ArgumentOutOfRangeException(nameof(frameRate));
            var raw = new bool[toes.Count];
            float speedLimit = SpeedLimitPerBodyScale * bodyScale, heightLimit = HeightLimitPerBodyScale * bodyScale;
            for (int frame = 0; frame < raw.Length; frame++)
            {
                // 첫 프레임은 이전 프레임이 없어 다음 프레임과의 속도를 씀.
                int previous = frame > 0 ? frame - 1 : Math.Min(1, raw.Length - 1);
                float speed = Vector3.Distance(toes[frame], toes[previous]) * frameRate;
                raw[frame] = speed < speedLimit && soleHeights[frame] < heightLimit;
            }
            return MajorityVote(raw);
        }

        private static bool[] MajorityVote(bool[] raw)
        {
            var voted = new bool[raw.Length];
            int half = VoteWindowFrames / 2;
            for (int frame = 0; frame < raw.Length; frame++)
            {
                int start = Math.Max(0, frame - half), end = Math.Min(raw.Length - 1, frame + half), votes = 0;
                for (int neighbor = start; neighbor <= end; neighbor++)
                    if (raw[neighbor]) votes++;
                voted[frame] = votes * 2 > end - start + 1;
            }
            return voted;
        }
    }
}
