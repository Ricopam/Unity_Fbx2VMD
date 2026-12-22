using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 측면 캡처와 같은 이름의 CSV에 양발 밑창 최저 높이와 바닥 간격을 기록함.
    /// </summary>
    internal static class SideContactCsvWriter
    {
        private const string Header = "groundY_m,leftSoleMinY_m,rightSoleMinY_m,leftGap_mm,rightGap_mm";
        private const float GroundY = 0f;
        private const float MillimetersPerMeter = 1000f;
        private const float MinimumFootWeight = 0.5f;

        public static void Write(Animator animator, string screenshotPath)
        {
            float leftY = MeasureSoleMinimumY(animator, animator.GetBoneTransform(HumanBodyBones.LeftFoot));
            float rightY = MeasureSoleMinimumY(animator, animator.GetBoneTransform(HumanBodyBones.RightFoot));
            string row = string.Join(",",
                Format(GroundY),
                Format(leftY),
                Format(rightY),
                Format((leftY - GroundY) * MillimetersPerMeter),
                Format((rightY - GroundY) * MillimetersPerMeter));

            string csvPath = Path.ChangeExtension(screenshotPath, ".csv");
            Directory.CreateDirectory(Path.GetDirectoryName(csvPath));
            File.WriteAllText(csvPath, Header + Environment.NewLine + row + Environment.NewLine, Encoding.UTF8);
        }

        private static float MeasureSoleMinimumY(Animator animator, Transform foot)
        {
            if (foot == null)
            {
                return float.NaN;
            }

            float minimum = float.PositiveInfinity;
            foreach (SkinnedMeshRenderer renderer in animator.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (renderer.sharedMesh != null)
                {
                    minimum = Mathf.Min(minimum, MeasureRendererMinimumY(renderer, foot));
                }
            }

            return float.IsPositiveInfinity(minimum) ? float.NaN : minimum;
        }

        private static float MeasureRendererMinimumY(SkinnedMeshRenderer renderer, Transform foot)
        {
            float minimum = float.PositiveInfinity;
            BoneWeight[] weights = renderer.sharedMesh.boneWeights;
            Transform[] bones = renderer.bones;
            var baked = new Mesh();
            try
            {
                renderer.BakeMesh(baked);
                Vector3[] vertices = baked.vertices;
                int count = Mathf.Min(weights.Length, vertices.Length);
                for (int i = 0; i < count; i++)
                {
                    if (SumFootWeight(bones, weights[i], foot) >= MinimumFootWeight)
                    {
                        minimum = Mathf.Min(minimum, renderer.transform.TransformPoint(vertices[i]).y);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(baked);
            }

            return minimum;
        }

        private static float SumFootWeight(Transform[] bones, BoneWeight weight, Transform foot)
        {
            return FootWeight(bones, weight.boneIndex0, weight.weight0, foot) +
                FootWeight(bones, weight.boneIndex1, weight.weight1, foot) +
                FootWeight(bones, weight.boneIndex2, weight.weight2, foot) +
                FootWeight(bones, weight.boneIndex3, weight.weight3, foot);
        }

        private static float FootWeight(Transform[] bones, int index, float weight, Transform foot)
        {
            bool belongsToFoot = index >= 0 && index < bones.Length && bones[index] != null &&
                bones[index].IsChildOf(foot);
            return belongsToFoot ? weight : 0f;
        }

        private static string Format(float value)
        {
            bool hasValue = !float.IsNaN(value) && !float.IsInfinity(value);
            return hasValue ? value.ToString("R", CultureInfo.InvariantCulture) : string.Empty;
        }
    }
}
