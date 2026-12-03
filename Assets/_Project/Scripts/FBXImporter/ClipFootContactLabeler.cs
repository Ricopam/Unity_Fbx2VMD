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
        // 뻗어 놓고 멈춘 발이 상한 바로 위에 떠 있다가 천천히 내려오면 접지가 늦게 시작돼 발이 뒤늦게 가라앉으므로,
        // 접지 구간의 앞쪽으로는 이 높이까지 멈춘 프레임을 접지에 넣음. 뒤에 접지가 이어지지 않는 떼는 쪽은 놓는 순간 튀므로 늘리지 않음.
        // ponytail: YYB/satisfaction_2 f4545~4612(원본 밑창 55~62mm, 배율 0.981)를 덮는 초기값이며 이어 붙이는 길이에는 상한이 없음.
        // 이 높이 아래에 일부러 든 채 멈춘 발이 붙잡히는 클립이 나오면 값을 낮추거나 길이 상한을 둠.
        internal const float ArrivalHeightLimitPerBodyScale = 0.08f;
        // 한두 프레임짜리 켜짐·꺼짐을 지우는 다수결 창(60fps 기준 5프레임).
        internal const int VoteWindowFrames = 5;

        internal static bool[] Label(IReadOnlyList<Vector3> toes, IReadOnlyList<float> soleHeights,
            float frameRate, float bodyScale) => Label(toes, soleHeights, frameRate, bodyScale, out _);

        /// <summary>isArrival은 접지 앞쪽으로 이어 붙인 프레임. 이 프레임만 도착 높이 상한까지 바닥에 맞출 대상임.</summary>
        internal static bool[] Label(IReadOnlyList<Vector3> toes, IReadOnlyList<float> soleHeights,
            float frameRate, float bodyScale, out bool[] isArrival)
        {
            if (toes == null || soleHeights == null) throw new ArgumentNullException(nameof(toes));
            if (toes.Count != soleHeights.Count) throw new ArgumentException("발끝과 밑창 높이의 프레임 수가 다릅니다.");
            if (frameRate <= 0f || bodyScale <= 0f) throw new ArgumentOutOfRangeException(nameof(frameRate));
            bool[] raw = new bool[toes.Count], isStillNearFloor = new bool[toes.Count];
            float speedLimit = SpeedLimitPerBodyScale * bodyScale, heightLimit = HeightLimitPerBodyScale * bodyScale;
            float arrivalHeightLimit = ArrivalHeightLimitPerBodyScale * bodyScale;
            for (int frame = 0; frame < raw.Length; frame++)
            {
                // 첫 프레임은 이전 프레임이 없어 다음 프레임과의 속도를 씀.
                int previous = frame > 0 ? frame - 1 : Math.Min(1, raw.Length - 1);
                bool isStill = Vector3.Distance(toes[frame], toes[previous]) * frameRate < speedLimit;
                raw[frame] = isStill && soleHeights[frame] < heightLimit;
                isStillNearFloor[frame] = isStill && soleHeights[frame] < arrivalHeightLimit;
            }
            // 도착 구간도 접지와 같은 다수결을 거쳐, 한두 프레임 튐에 이어 붙이기가 끊기지 않게 함.
            bool[] contact = MajorityVote(raw), isNearFloor = MajorityVote(isStillNearFloor);
            isArrival = new bool[contact.Length];
            // 뒤에서 앞으로 훑어, 접지 바로 앞의 멈춘 프레임을 발이 도착한 때까지 이어 붙임.
            for (int frame = contact.Length - 2; frame >= 0; frame--)
            {
                isArrival[frame] = !contact[frame] && contact[frame + 1] && isNearFloor[frame];
                contact[frame] |= isArrival[frame];
            }
            return contact;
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
