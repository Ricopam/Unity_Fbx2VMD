using System;
using System.Reflection;
using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidLegPoseSolverTests
    {
        [Test]
        public void Given_AdditionalBend_When_CalculatingDirection_Then_UsesCalibratedPlane()
        {
            Vector3 upper = Vector3.down * 0.5f;
            Vector3 lower = Quaternion.AngleAxis(3f, Vector3.right) * upper;
            Vector3 target = (upper + lower).normalized * 0.8f;
            Vector3 reference = Quaternion.AngleAxis(70f, target.normalized) * Vector3.right;
            object[] args = { upper, lower, target, reference, Vector3.zero, 0f };
            Assert.That(CalculateDirection(args), Is.True);
            Assert.That((float)args[5], Is.GreaterThan(0.9f));
            Assert.That(Vector3.Angle((Vector3)args[4], reference), Is.LessThan(8f));
            Assert.That(Mathf.Abs(Vector3.Dot(((Vector3)args[4]).normalized, target.normalized)), Is.LessThan(0.000001f));
        }

        [Test]
        public void Given_NoAdditionalBend_When_CalculatingDirection_Then_PreservesOriginalPlane()
        {
            Vector3 upper = Vector3.down * 0.5f;
            Vector3 lower = Quaternion.AngleAxis(40f, Vector3.right) * upper;
            Vector3 original = Vector3.Cross(upper, lower).normalized;
            foreach (float distanceScale in new[] { 1f, 1.02f })
            {
                object[] args = { upper, lower, (upper + lower) * distanceScale, original, Vector3.zero, 0f };
                Assert.That(CalculateDirection(args), Is.True);
                Assert.That((float)args[5], Is.EqualTo(0f).Within(0.000001f));
                Assert.That(Vector3.Distance((Vector3)args[4], original), Is.LessThan(0.000001f));
            }
        }

        [Test]
        public void Given_RotatedAndScaledLeg_When_CalculatingDirection_Then_PreservesRelativeResult()
        {
            Vector3 upper = Vector3.down * 0.5f;
            Vector3 lower = Quaternion.AngleAxis(5f, Vector3.right) * upper;
            Vector3 target = (upper + lower).normalized * 0.85f;
            Vector3 reference = Quaternion.AngleAxis(40f, target.normalized) * Vector3.right;
            object[] original = { upper, lower, target, reference, Vector3.zero, 0f };
            Assert.That(CalculateDirection(original), Is.True);
            Quaternion rotation = Quaternion.Euler(25f, 60f, -15f);
            object[] changed = { rotation * upper * 2.5f, rotation * lower * 2.5f,
                rotation * target * 2.5f, rotation * reference, Vector3.zero, 0f };
            Assert.That(CalculateDirection(changed), Is.True);
            Assert.That((float)changed[5], Is.EqualTo((float)original[5]).Within(0.000001f));
            Assert.That(Vector3.Distance((Vector3)changed[4], rotation * (Vector3)original[4]), Is.LessThan(0.000001f));
        }

        [Test]
        public void Given_StraightOrInvalidLeg_When_CalculatingDirection_Then_HandlesMissingPlaneExplicitly()
        {
            Vector3 upper = Vector3.down * 0.5f;
            object[] straight = { upper, upper, Vector3.down * 0.8f, Vector3.right, Vector3.zero, 0f };
            Assert.That(CalculateDirection(straight), Is.True);
            Assert.That((Vector3)straight[4], Is.EqualTo(Vector3.right));
            Assert.That((float)straight[5], Is.EqualTo(1f));
            foreach (Vector3 invalidTarget in new[] { Vector3.zero, Vector3.down * 2f, new Vector3(float.NaN, 0f, 0f) })
            {
                object[] invalid = { upper, upper, invalidTarget, Vector3.right, Vector3.one, 1f };
                Assert.That(CalculateDirection(invalid), Is.False);
                Assert.That((Vector3)invalid[4], Is.EqualTo(Vector3.zero));
                Assert.That((float)invalid[5], Is.EqualTo(0f));
            }
            Vector3 lower = Quaternion.AngleAxis(3f, Vector3.right) * upper;
            object[] lostPlane = { upper, lower, Vector3.right * 0.8f, Vector3.forward, Vector3.one, 1f };
            Assert.That(CalculateDirection(lostPlane), Is.False);
            Assert.That((Vector3)lostPlane[4], Is.EqualTo(Vector3.zero));
            Assert.That((float)lostPlane[5], Is.EqualTo(0f));
        }

        [Test]
        public void Given_ReversingBendPlane_When_CalculatingDirection_Then_KeepsCalibratedSideContinuously()
        {
            Vector3 upper = Vector3.down * 0.5f;
            Vector3 lower = Quaternion.AngleAxis(20f, Vector3.right) * upper;
            Vector3 axis = (upper + lower).normalized;
            foreach (float distanceScale in new[] { 1f, 0.95f })
            {
                Vector3 previous = Vector3.right;
                for (int angle = 0; angle <= 180; angle++)
                {
                    Quaternion rotation = Quaternion.AngleAxis(angle, axis);
                    object[] args = { rotation * upper, rotation * lower,
                        (upper + lower) * distanceScale, Vector3.right, Vector3.zero, 0f };
                    Assert.That(CalculateDirection(args), Is.True, $"굽힘 방향 {angle}도");
                    Vector3 normal = (Vector3)args[4];
                    Assert.That(Vector3.Dot(normal, Vector3.right), Is.GreaterThanOrEqualTo(0f));
                    Assert.That(Vector3.Angle(previous, normal), Is.LessThan(2f),
                        "반대 굽힘과 직교 경계에서 무릎 방향이 갑자기 바뀌면 안 됨");
                    Assert.That(Mathf.Abs(Vector3.Dot(normal, axis)), Is.LessThan(0.000001f));
                    previous = normal;
                }
            }
        }

        [Test]
        public void Given_StraightLegAtTarget_When_Solving_Then_PreservesPose()
        {
            var upper = new GameObject("직선 허벅지");
            var lower = new GameObject("직선 종아리");
            var foot = new GameObject("직선 발");
            try
            {
                lower.transform.SetParent(upper.transform, false);
                foot.transform.SetParent(lower.transform, false);
                lower.transform.localPosition = foot.transform.localPosition = Vector3.down * 0.5f;
                object[] direction = { Vector3.down * 0.5f, Vector3.down * 0.5f,
                    Vector3.down, Vector3.right, Vector3.zero, 0f };
                Assert.That(CalculateDirection(direction), Is.True);
                object[] args = { upper.transform, lower.transform, foot.transform,
                    Vector3.down, (Vector3)direction[4], 0f };
                Type type = typeof(FBXMotionPipeline).Assembly.GetType("FbxMotion.FBXImporter.HumanoidLegPoseSolver");
                Assert.That((bool)type.GetMethod("TrySolve", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, args), Is.True);
                Assert.That((float)args[5], Is.LessThan(0.000001f));
                Assert.That(lower.transform.position, Is.EqualTo(Vector3.down * 0.5f));
                Assert.That(foot.transform.position, Is.EqualTo(Vector3.down));
                Assert.That(lower.transform.localScale, Is.EqualTo(Vector3.one));
                Assert.That(foot.transform.localScale, Is.EqualTo(Vector3.one));
            }
            finally { UnityEngine.Object.DestroyImmediate(upper); }
        }

        private static bool CalculateDirection(object[] args)
        {
            Type type = typeof(FBXMotionPipeline).Assembly.GetType("FbxMotion.FBXImporter.HumanoidLegPoseSolver");
            MethodInfo method = type.GetMethod("TryCalculateBendNormal", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "추가 굽힘의 방향 증폭을 제어하는 계산 필요");
            return (bool)method.Invoke(null, args);
        }

        [TestCase(3.2f, 0.079f, false, 1f, false, 0f)]
        [TestCase(30f, 0.03f, true, 1f, false, 0f)]
        [TestCase(30f, 0.03f, true, 2.5f, true, 0f)]
        [TestCase(30f, 0f, true, 1f, false, 0.3f)]
        public void Given_SubDegreeResidual_When_Solving_Then_ReachesTargetWithoutStretch(
            float kneeAngle, float targetAngle, bool rotateWholeLeg, float scale, bool isRotated, float planeAngle)
        {
            var upper = new GameObject("허벅지");
            var lower = new GameObject("종아리");
            var foot = new GameObject("발");
            try
            {
                lower.transform.SetParent(upper.transform, false);
                foot.transform.SetParent(lower.transform, false);
                Quaternion originalRotation = isRotated ? Quaternion.Euler(25f, 60f, -15f) : Quaternion.identity;
                upper.transform.rotation = originalRotation;
                upper.transform.localScale = Vector3.one * scale;
                lower.transform.localPosition = new Vector3(0f, -0.445f, 0f);
                foot.transform.localPosition = Quaternion.Euler(kneeAngle, 0f, 0f) * new Vector3(0f, -0.445f, 0f);
                Vector3 originalLower = lower.transform.localPosition;
                Vector3 originalFoot = foot.transform.localPosition;
                Vector3 direction = foot.transform.position - lower.transform.position;
                Vector3 pivot = rotateWholeLeg ? upper.transform.position : lower.transform.position;
                Vector3 target = pivot + Quaternion.AngleAxis(targetAngle, upper.transform.right) *
                    (foot.transform.position - pivot);
                Vector3 bend = Vector3.Cross(lower.transform.position - upper.transform.position, direction);
                bend = Quaternion.AngleAxis(planeAngle, target - upper.transform.position) * bend;
                RootMotion.FinalIK.IKSolverTrigonometric.Solve(upper.transform, lower.transform,
                    foot.transform, target, bend, 1f);
                if (targetAngle > 0f)
                    Assert.That(Vector3.Distance(foot.transform.position, target), Is.GreaterThan(0.0001f),
                        "기존 계산에서 미세 회전 누락이 재현되어야 함");
                else
                    Assert.That(Vector3.Distance(foot.transform.position, target), Is.LessThan(0.000001f * scale),
                        "이미 도달한 목표를 굽힘 평면 보완으로 놓치지 않아야 함");
                upper.transform.localRotation = originalRotation;
                lower.transform.localRotation = Quaternion.identity;
                Type type = typeof(FBXMotionPipeline).Assembly.GetType("FbxMotion.FBXImporter.HumanoidLegPoseSolver");
                Assert.That(type, Is.Not.Null, "미세 회전 누락을 보완하는 다리 계산 필요");
                object[] args = { upper.transform, lower.transform, foot.transform, target, bend, 0f };
                bool success = (bool)type.GetMethod("TrySolve", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
                Assert.That(success, Is.True);
                Assert.That((float)args[5], Is.LessThan(0.000001f * scale));
                Assert.That(Vector3.Distance(foot.transform.position, target), Is.LessThan(0.000001f * scale));
                Assert.That(lower.transform.localPosition, Is.EqualTo(originalLower));
                Assert.That(foot.transform.localPosition, Is.EqualTo(originalFoot));
                Assert.That(lower.transform.localScale, Is.EqualTo(Vector3.one));
                Assert.That(foot.transform.localScale, Is.EqualTo(Vector3.one));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(upper);
            }
        }

        [Test]
        public void Given_TranslatedLeg_When_AdjustingSmallBendPlane_Then_PreservesFootTarget()
        {
            var upper = new GameObject("이동한 허벅지");
            var lower = new GameObject("이동한 종아리");
            var foot = new GameObject("이동한 발");
            try
            {
                lower.transform.SetParent(upper.transform, false);
                foot.transform.SetParent(lower.transform, false);
                upper.transform.position = new Vector3(29.9010258f, 0.886193752f, 30.1044083f);
                lower.transform.localPosition = new Vector3(0.148433685f, -0.4074751f, 0.07011032f);
                foot.transform.localPosition = new Vector3(-0.209541321f, -0.282833934f, -0.205053329f);
                Vector3 goal = new Vector3(29.8399181f, 0.1958847f, 29.9694653f);
                Vector3 originalLower = lower.transform.localPosition, originalFoot = foot.transform.localPosition;
                Type type = typeof(FBXMotionPipeline).Assembly.GetType("FbxMotion.FBXImporter.HumanoidLegPoseSolver");
                Vector3 normal = new Vector3(0.627801f, 0.0954357758f, -0.772501051f);
                object[] args = { upper.transform, lower.transform, foot.transform, goal, normal, 0f };
                Assert.That((bool)type.GetMethod("TrySolve", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, args), Is.True);
                Assert.That(Vector3.Distance(foot.transform.position, goal), Is.LessThan(0.00001f),
                    "30m 좌표의 float 해상도를 고려해도 접지 목표에서 0.01mm 이상 벗어나면 안 됨");
                Assert.That(lower.transform.localPosition, Is.EqualTo(originalLower));
                Assert.That(foot.transform.localPosition, Is.EqualTo(originalFoot));
            }
            finally { UnityEngine.Object.DestroyImmediate(upper); }
        }
    }
}
