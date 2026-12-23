using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    /// <summary>
    /// 원래 자세와 첫 프레임 자세를 따로 정한 사람형 FBX를 글자 형식으로 만듦.
    /// 로컬 모션·캐릭터 파일이 없는 환경에서도 실제 Unity 가져오기를 확인하기 위함.
    /// </summary>
    internal static class TestMotionFbx
    {
        private const float FirstFrameHipsHeight = 100f;
        private const long OneSecond = 46186158000;

        private static readonly string[] ObjectTypes =
        {
            "Model", "AnimationStack", "AnimationLayer", "AnimationCurveNode", "AnimationCurve"
        };

        // 마디 이름·부모·부모에서 떨어진 위치(cm). FBX에서는 사람의 왼쪽이 +X임.
        private static readonly (string Name, string Parent, Vector3 Offset)[] Bones = ListBones().ToArray();

        /// <summary>원래 자세가 T자세인 모션 파일을 만듦.</summary>
        /// <param name="hipsHeight">원래 자세에 저장할 골반 높이(cm). 첫 프레임의 골반 높이는 항상 100cm임.</param>
        /// <param name="firstFrame">첫 프레임에서 T자세와 달라지는 마디의 회전(도).</param>
        internal static void Write(string path, float hipsHeight, params (string Bone, Vector3 Degrees)[] firstFrame)
        {
            WriteFile(path, hipsHeight, originalPose: new (string, Vector3)[0], firstFrame);
        }

        /// <summary>동작 없이 원래 자세만 있는 파일을 만듦.</summary>
        /// <param name="originalPose">원래 자세에서 T자세와 달라지는 마디의 회전(도).</param>
        internal static void WriteWithoutMotion(string path, float hipsHeight, params (string Bone, Vector3 Degrees)[] originalPose)
        {
            WriteFile(path, hipsHeight, originalPose, firstFrame: null);
        }

        private static void WriteFile(string path, float hipsHeight,
            (string Bone, Vector3 Degrees)[] originalPose, (string Bone, Vector3 Degrees)[] firstFrame)
        {
            bool hasMotion = firstFrame != null;
            var objects = new StringBuilder();
            var links = new StringBuilder();
            for (int i = 0; i < Bones.Length; i++)
            {
                (string name, string parent, Vector3 offset) = Bones[i];
                bool isHips = name == "Hips";
                int parentId = parent == null ? 0 : ModelId(System.Array.FindIndex(Bones, bone => bone.Name == parent));
                objects.Append($"Model: {ModelId(i)}, \"Model::{name}\", \"LimbNode\" {{\n Version: 232\n Properties70: {{\n" +
                    $" P: \"Lcl Translation\", \"Lcl Translation\", \"\", \"A\",{Text(isHips ? Vector3.up * hipsHeight : offset)}\n" +
                    $" P: \"Lcl Rotation\", \"Lcl Rotation\", \"\", \"A\",{Text(FindTurn(originalPose, name))}\n }}\n }}\n");
                links.Append($"C: \"OO\",{ModelId(i)},{parentId}\n");
                if (!hasMotion)
                    continue;

                AppendCurves(objects, links, i, 0, "T", "Lcl Translation", isHips ? Vector3.up * FirstFrameHipsHeight : offset);
                AppendCurves(objects, links, i, 1, "R", "Lcl Rotation", FindTurn(firstFrame, name));
            }

            if (hasMotion)
            {
                objects.Append($"AnimationStack: 1, \"AnimStack::Take 001\", \"\" {{\n Properties70: {{\n" +
                    $" P: \"LocalStop\", \"KTime\", \"Time\", \"\",{OneSecond}\n P: \"ReferenceStop\", \"KTime\", \"Time\", \"\",{OneSecond}\n }}\n }}\n" +
                    "AnimationLayer: 2, \"AnimLayer::BaseLayer\", \"\" {\n }\n");
                links.Append("C: \"OO\",2,1\n");
            }

            // 개체 종류 목록이 없으면 Unity가 마디를 하나도 읽지 않음.
            string definitions = string.Concat(ObjectTypes.Take(hasMotion ? ObjectTypes.Length : 1).Select(type => $"ObjectType: \"{type}\" {{\n Count: 1\n }}\n"));
            File.WriteAllText(path,
                "; FBX 7.4.0 project file\nFBXHeaderExtension: {\n FBXHeaderVersion: 1003\n FBXVersion: 7400\n }\n" +
                "GlobalSettings: {\n Version: 1000\n Properties70: {\n P: \"UpAxis\", \"int\", \"Integer\", \"\",1\n" +
                " P: \"UpAxisSign\", \"int\", \"Integer\", \"\",1\n P: \"FrontAxis\", \"int\", \"Integer\", \"\",2\n" +
                " P: \"FrontAxisSign\", \"int\", \"Integer\", \"\",1\n P: \"CoordAxis\", \"int\", \"Integer\", \"\",0\n" +
                " P: \"CoordAxisSign\", \"int\", \"Integer\", \"\",1\n P: \"UnitScaleFactor\", \"double\", \"Number\", \"\",1\n" +
                " P: \"TimeMode\", \"enum\", \"\", \"\",6\n }\n }\n" +
                $"Definitions: {{\n Version: 100\n{definitions} }}\n" +
                $"Objects: {{\n{objects}}}\nConnections: {{\n{links}}}\n");
        }

        // 1초 동안 같은 자세를 유지하는 곡선. 움직임이 아니라 첫 프레임 자세만 필요함.
        private static void AppendCurves(
            StringBuilder objects, StringBuilder links, int boneIndex, int channel, string label, string property, Vector3 value)
        {
            int node = 100000 + boneIndex * 100 + channel * 10;
            objects.Append($"AnimationCurveNode: {node}, \"AnimCurveNode::{label}\", \"\" {{\n Properties70: {{\n" +
                $" P: \"d|X\", \"Number\", \"\", \"A\",{Text(value.x)}\n P: \"d|Y\", \"Number\", \"\", \"A\",{Text(value.y)}\n" +
                $" P: \"d|Z\", \"Number\", \"\", \"A\",{Text(value.z)}\n }}\n }}\n");
            links.Append($"C: \"OO\",{node},2\nC: \"OP\",{node},{ModelId(boneIndex)}, \"{property}\"\n");
            for (int axis = 0; axis < 3; axis++)
            {
                int curve = node + 1 + axis;
                string number = Text(value[axis]);
                objects.Append($"AnimationCurve: {curve}, \"AnimCurve::\", \"\" {{\n Default: {number}\n KeyVer: 4008\n" +
                    $" KeyTime: *2 {{\n a: 0,{OneSecond}\n }}\n KeyValueFloat: *2 {{\n a: {number},{number}\n }}\n" +
                    " KeyAttrFlags: *1 {\n a: 24836\n }\n KeyAttrDataFloat: *4 {\n a: 0,0,0,0\n }\n KeyAttrRefCount: *1 {\n a: 2\n }\n }\n");
                links.Append($"C: \"OP\",{curve},{node}, \"d|{"XYZ"[axis]}\"\n");
            }
        }

        private static IEnumerable<(string, string, Vector3)> ListBones()
        {
            // 최상위 마디가 골반이면 Unity가 파일 이름의 최상위 오브젝트로 합쳐 본 이름이 사라짐.
            yield return ("Motion", null, Vector3.zero);
            yield return ("Hips", "Motion", Vector3.zero);
            yield return ("Spine", "Hips", new Vector3(0f, 10f, 0f));
            yield return ("Chest", "Spine", new Vector3(0f, 15f, 0f));
            yield return ("Neck", "Chest", new Vector3(0f, 25f, 0f));
            yield return ("Head", "Neck", new Vector3(0f, 10f, 0f));
            foreach ((string side, float sign) in new[] { ("Left", 1f), ("Right", -1f) })
            {
                yield return (side + "UpperArm", "Chest", new Vector3(sign * 15f, 20f, 0f));
                yield return (side + "LowerArm", side + "UpperArm", new Vector3(sign * 28f, 0f, 0f));
                yield return (side + "Hand", side + "LowerArm", new Vector3(sign * 25f, 0f, 0f));
                yield return (side + "UpperLeg", "Hips", new Vector3(sign * 9f, -5f, 0f));
                yield return (side + "LowerLeg", side + "UpperLeg", new Vector3(0f, -42f, 0f));
                yield return (side + "Foot", side + "LowerLeg", new Vector3(0f, -40f, 0f));
            }
        }

        private static Vector3 FindTurn((string Bone, Vector3 Degrees)[] pose, string name) =>
            pose.FirstOrDefault(turn => turn.Bone == name).Degrees;
        private static int ModelId(int boneIndex) => 1000 + boneIndex;
        private static string Text(float value) => value.ToString(CultureInfo.InvariantCulture);
        private static string Text(Vector3 value) => $"{Text(value.x)},{Text(value.y)},{Text(value.z)}";
    }
}
