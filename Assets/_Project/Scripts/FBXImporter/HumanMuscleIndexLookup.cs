using System;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 표기가 조금 다른 근육 이름을 Humanoid 근육 번호로 찾음.
    /// </summary>
    internal static class HumanMuscleIndexLookup
    {
        internal static int Find(string muscleName)
        {
            if (string.IsNullOrEmpty(muscleName))
            {
                return -1;
            }

            string normalizedInput = Normalize(muscleName);
            for (int i = 0; i < HumanTrait.MuscleCount; i++)
            {
                string humanMuscleName = HumanTrait.MuscleName[i];
                if (string.Equals(humanMuscleName, muscleName, StringComparison.Ordinal) ||
                    string.Equals(Normalize(humanMuscleName), normalizedInput, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        // 손가락 근육은 "LeftHand.Thumb"와 "Left Thumb" 두 표기를 같은 이름으로 봄.
        private static string Normalize(string muscleName)
        {
            string normalized = muscleName
                .Replace(" ", "")
                .Replace(".", "")
                .Replace("-", "")
                .Replace("_", "")
                .ToLowerInvariant();
            foreach (string side in Sides)
            {
                foreach (string finger in Fingers)
                {
                    normalized = normalized.Replace(side + "hand" + finger, side + finger);
                }
            }

            return normalized;
        }

        private static readonly string[] Sides = { "left", "right" };
        private static readonly string[] Fingers = { "thumb", "index", "middle", "ring", "little" };
    }
}
