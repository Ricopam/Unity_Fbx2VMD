using System;
using System.Collections.Generic;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 발끝 속도와 바닥 기준 높이만으로 프레임별 접지 여부를 판정함. 사람이 붙인 표식은 입력으로 쓰지 않음.
    /// 입력은 원본 뼈대의 발끝(원본 모델이 있을 때) 또는 대상 자세의 발끝·밑창이며, 체형 배율도 같은 쪽 것을 넘김.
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
        // 바닥에 놓인 발끝이 보정 전 자세에서 0.27~0.45m/s로 흐르면(YYB/satisfaction_2 f4498~4506·f4844~4850) 접지가 몇 프레임씩
        // 켜졌다 꺼져 발이 잡혔다 미끄러지기를 반복하므로, 이미 접지인 구간의 앞뒤로는 이 속도까지 접지를 이어 붙임.
        // ponytail: 접지에 이어지는 느린 발 끌기(이 속도 미만, 밑창이 접지 높이 안)도 붙잡힘. 의도된 끌기가 막히는 클립이 나오면 값을 낮춤.
        internal const float SlideSpeedLimitPerBodyScale = 0.5f;
        // 한쪽으로 이어 붙이는 미끄럼의 누적 이동 거리 상한. 실측 구간(7~9프레임, 30~70mm)은 덮고, 더 긴 발 끌기는 원본대로 움직이게 둠.
        // 상한이 없으면 0.4m/s 끌기 1초가 통째로 고정돼 이동량이 275mm까지 쌓임. 접지 사이 틈은 양쪽에서 이어 붙어 이 값의 두 배까지 메워짐.
        internal const float SlideDistanceLimitPerBodyScale = 0.1f;
        // 한두 프레임짜리 켜짐·꺼짐을 지우는 다수결 창(60fps 기준 5프레임).
        internal const int VoteWindowFrames = 5;
        // 원본 뼈대에는 밑창 메시가 없어, 클립에서 양 발끝이 가장 낮게 머문 높이(아래쪽 2%)를 원본 바닥으로 봄.
        // 최저값 대신 분위를 써서 한두 프레임 관통·튐에 바닥이 끌려 내려가지 않게 함.
        // ponytail: 발이 클립의 2%도 바닥에 닿지 않는 모션(매달리기·수영)은 바닥을 높게 잡음.
        // 그런 클립이 나오면 원본 아바타 기준 자세의 발끝 높이를 바닥으로 씀.
        internal const float SourceFloorPercentile = 0.02f;

        /// <summary>양 발끝 높이 궤적에서 원본 바닥 높이를 구함.</summary>
        internal static float ResolveSourceFloorHeight(IReadOnlyList<float> leftHeights, IReadOnlyList<float> rightHeights)
        {
            if (leftHeights == null || rightHeights == null) throw new ArgumentNullException(nameof(leftHeights));
            var sorted = new List<float>(leftHeights.Count + rightHeights.Count);
            sorted.AddRange(leftHeights);
            sorted.AddRange(rightHeights);
            if (sorted.Count == 0) throw new ArgumentException("발끝 높이가 비어 있습니다.");
            sorted.Sort();
            return sorted[(int)(sorted.Count * SourceFloorPercentile)];
        }

        internal static bool[] Label(IReadOnlyList<Vector3> toes, IReadOnlyList<float> soleHeights,
            float frameRate, float bodyScale) => Label(toes, soleHeights, frameRate, bodyScale, out _);

        /// <summary>isArrival은 접지 앞쪽으로 이어 붙인 프레임. 이 프레임만 도착 높이 상한까지 바닥에 맞출 대상임.</summary>
        internal static bool[] Label(IReadOnlyList<Vector3> toes, IReadOnlyList<float> soleHeights,
            float frameRate, float bodyScale, out bool[] isArrival)
        {
            if (toes == null || soleHeights == null) throw new ArgumentNullException(nameof(toes));
            if (toes.Count != soleHeights.Count) throw new ArgumentException("발끝과 밑창 높이의 프레임 수가 다릅니다.");
            if (frameRate <= 0f || bodyScale <= 0f) throw new ArgumentOutOfRangeException(nameof(frameRate));
            bool[] raw = new bool[toes.Count], isStillNearFloor = new bool[toes.Count], isSlowOnFloor = new bool[toes.Count];
            float speedLimit = SpeedLimitPerBodyScale * bodyScale, heightLimit = HeightLimitPerBodyScale * bodyScale;
            float arrivalHeightLimit = ArrivalHeightLimitPerBodyScale * bodyScale;
            float slideSpeedLimit = SlideSpeedLimitPerBodyScale * bodyScale;
            for (int frame = 0; frame < raw.Length; frame++)
            {
                // 첫 프레임은 이전 프레임이 없어 다음 프레임과의 속도를 씀.
                int previous = frame > 0 ? frame - 1 : Math.Min(1, raw.Length - 1);
                float speed = Vector3.Distance(toes[frame], toes[previous]) * frameRate;
                bool isStill = speed < speedLimit;
                isSlowOnFloor[frame] = speed < slideSpeedLimit && soleHeights[frame] < heightLimit;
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
            ExtendOverSlowSlide(contact, MajorityVote(isSlowOnFloor), toes, SlideDistanceLimitPerBodyScale * bodyScale);
            return contact;
        }

        // 접지 구간에 맞닿은 느린 미끄럼 프레임을 앞뒤 양쪽으로 이어 붙임. 접지가 한 번도 없는 미끄럼은 그대로 둠.
        private static void ExtendOverSlowSlide(bool[] contact, bool[] isSlowOnFloor, IReadOnlyList<Vector3> toes,
            float distanceLimit)
        {
            ExtendOneWay(contact, isSlowOnFloor, toes, distanceLimit, 1);
            ExtendOneWay(contact, isSlowOnFloor, toes, distanceLimit, -1);
        }

        // direction 1이면 접지 뒤쪽(시간 순서), -1이면 앞쪽으로 이어 붙임. 이어 붙인 프레임의 발끝 이동 거리가 상한을 넘으면 거기서 멈춤.
        private static void ExtendOneWay(bool[] contact, bool[] isSlowOnFloor, IReadOnlyList<Vector3> toes,
            float distanceLimit, int direction)
        {
            float travel = 0f;
            int first = direction > 0 ? 1 : contact.Length - 2;
            for (int frame = first; frame >= 0 && frame < contact.Length; frame += direction)
            {
                int neighbor = frame - direction;
                travel = contact[frame] ? 0f : travel + Vector3.Distance(toes[frame], toes[neighbor]);
                bool isAttached = !contact[frame] && contact[neighbor] && isSlowOnFloor[frame] && travel <= distanceLimit;
                contact[frame] |= isAttached;
                // 이어 붙이지 못한 프레임에서 끊겼으므로 다음 접지 구간은 거리를 처음부터 셈.
                if (!contact[frame]) travel = 0f;
            }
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
