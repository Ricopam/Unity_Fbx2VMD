using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FbxMotion.ClothPhysics;
using MagicaCloth2;
using UnityEditor;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 준비된 재생을 한 프레임씩 차례로 넘기며(천 물리가 이어서 돎) 손과 치마의 겹침을 CSV로 남김.
    /// 프레임을 건너뛰어 한 틱에 재면 천이 따라오지 못한 모양을 재게 되므로 구간 앞을 미리 재생함.
    /// 열: 본을 따라가는 표면 기준 손 깊이, 구운 치마 기준 손 깊이와 그 지점의 골반 기준 높이, 치마 정점이 다리 충돌체에 파고든 깊이,
    /// 손목에서 손뼈를 따라가는 길이 치마 면을 지나는(뚫은) 손 표본 수와 그 깊이. 치맛단 밑으로 돌아 들어간 표본은 뚫음에서 빠지고,
    /// 뚫음 깊이는 정점 기준 깊이와 치마 면을 지난 뒤의 길이 중 작은 값(접힌 치맛단·비스듬한 접촉에서 부푸는 쪽을 버림).
    /// 길이 손목에서 시작하므로 팔뚝이 치마를 지나 손목까지 안쪽에 든 경우는 뚫음 0으로 나옴(그때는 치마 깊이 열로 봄).
    /// </summary>
    internal sealed class HandClothContactRunner
    {
        // 천 물리는 직전 프레임들의 상태를 이어 쓰므로 구간 앞을 이만큼 차례로 재생한 뒤 재기 시작함.
        private const int PreRollFrames = 60;
        private const int MaximumSamplesPerHand = 256;
        private const float PenetrationMeters = 0.003f;
        private const float ColliderWarningMeters = 0.005f;
        // 치마-충돌체 검사는 정점을 이 간격으로 솎아 측정 시간을 줄임.
        private const int ColliderVertexStride = 4;

        private sealed class HandSamples
        {
            internal string Name;
            internal bool IsRight;
            internal Transform Wrist;
            internal Transform[] Bones;
            internal Vector3[] Points;
            internal Vector3[] World;
            internal int[] AllIndices;
        }

        private sealed class ClothRenderer
        {
            internal SkinnedMeshRenderer Renderer;
            internal int[] Vertices;
            internal int[] Triangles;
            internal Vector3[] World;
            internal bool[] IsNearHands;
            internal Mesh Baked;
        }

        private static HandClothContactRunner _active;
        private readonly HumanoidMotionPlaybackController _controller;
        private readonly Transform _hips;
        private readonly HumanoidHandContactField _field;
        private readonly HandSamples[] _hands;
        private readonly List<ClothRenderer> _cloths = new();
        private readonly List<ColliderComponent> _colliders = new();
        private readonly HumanoidContactSurfaceGrid _grid = new(HumanoidContactSurface.ProbeReachMeters);
        private readonly List<(int frame, bool isMeasured)> _steps = new();
        private readonly SimulatedClothTriangles _triangles = new();
        private readonly List<Vector3> _bakedVertices = new(), _bakedNormals = new(), _path = new();
        private readonly StringBuilder _csv = new();
        private readonly string _csvPath, _label;
        private readonly int _previousCaptureFramerate;
        private int _index, _seekPlayerFrame = -1, _measuredFrames;
        private readonly int[] _skirtRows = new int[2], _bodyRows = new int[2], _pierceRows = new int[2];
        private readonly float[] _skirtWorst = new float[2], _bodyWorst = new float[2];
        private int _colliderRows;
        private float _colliderWorst;

        private HandClothContactRunner(HumanoidMotionPlaybackController controller, Animator animator,
            List<Vector2Int> ranges, string csvPath, string label)
        {
            _controller = controller;
            _csvPath = csvPath;
            _label = label;
            _hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            HumanoidContactVertices vertices = HumanoidContactVertices.Collect(animator);
            _field = HumanoidHandContactField.TryCreate(vertices);
            _hands = new[]
            {
                CreateHand("L", false, vertices.LeftHand, animator.GetBoneTransform(HumanBodyBones.LeftHand)),
                CreateHand("R", true, vertices.RightHand, animator.GetBoneTransform(HumanBodyBones.RightHand)),
            };
            CollectSkirt(animator);
            foreach (Vector2Int range in ranges)
                for (int frame = Mathf.Max(0, range.x - PreRollFrames); frame <= Mathf.Min(range.y, controller.LastFrameIndex); frame++)
                    _steps.Add((frame, frame >= range.x));
            _previousCaptureFramerate = Time.captureFramerate;
            _csv.AppendLine("frame,hand,body_depth_mm,skirt_depth_mm,skirt_samples_over3mm,skirt_nearest_mm,skirt_hit_below_hips_mm,skirt_in_leg_max_mm,skirt_in_leg_over5mm,skirt_pierce_samples,skirt_pierce_depth_mm");
        }

        internal static bool IsRunning => _active != null;

        /// <summary>
        /// ranges("820-916,4280-4388") 구간을 재서 csvPath에 저장함. FBX가 이미 가져와져 재생 준비가 끝난 Play 상태에서만 시작함.
        /// 끝나면 "손-천 접촉 측정 완료 [label]" 로그를 남김.
        /// </summary>
        internal static bool TryStart(string ranges, string csvPath, string label, out string message)
        {
            message = null;
            FBXMotionPipeline pipeline = UnityEngine.Object.FindFirstObjectByType<FBXMotionPipeline>();
            if (_active != null || ClipFootProductCaptureRunner.IsRunning || MotionQualityCheckRunner.IsRunning)
                message = "다른 검사가 진행 중입니다.";
            else if (!EditorApplication.isPlaying || pipeline == null || pipeline.targetCharacter == null)
                message = "캐릭터가 불러와진 Play 상태에서 실행해 주세요.";
            else if (pipeline.IsProcessing || pipeline.IsImportedMotionRecording || pipeline.IsPreparingImportedMotionCorrection)
                message = "FBX 처리·준비·녹화가 끝난 뒤 실행해 주세요.";
            var parsed = new List<Vector2Int>();
            if (message == null && !ClipFootTrialFrameCapture.TryParseRanges(ranges, parsed, out string rangeError))
                message = rangeError;
            if (message != null) return false;

            HumanoidMotionPlaybackController controller = MotionQualityPoseSampler.FindController(pipeline);
            Animator animator = pipeline.targetCharacter.GetComponent<Animator>();
            if (controller == null || !controller.IsPrepared || animator == null || !animator.isHuman)
            {
                message = "재생 준비가 끝난 Humanoid 캐릭터가 필요합니다.";
                return false;
            }
            var runner = new HandClothContactRunner(controller, animator, parsed, csvPath, label);
            bool hasTargets = runner._hands[0] != null && runner._hands[1] != null && runner._steps.Count > 0;
            // 이미 일시정지 상태면 일시정지 요청이 거절되므로 결과 상태로 판정함.
            if (hasTargets) pipeline.TryPauseImportedMotion();
            bool isStillPlaying = controller.State == HumanoidMotionPlaybackState.Playing;
            if (!hasTargets || isStillPlaying)
            {
                runner.DestroyBakedMeshes();
                message = hasTargets ? "재생을 일시정지하지 못했습니다." : "손 정점이 없거나 구간이 클립 밖입니다.";
                return false;
            }
            // 한 게임 프레임에 클립 한 프레임을 넘기므로 물리 시간도 클립 프레임 간격으로 고정함(녹화와 같은 조건).
            Time.captureFramerate = Mathf.Max(1, Mathf.RoundToInt(controller.ClipFrameRate));
            _active = runner;
            EditorApplication.update += runner.Poll;
            AssemblyReloadEvents.beforeAssemblyReload += runner.StopBeforeReload;
            message = $"치마 렌더러 {runner._cloths.Count}개, 다리 충돌체 {runner._colliders.Count}개, 단계 {runner._steps.Count}개";
            Debug.Log($"손-천 접촉 측정 시작 [{label}]: {message}");
            return true;
        }

        private static HandSamples CreateHand(
            string name, bool isRight, List<(Transform bone, Vector3 point)> vertices, Transform wrist)
        {
            if (vertices.Count == 0 || wrist == null) return null;
            int count = Mathf.Min(vertices.Count, MaximumSamplesPerHand);
            var hand = new HandSamples
            {
                Name = name, IsRight = isRight, Wrist = wrist, Bones = new Transform[count], Points = new Vector3[count],
                World = new Vector3[count], AllIndices = new int[count],
            };
            for (int i = 0; i < count; i++)
            {
                (Transform bone, Vector3 point) = vertices[(int)((long)i * vertices.Count / count)];
                hand.Bones[i] = bone;
                hand.Points[i] = point;
                hand.AllIndices[i] = i;
            }
            return hand;
        }

        // 치마 천이 움직이는 렌더러에서 치마 재질 정점만 고르고, 그 천의 다리 충돌체를 모음.
        // 허리·골반 충돌체는 고정된 치마 윗단이 늘 안에 있어 파고듦 지표에서 뺌.
        private void CollectSkirt(Animator animator)
        {
            CharacterPhysicsSetup setup = animator.GetComponentInParent<CharacterPhysicsSetup>() ??
                UnityEngine.Object.FindFirstObjectByType<CharacterPhysicsSetup>();
            if (setup == null) return;
            foreach (MagicaCloth cloth in setup.generatedCloths)
            {
                if (cloth == null || cloth.name != CharacterPhysicsSetup.ClothNamePrefix + "Skirt") continue;
                foreach (Renderer source in cloth.SerializeData.sourceRenderers)
                    if (source is SkinnedMeshRenderer renderer) AddSkirtRenderer(renderer);
                foreach (ColliderComponent collider in cloth.SerializeData.colliderCollisionConstraint.colliderList)
                    if (collider != null && collider.name.Contains("Leg")) _colliders.Add(collider);
            }
        }

        // 접촉 표면이 치마로 보고 빼는 재질 규칙과 같은 판정으로 치마 정점을 고름.
        private void AddSkirtRenderer(SkinnedMeshRenderer renderer)
        {
            Mesh mesh = renderer.sharedMesh;
            if (mesh == null || !mesh.isReadable) return;
            Material[] materials = renderer.sharedMaterials;
            var indices = new SortedSet<int>();
            var triangles = new List<int>();
            for (int sub = 0; sub < mesh.subMeshCount && sub < materials.Length; sub++)
            {
                string materialName = materials[sub] != null ? materials[sub].name : string.Empty;
                if (HumanoidContactVertices.ExclusionOf(materialName) != HumanoidContactVertices.MaterialExclusion.UnlessBodyBone)
                    continue;
                int[] subTriangles = mesh.GetTriangles(sub);
                triangles.AddRange(subTriangles);
                foreach (int index in subTriangles) indices.Add(index);
            }
            if (indices.Count == 0) return;
            var vertices = new int[indices.Count];
            indices.CopyTo(vertices);
            _cloths.Add(new ClothRenderer
            {
                Renderer = renderer, Vertices = vertices, Triangles = triangles.ToArray(),
                World = new Vector3[mesh.vertexCount], IsNearHands = new bool[mesh.vertexCount], Baked = new Mesh(),
            });
        }

        private void Poll()
        {
            try
            {
                if (!EditorApplication.isPlaying) { Stop("Play 모드가 끝나 측정을 중단했습니다.", false); return; }
                if (_seekPlayerFrame >= 0)
                {
                    // 넘긴 자세로 게임 프레임 하나(천 물리 포함)가 지나간 뒤에 잼.
                    if (Time.frameCount <= _seekPlayerFrame) return;
                    if (_steps[_index].isMeasured) Measure(_steps[_index].frame);
                    _index++;
                }
                if (_index >= _steps.Count) { Finish(); return; }
                if (!_controller.SeekFrame(_steps[_index].frame))
                    throw new InvalidOperationException($"{_steps[_index].frame}프레임으로 넘기지 못했습니다.");
                _seekPlayerFrame = Time.frameCount;
            }
            catch (Exception error)
            {
                Stop($"손-천 접촉 측정 실패 [{_label}]: {error.Message}", true);
            }
        }

        private void Measure(int frame)
        {
            Bounds hands = UpdateWorld(_hands[0]);
            hands.Encapsulate(UpdateWorld(_hands[1]));
            // 손목에서 표본까지의 선분이 지나는 삼각형이 빠지지 않게 손목도 범위에 넣음.
            foreach (HandSamples hand in _hands) hands.Encapsulate(hand.Wrist.position);
            hands.Expand(HumanoidContactSurface.ProbeReachMeters * 2f);
            BakeSkirt(hands, out float colliderMax, out int colliderOver);
            if (colliderOver > 0) _colliderRows++;
            _colliderWorst = Mathf.Max(_colliderWorst, colliderMax);
            for (int h = 0; h < _hands.Length; h++)
            {
                HandSamples hand = _hands[h];
                float body = _field != null && _field.GatherAroundHand(hand.IsRight)
                    ? _field.MaximumDepth(hand.IsRight, hand.AllIndices) : float.NegativeInfinity;
                float skirt = 0f, nearest = float.PositiveInfinity, hitHeight = float.PositiveInfinity, pierce = 0f;
                int over = 0, pierced = 0;
                for (int i = 0; i < hand.World.Length; i++)
                {
                    Vector3 point = hand.World[i];
                    if (!_grid.TryFindNearest(point, out HumanoidContactHit hit)) continue;
                    nearest = Mathf.Min(nearest, Mathf.Sqrt(hit.SquaredDistance));
                    float depth = SimulatedClothContact.CoveredDepth(hit, point);
                    if (depth > PenetrationMeters)
                    {
                        over++;
                        // 치마 안쪽에 있어도 손목에서 오는 길이 치마 면을 지나야 뚫은 것으로 셈.
                        float pierceDepth = Mathf.Min(depth, _triangles.LengthPastFirstCrossing(BonePath(hand, i)));
                        if (pierceDepth > PenetrationMeters)
                        {
                            pierced++;
                            pierce = Mathf.Max(pierce, pierceDepth);
                        }
                    }
                    if (depth <= skirt) continue;
                    skirt = depth;
                    hitHeight = _hips.position.y - hit.Point.y;
                }
                if (skirt > ColliderWarningMeters) _skirtRows[h]++;
                if (body > ColliderWarningMeters) _bodyRows[h]++;
                if (pierce > ColliderWarningMeters) _pierceRows[h]++;
                _skirtWorst[h] = Mathf.Max(_skirtWorst[h], skirt);
                _bodyWorst[h] = Mathf.Max(_bodyWorst[h], body);
                _csv.Append(frame).Append(',').Append(hand.Name).Append(',')
                    .Append(Millimeters(body)).Append(',').Append(Millimeters(skirt)).Append(',').Append(over).Append(',')
                    .Append(Millimeters(nearest)).Append(',').Append(Millimeters(hitHeight)).Append(',').Append(Millimeters(colliderMax)).Append(',').Append(colliderOver).Append(',')
                    .Append(pierced).Append(',').Append(Millimeters(pierce)).AppendLine();
            }
            _measuredFrames++;
        }

        // 화면에 그려진 치마(물리 결과)를 구워 손 주변 정점은 격자에, 손 주변 삼각형은 가로지름 판정용으로 담고,
        // 정점이 다리 충돌체에 파고든 정도도 함께 잼.
        private void BakeSkirt(Bounds hands, out float colliderMax, out int colliderOver)
        {
            _grid.Clear();
            _triangles.Clear();
            colliderMax = 0f;
            colliderOver = 0;
            Vector3 axis = _hips.position;
            foreach (ClothRenderer cloth in _cloths)
            {
                cloth.Renderer.BakeMesh(cloth.Baked, true);
                cloth.Baked.GetVertices(_bakedVertices);
                cloth.Baked.GetNormals(_bakedNormals);
                Matrix4x4 toWorld = cloth.Renderer.transform.localToWorldMatrix;
                for (int i = 0; i < cloth.Vertices.Length; i++)
                {
                    int index = cloth.Vertices[i];
                    Vector3 world = toWorld.MultiplyPoint3x4(_bakedVertices[index]);
                    cloth.World[index] = world;
                    cloth.IsNearHands[index] = hands.Contains(world);
                    if (cloth.IsNearHands[index])
                    {
                        Vector3 normal = toWorld.MultiplyVector(_bakedNormals[index]).normalized;
                        _grid.Add(world, SimulatedClothContact.OutwardNormal(world, normal, axis));
                    }
                    if (i % ColliderVertexStride != 0) continue;
                    foreach (ColliderComponent collider in _colliders)
                    {
                        float depth = PhysicsValidationProbe.MeasurePenetration(world, collider);
                        if (depth > colliderMax) colliderMax = depth;
                        if (depth > ColliderWarningMeters) { colliderOver++; break; }
                    }
                }
                // 꼭짓점 하나라도 손 범위에 든 삼각형만 담음(치마 삼각형은 변이 범위 여유보다 짧음).
                for (int t = 0; t < cloth.Triangles.Length; t += 3)
                {
                    int a = cloth.Triangles[t], b = cloth.Triangles[t + 1], c = cloth.Triangles[t + 2];
                    if (cloth.IsNearHands[a] || cloth.IsNearHands[b] || cloth.IsNearHands[c])
                        _triangles.Add(cloth.World[a], cloth.World[b], cloth.World[c]);
                }
            }
        }

        // 손목에서 표본의 뼈까지 뼈대를 따라간 뒤 표본으로 가는 길. 손 내부를 지나므로 쥔 손 사이의 천은 지나지 않음.
        private List<Vector3> BonePath(HandSamples hand, int sample)
        {
            _path.Clear();
            _path.Add(hand.World[sample]);
            Transform bone = hand.Bones[sample];
            while (bone != null && bone != hand.Wrist)
            {
                _path.Add(bone.position);
                bone = bone.parent;
            }
            // 손목 아래 뼈가 아닌 표본(소매 쪽 정점 등)은 손목에서 곧게 가는 길로 잼.
            if (bone == null) _path.RemoveRange(1, _path.Count - 1);
            _path.Add(hand.Wrist.position);
            _path.Reverse();
            return _path;
        }

        private static Bounds UpdateWorld(HandSamples hand)
        {
            for (int i = 0; i < hand.Points.Length; i++)
                hand.World[i] = hand.Bones[i].localToWorldMatrix.MultiplyPoint3x4(hand.Points[i]);
            var bounds = new Bounds(hand.World[0], Vector3.zero);
            foreach (Vector3 point in hand.World) bounds.Encapsulate(point);
            return bounds;
        }

        private static string Millimeters(float meters) =>
            float.IsInfinity(meters) ? string.Empty : (meters * 1000f).ToString("F1", CultureInfo.InvariantCulture);

        private void Finish()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_csvPath) ?? ".");
            File.WriteAllText(_csvPath, _csv.ToString(), new UTF8Encoding(false));
            Stop($"손-천 접촉 측정 완료 [{_label}]: {_measuredFrames}프레임 | " +
                $"치마 5mm 초과 행 왼 {_skirtRows[0]}·오 {_skirtRows[1]}, 최대 왼 {_skirtWorst[0] * 1000f:F1}·오 {_skirtWorst[1] * 1000f:F1}mm | " +
                $"그중 치마 면을 뚫은 5mm 초과 행 왼 {_pierceRows[0]}·오 {_pierceRows[1]} | " +
                $"몸·보조 옷 5mm 초과 행 왼 {_bodyRows[0]}·오 {_bodyRows[1]}, 최대 왼 {_bodyWorst[0] * 1000f:F1}·오 {_bodyWorst[1] * 1000f:F1}mm | " +
                $"치마가 다리 충돌체에 5mm 넘게 든 프레임 {_colliderRows}, 최대 {_colliderWorst * 1000f:F1}mm → {_csvPath}", false);
        }

        // 스크립트 재컴파일로 이 객체가 사라지기 전에 전역 프레임 고정값을 되돌림.
        private void StopBeforeReload() => Stop("스크립트 재컴파일로 측정을 중단했습니다.", false);

        // Play가 이미 끝난 뒤에도 불릴 수 있어 즉시 파괴를 씀.
        private void DestroyBakedMeshes()
        {
            foreach (ClothRenderer cloth in _cloths) UnityEngine.Object.DestroyImmediate(cloth.Baked);
        }

        private void Stop(string message, bool isError)
        {
            EditorApplication.update -= Poll;
            AssemblyReloadEvents.beforeAssemblyReload -= StopBeforeReload;
            Time.captureFramerate = _previousCaptureFramerate;
            DestroyBakedMeshes();
            _active = null;
            if (isError) Debug.LogError(message);
            else Debug.Log(message);
        }
    }
}
