using System.Collections.Generic;
using FbxMotion.FBXImporter;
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
        public void Given_CeilingsMeasuredEveryOtherFrame_When_FillingSkipped_Then_UsesStricterNeighbour()
        {
            // 0·2·4프레임만 잼 → 1은 앞뒤 중 작은 값, 3은 무제한과 0.02 중 0.02, 마지막(5)은 앞 값을 이어 씀.
            float inf = float.PositiveInfinity;
            var ceilings = new[] { 0.01f, 9f, inf, 9f, 0.02f, 9f };
            HumanoidSleeveFlapField.FillSkippedCeilings(ceilings);
            Assert.That(ceilings[1], Is.EqualTo(0.01f));
            Assert.That(ceilings[3], Is.EqualTo(0.02f));
            Assert.That(ceilings[5], Is.EqualTo(0.02f));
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
                var result = new Vector3[HumanoidSleeveFlapField.SideCount];
                field.Measure(result, new float[HumanoidSleeveFlapField.SideCount]);
                Assert.That(System.Array.TrueForAll(result, arc => arc == Vector3.zero), "기본 자세 소매는 몸에 닿지 않음");

                // 오른 팔뚝을 허리 앞으로 가로질러 소매 날개가 허리에 묻히게 함.
                Transform lower = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform spine = animator.GetBoneTransform(HumanBodyBones.Spine);
                lower.rotation = Quaternion.AngleAxis(180f, Vector3.up) * lower.rotation;
                lower.position = new Vector3(0.24f, spine.position.y + 0.05f, spine.position.z);
                Quaternion[] rest = FlapRotations(lower);
                field.Measure(result, new float[HumanoidSleeveFlapField.SideCount]);
                Assert.That(result[0], Is.EqualTo(Vector3.zero), "닿지 않은 왼쪽 날개는 그대로");
                Assert.That(result[1], Is.Not.EqualTo(Vector3.zero));
                Assert.That(result[1].magnitude, Is.LessThanOrEqualTo(0.2f), "날개 끝 이동은 날개 길이 수준 이내");
                AssertRotations(rest, FlapRotations(lower), "측정 뒤 날개는 쉬는 회전");

                // 적용하면 모든 오른쪽 날개가 같은 각도로 돌아 가장 긴 날개 끝이 기록한 거리만큼 움직이고, 0이면 쉬는 회전.
                Vector3[] before = TipPositions(lower);
                Quaternion[] worldBefore = FlapWorldRotations(lower);
                field.ApplySide(true, result[1], 1f);
                float chord = MaximumDistance(before, TipPositions(lower));
                Assert.That(chord, Is.EqualTo(result[1].magnitude).Within(result[1].magnitude * 0.2f));
                Quaternion[] worldAfter = FlapWorldRotations(lower);
                // 팔뚝 직속 자식에는 손도 있으므로 돌아간 본(날개)만 모아 같은 회전인지 봄.
                var turns = new List<Quaternion>();
                for (int i = 0; i < worldAfter.Length; i++)
                {
                    Quaternion turn = worldAfter[i] * Quaternion.Inverse(worldBefore[i]);
                    if (Quaternion.Angle(turn, Quaternion.identity) > 1f) turns.Add(turn);
                }
                Assert.That(turns.Count, Is.EqualTo(5), "오른쪽 날개 5개가 모두 돎");
                foreach (Quaternion turn in turns)
                    Assert.That(Quaternion.Angle(turn, turns[0]), Is.LessThan(0.1f), "같은 쪽 날개는 같은 회전");
                Vector3[] once = TipPositions(lower);
                field.ApplySide(true, result[1], 1f);
                Assert.That(MaximumDistance(once, TipPositions(lower)), Is.LessThan(1e-4f), "같은 값을 다시 적용해도 회전이 누적되지 않음");
                field.ApplySide(true, Vector3.zero, 1f);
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
                var result = new Vector3[HumanoidSleeveFlapField.SideCount];
                field.Measure(result, new float[HumanoidSleeveFlapField.SideCount]);
                Assert.That(System.Array.Exists(result, arc => arc != Vector3.zero), Is.True, "겹친 날개는 반대쪽 팔 밖으로 돎");
                Assert.That(System.Array.TrueForAll(result, arc => arc.magnitude <= 0.2f), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
        }

        [Test]
        public void Given_SideRotatedFar_When_ApplyingLimited_Then_KeepsCreaseUnderLimitAndPartOfRotation()
        {
            // 오른쪽 날개를 크게 돌리면 팔뚝·팔꿈치와 섞인 경계 면이 접힘. 상한 안으로 줄이되 가능한 만큼은 돌림.
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (asset == null) Assert.Ignore($"테스트 모델이 없음: {ModelPath}");
            GameObject model = Object.Instantiate(asset);
            try
            {
                Animator animator = model.GetComponentInChildren<Animator>(true);
                HumanoidSleeveFlapField field = HumanoidSleeveFlapField.TryCreate(animator, HumanoidContactVertices.Collect(animator));
                Transform right = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                // 팔뚝 직속 자식 중 손은 날개가 아님(실제 판정 객체와 같은 면 쌍을 쓰게 뺌).
                Transform rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
                var rightFlaps = new HashSet<Transform>();
                foreach (Transform child in right)
                    if (child.childCount > 0 && child != rightHand) rightFlaps.Add(child);
                Assert.That(rightFlaps.Count, Is.EqualTo(5));
                HumanoidSleeveFlapCreaseLimit crease = HumanoidSleeveFlapCreaseLimit.TryCreate(animator, rightFlaps);
                Assert.That(crease, Is.Not.Null);
                crease.CaptureBaseline();
                Assert.That(crease.ExceedsCreaseLimit(), Is.False, "기준 자세 그대로면 상한 아래");

                var arcs = new[] { Vector3.zero, Vector3.forward * 0.2f };
                field.ApplySide(true, arcs[1], 1f);
                Assert.That(crease.ExceedsCreaseLimit(), Is.True, "전제: 제한 없이 돌리면 상한을 넘게 접힘");

                field.ResetToRest();
                Vector3[] rest = TipPositions(right);
                Transform leftLower = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Quaternion[] leftRest = FlapRotations(leftLower);
                field.ApplyLimited(arcs);
                Assert.That(crease.ExceedsCreaseLimit(), Is.False);
                Assert.That(MaximumDistance(rest, TipPositions(right)), Is.GreaterThan(0.001f), "상한 안에서 가능한 만큼은 밀어냄");
                AssertRotations(leftRest, FlapRotations(leftLower), "회전값 0인 왼쪽 날개는 그대로");
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
        }

        [Test]
        public void Given_LargeBodyMesh_When_CreatingField_Then_FinishesWithinSetupBudget()
        {
            // 접힘 판정용 변 사전의 키 해시가 충돌해 삼각형 19만 5천 개 메시에서 생성에 55초가 걸렸음(2026-12-09). 수정 뒤 약 0.2초.
            const double setupBudgetSeconds = 5d;
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            if (asset == null) Assert.Ignore($"테스트 모델이 없음: {ModelPath}");
            GameObject model = Object.Instantiate(asset);
            try
            {
                Animator animator = model.GetComponentInChildren<Animator>(true);
                HumanoidContactVertices vertices = HumanoidContactVertices.Collect(animator);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                HumanoidSleeveFlapField field = HumanoidSleeveFlapField.TryCreate(animator, vertices);
                watch.Stop();
                Assert.That(field, Is.Not.Null);
                Assert.That(watch.Elapsed.TotalSeconds, Is.LessThan(setupBudgetSeconds),
                    "소매 날개 필드 생성은 메시 크기에 비례하는 시간 안에 끝나야 함");
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
        }

        private static Quaternion[] FlapWorldRotations(Transform lower)
        {
            var rotations = new List<Quaternion>();
            foreach (Transform child in lower)
                if (child.childCount > 0) rotations.Add(child.rotation);
            return rotations.ToArray();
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
