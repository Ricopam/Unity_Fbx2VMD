using System.Collections.Generic;
using Fbx2Vmd.FBXImporter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class HumanoidSleeveFlapTests
    {
        private const string ModelPath = "Assets/_Project/Model/YYB Hatsune Miku_default/YYB Hatsune Miku_default_1.0ver.fbx";

        [Test]
        public void Given_FlapTipBelowSurface_When_SolvingRotation_Then_LiftsDeepestPointToClearance()
        {
            // 뿌리(원점)에서 +X로 뻗은 날개 끝 쪽 점들이 법선 +Y 표면 아래로 최대 10mm 들어감 → +Z축으로 돌려 끝을 들어 올림.
            var hits = new List<HumanoidSleeveFlapField.Hit>
            {
                new(new Vector3(0.10f, 0f, 0f), 0.004f, Vector3.up),
                new(new Vector3(0.13f, 0f, 0f), 0.007f, Vector3.up),
                new(new Vector3(0.15f, 0f, 0f), 0.010f, Vector3.up),
            };
            Vector3 rotation = HumanoidSleeveFlapField.SolveRotation(Vector3.zero, hits);
            Assert.That(Vector3.Angle(rotation, Vector3.forward), Is.LessThan(0.01f));
            float expected = (0.010f + HumanoidSleeveFlapField.ClearanceMeters) / 0.15f;
            Assert.That(rotation.magnitude, Is.EqualTo(expected).Within(1e-4f), "가장 깊은 끝점이 간격까지 빠지는 각도");

            Assert.That(HumanoidSleeveFlapField.SolveRotation(Vector3.zero, hits.GetRange(0, 2)), Is.EqualTo(Vector3.zero),
                "관통 점이 적으면 돌리지 않음");
        }

        [Test]
        public void Given_EveryOtherFrameMeasured_When_FillingSkippedFrames_Then_InterpolatesBetweenNeighbors()
        {
            // 0·2·4프레임만 잼 → 1·3은 앞뒤 보간, 마지막 잰 프레임 뒤(5)는 그 값을 이어 씀.
            var raw = new[] { Vector3.zero, Vector3.one * 9f, Vector3.right * 0.02f, Vector3.one * 9f, Vector3.right * 0.04f, Vector3.one * 9f };
            HumanoidSleeveFlapField.FillSkippedFrames(raw);
            Assert.That(raw[1], Is.EqualTo(Vector3.right * 0.01f));
            Assert.That(raw[3], Is.EqualTo(Vector3.right * 0.03f));
            Assert.That(raw[5], Is.EqualTo(Vector3.right * 0.04f));
        }

        [Test]
        public void Given_ForearmAcrossWaist_When_Measuring_Then_RotatesOnlyThatSidesFlapsAndRestoresRest()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (asset == null) Assert.Ignore($"테스트 모델이 없음: {ModelPath}");
            GameObject model = Object.Instantiate(asset);
            try
            {
                Animator animator = model.GetComponentInChildren<Animator>(true);
                HumanoidSleeveFlapField field = HumanoidSleeveFlapField.TryCreate(animator, HumanoidContactVertices.Collect(animator));
                Assert.That(field, Is.Not.Null);
                Assert.That(field.FlapCount, Is.EqualTo(10), "YYB 좌우 소매 날개 5개씩(팔뚝 비틀림 본은 제외)");
                var result = new Vector3[field.FlapCount];
                field.Measure(result);
                Assert.That(System.Array.TrueForAll(result, arc => arc == Vector3.zero), "기본 자세 소매는 몸에 닿지 않음");

                // 오른 팔뚝을 허리 앞으로 가로질러 소매 날개가 허리에 묻히게 함.
                Transform lower = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform spine = animator.GetBoneTransform(HumanBodyBones.Spine);
                lower.rotation = Quaternion.AngleAxis(180f, Vector3.up) * lower.rotation;
                lower.position = new Vector3(0.24f, spine.position.y + 0.05f, spine.position.z);
                Quaternion[] rest = FlapRotations(lower);
                field.Measure(result);
                bool hasRightArc = false;
                for (int i = 0; i < result.Length; i++)
                {
                    bool isLeft = i < 5;
                    if (isLeft) Assert.That(result[i], Is.EqualTo(Vector3.zero), "닿지 않은 왼쪽 날개는 그대로");
                    hasRightArc |= !isLeft && result[i] != Vector3.zero;
                    Assert.That(result[i].magnitude, Is.LessThanOrEqualTo(0.2f), "날개 끝 이동은 날개 길이 수준 이내");
                }
                Assert.That(hasRightArc, Is.True);
                AssertRotations(rest, FlapRotations(lower), "측정 뒤 날개는 쉬는 회전");

                // 적용하면 날개 끝이 기록한 거리만큼 움직이고, 0을 적용하면 쉬는 회전으로 돌아옴.
                int moved = System.Array.FindIndex(result, arc => arc != Vector3.zero);
                Vector3[] before = TipPositions(lower);
                field.Apply(moved, result[moved]);
                float chord = MaximumDistance(before, TipPositions(lower));
                Assert.That(chord, Is.EqualTo(result[moved].magnitude).Within(result[moved].magnitude * 0.2f));
                Vector3[] once = TipPositions(lower);
                field.Apply(moved, result[moved]);
                Assert.That(MaximumDistance(once, TipPositions(lower)), Is.LessThan(1e-4f), "같은 값을 다시 적용해도 회전이 누적되지 않음");
                field.Apply(moved, Vector3.zero);
                Assert.That(MaximumDistance(before, TipPositions(lower)), Is.LessThan(1e-4f));
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
        }

        // 날개 끝 본 위치(팔뚝 직속 자식 중 자식이 있는 본의 첫 자식).
        private static Vector3[] TipPositions(Transform lower)
        {
            var tips = new List<Vector3>();
            foreach (Transform child in lower)
                if (child.childCount > 0) tips.Add(child.GetChild(0).position);
            return tips.ToArray();
        }

        private static float MaximumDistance(Vector3[] a, Vector3[] b)
        {
            float maximum = 0f;
            for (int i = 0; i < a.Length; i++) maximum = Mathf.Max(maximum, Vector3.Distance(a[i], b[i]));
            return maximum;
        }

        [Test]
        public void Given_ForearmsCrossedInFrontOfBody_When_Measuring_Then_PushesFlapOutOfOtherArm()
        {
            // 몸에서 떨어진 앞쪽에서 두 팔뚝을 겹침 → 몸통 판정만으로는 0, 반대쪽 팔 표면 때문에만 날개가 돎.
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (asset == null) Assert.Ignore($"테스트 모델이 없음: {ModelPath}");
            GameObject model = Object.Instantiate(asset);
            try
            {
                Animator animator = model.GetComponentInChildren<Animator>(true);
                HumanoidSleeveFlapField field = HumanoidSleeveFlapField.TryCreate(animator, HumanoidContactVertices.Collect(animator));
                Transform left = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform right = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                var front = new Vector3(0f, 1.15f, 0.35f);
                left.position = front + new Vector3(-0.08f, 0f, 0f);
                left.rotation = Quaternion.LookRotation(Vector3.right, Vector3.up) * Quaternion.Euler(0f, 90f, 0f);
                right.position = front + new Vector3(0.08f, 0f, 0f);
                right.rotation = Quaternion.LookRotation(-Vector3.right, Vector3.up) * Quaternion.Euler(0f, 90f, 0f);
                var result = new Vector3[field.FlapCount];
                field.Measure(result);
                Assert.That(System.Array.Exists(result, arc => arc != Vector3.zero), Is.True, "겹친 날개는 반대쪽 팔 밖으로 돎");
                Assert.That(System.Array.TrueForAll(result, arc => arc.magnitude <= 0.2f), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
        }

        private static Quaternion[] FlapRotations(Transform lower)
        {
            var rotations = new List<Quaternion>();
            foreach (Transform child in lower)
                if (child.childCount > 0) rotations.Add(child.localRotation);
            return rotations.ToArray();
        }

        private static void AssertRotations(Quaternion[] expected, Quaternion[] actual, string message)
        {
            Assert.That(actual.Length, Is.EqualTo(expected.Length));
            for (int i = 0; i < expected.Length; i++)
                Assert.That(Quaternion.Angle(expected[i], actual[i]), Is.LessThan(0.01f), message);
        }
    }
}
