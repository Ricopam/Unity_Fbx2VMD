using System;
using System.Collections.Generic;
using System.IO;
using FbxMotion.FBXImporter;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FbxMotion.CharacterLibrary
{
    /// <summary>
    /// 사람형 FBX 캐릭터 로더. VRM과 달리 Unity 런타임 임포트가 없으므로
    /// 소스를 프로젝트 내 관리 폴더로 복사해 ModelImporter(Humanoid)로 가져온다.
    /// 에디터 전용 경로다 — 플레이어 빌드에서는 즉시 실패를 돌려준다.
    /// </summary>
    internal static class FbxCharacterLoader
    {
        internal const string IMPORTED_CHARACTERS_FOLDER = "ImportedCharacters";

        /// <summary>
        /// FBX/PMX를 관리 폴더로 복사(PMX는 FBX 변환)하고 Humanoid 임포트한 뒤
        /// 비활성 인스턴스를 돌려준다. 임포트된 에셋 사본은 재로드 재사용과
        /// 프로젝트 내 보관을 위해 유지한다.
        /// </summary>
        public static CharacterLoader.Result Load(string sourcePath, string entryId)
        {
            var result = new CharacterLoader.Result();
            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            {
                result.error = $"캐릭터 파일이 없습니다: {sourcePath}";
                return result;
            }
#if UNITY_EDITOR
            return LoadEditorInstance(sourcePath, entryId, result);
#else
            result.error = "FBX 캐릭터 로드는 Unity 에디터에서만 지원됩니다.";
            return result;
#endif
        }

#if UNITY_EDITOR
        // 에디터 전용 — 임포트·인스턴스화·정리를 수행하고 실패 시 루트를 파괴함.
        private static CharacterLoader.Result LoadEditorInstance(
            string sourcePath, string entryId, CharacterLoader.Result result)
        {
            GameObject root = null;
            try
            {
                root = CreateInactiveInstance(sourcePath, entryId, out string loadError);
                if (root == null)
                {
                    result.error = loadError;
                    return result;
                }

                result.loadedRoot = root;
                return result;
            }
            catch (OperationCanceledException)
            {
                // 사용자가 변환 진행 표시에서 취소함 — 오류 엔트리로 남기지 않음.
                result.cancelled = true;
                try { DestroyRoot(root); }
                catch (Exception destroyError) { Debug.LogException(destroyError); }
                return result;
            }
            catch (Exception error)
            {
                result.error = $"캐릭터 로드 실패: {error.Message}";
                try { DestroyRoot(root); }
                catch (Exception destroyError) { Debug.LogException(destroyError); }
                return result;
            }
        }
#endif

#if UNITY_EDITOR
        /// <summary>
        /// 소스 FBX를 `Assets/ImportedCharacters/<entryId>/`에 복사하고
        /// Humanoid로 임포트한 뒤 asset 경로를 돌려준다.
        /// Resources 하위가 아니므로 플레이어 빌드 번들에 포함되지 않는다.
        /// </summary>
        // 임포트된 프리팹의 비활성 인스턴스를 만들고 Humanoid 유효성을 검증함.
        private static GameObject CreateInactiveInstance(
            string sourcePath, string entryId, out string error)
        {
            string assetPath = ImportToControlledFolder(sourcePath, entryId);
            GameObject prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
            {
                error = $"FBX 프리팹을 읽을 수 없습니다: {assetPath}";
                return null;
            }

            GameObject root = Object.Instantiate(prefab);
            // 커밋 전까지 화면에 보이지 않게 한다.
            root.SetActive(false);

            Animator animator = root.GetComponent<Animator>();
            if (animator == null || animator.avatar == null || !animator.avatar.isValid || !animator.avatar.isHuman)
            {
                error = "유효한 Humanoid Avatar가 없어 리타게팅 대상으로 사용할 수 없습니다.";
                DestroyRoot(root);
                return null;
            }

            error = null;
            return root;
        }

        private static string ImportToControlledFolder(string sourcePath, string entryId)
        {
            // entryId는 public API 입력이므로 경로 이탈 문자를 차단한다.
            string folderName = string.IsNullOrEmpty(entryId)
                ? "_unassigned"
                : Path.GetFileName(entryId);
            string targetDir = Path.Combine( Application.dataPath, IMPORTED_CHARACTERS_FOLDER, folderName);
            Directory.CreateDirectory(targetDir);

            string safeFileName = FBXImportController.SanitizeFileName(Path.GetFileName(sourcePath));
            string targetPath;
            if (string.Equals( Path.GetExtension(sourcePath), ".pmx", StringComparison.OrdinalIgnoreCase))
            {
                targetPath = PreparePmxTarget(sourcePath, targetDir, safeFileName);
            }
            else
            {
                targetPath = Path.Combine(targetDir, safeFileName);
                if (!string.Equals( Path.GetFullPath(sourcePath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(sourcePath, targetPath, true);
                }
            }

            return ImportAndEnsureHumanoid(sourcePath, targetPath, folderName);
        }

        // PMX는 Unity가 직접 임포트하지 못하므로 벤더된 pmx2fbx로
        // 관리 폴더에 FBX를 생성하고 그 결과물을 임포트한다.
        private static string PreparePmxTarget(string sourcePath, string targetDir, string safeFileName)
        {
            string baseName = Path.GetFileNameWithoutExtension(safeFileName);
            if (string.IsNullOrEmpty(baseName))
            {
                throw new InvalidOperationException("PMX 파일 이름이 비어 있습니다.");
            }
            ConvertPmxToFbx(sourcePath, Path.Combine(targetDir, baseName));
            CopyPmxTextures(sourcePath, targetDir);
            return Path.Combine(targetDir, baseName + ".fbx");
        }

        // 생성된 파일을 임포트하고 Humanoid 아바타 보장 훅을 호출함.
        private static string ImportAndEnsureHumanoid(string sourcePath, string targetPath, string folderName)
        {
            if (!File.Exists(targetPath))
            {
                throw new FileNotFoundException( $"변환된 모델 파일을 찾을 수 없습니다: {targetPath}");
            }

            string relativePath = "Assets/" + IMPORTED_CHARACTERS_FOLDER + "/" + folderName + "/" + Path.GetFileName(targetPath);
            UnityEditor.AssetDatabase.ImportAsset( relativePath, UnityEditor.ImportAssetOptions.ForceUpdate);
            // 사본에는 원본 .meta의 재질 연결이 없어 텍스처 없는 재질로 보이므로 원본 연결을 옮김.
            CharacterLibraryEditorHooks.CopyMaterialRemaps?.Invoke(sourcePath, relativePath);
            CharacterLibraryEditorHooks.EnsureHumanoidAvatar?.Invoke(relativePath);
            return relativePath;
        }

        /// <summary>
        /// 벤더된 MMD4Mecanim PMX2FBX 외부 변환기로 PMX를 FBX로 변환한다.
        /// 출력 베이스명은 소스 파일명을 그대로 유지한다.
        /// </summary>
        private static void ConvertPmxToFbx(string pmxPath, string outputBase)
        {
            string converterDir = Path.Combine( Application.dataPath, "MMD4Mecanim", "Editor", "PMX2FBX");
            string converterExe = Path.Combine(converterDir, "pmx2fbx.exe");
            if (!File.Exists(converterExe))
            {
                throw new FileNotFoundException( $"PMX 변환기가 없습니다: {converterExe}");
            }

            string generated = outputBase + ".fbx";
            var start = new System.Diagnostics.ProcessStartInfo
            {
                FileName = converterExe, Arguments = BuildPmxConverterArguments(pmxPath, outputBase), WorkingDirectory = converterDir, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, };
            try
            {
                RunPmxConverter(start, PmxConversionTimeout);
            }
            catch (Exception error) when (error is TimeoutException || error is OperationCanceledException)
            {
                DeletePartialPmxOutputs(outputBase);
                throw;
            }

            if (!File.Exists(generated))
            {
                throw new FileNotFoundException( $"PMX 변환 결과가 없습니다: {generated}");
            }
        }

        // pmx2fbx는 -o 값의 마지막 점 뒤를 확장자로 잘라냄("_1.0ver" → "_1").
        // .fbx를 붙여 넘겨야 점이 든 파일명도 그대로 유지됨.
        internal static string BuildPmxConverterArguments(string pmxPath, string outputBase)
        {
            return $"-i \"{pmxPath}\" -o \"{outputBase}.fbx\"";
        }

        // YYB 기준 실측 236초(2026-11-23). 고해상도 모델 여유를 두고 10분으로 둠.
        internal static readonly TimeSpan PmxConversionTimeout = TimeSpan.FromMinutes(10);
        private const int PmxPollIntervalMs = 250;

        // 외부 변환기 프로세스를 실행하고 종료 코드·시간 초과·사용자 취소를 검사함.
        // 동기 경로라 에디터가 멈추므로 진행 표시와 취소 버튼을 함께 띄움.
        internal static void RunPmxConverter(System.Diagnostics.ProcessStartInfo start, TimeSpan timeout)
        {
            using (var process = System.Diagnostics.Process.Start(start))
            {
                // 변환기는 대량의 진행 출력을 내니 비동기로 비워 버퍼 데드락을 막는다.
                _ = process.StandardOutput.ReadToEndAsync();
                var stderrReader = process.StandardError.ReadToEndAsync();
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    while (!process.WaitForExit(PmxPollIntervalMs))
                    {
                        bool isTimedOut = elapsed.Elapsed >= timeout;
                        bool isCanceled = UnityEditor.EditorUtility.DisplayCancelableProgressBar(
                            "PMX 캐릭터 변환 중",
                            $"PMX를 FBX로 변환하고 있습니다. 경과 {(int)elapsed.Elapsed.TotalSeconds}초 / 최대 {(int)timeout.TotalSeconds}초",
                            (float)Math.Min(1.0, elapsed.Elapsed.TotalSeconds / timeout.TotalSeconds));
                        if (!isTimedOut && !isCanceled)
                        {
                            continue;
                        }

                        KillConverter(process);
                        if (isCanceled)
                        {
                            throw new OperationCanceledException("PMX 변환을 취소했습니다.");
                        }
                        throw new TimeoutException( $"PMX 변환이 {(int)timeout.TotalSeconds}초 안에 끝나지 않았습니다.");
                    }
                }
                finally
                {
                    UnityEditor.EditorUtility.ClearProgressBar();
                }

                if (process.ExitCode != 0)
                {
                    throw new InvalidOperationException( $"PMX 변환 실패(exit {process.ExitCode}): {stderrReader.Result}");
                }
            }
        }

        // 중단된 변환의 쓰다 만 출력을 지움. 남기면 다음 Refresh에서 손상 FBX 임포트 오류가 남.
        internal static void DeletePartialPmxOutputs(string outputBase)
        {
            foreach (string suffix in new[] { ".fbx", ".xml", ".model.bytes", ".extra.bytes" })
            {
                string path = outputBase + suffix;
                try { if (File.Exists(path)) File.Delete(path); }
                catch (IOException error) { Debug.LogWarning($"PMX 중간 산출물 삭제 실패: {path} ({error.Message})"); }
                catch (UnauthorizedAccessException error) { Debug.LogWarning($"PMX 중간 산출물 삭제 실패: {path} ({error.Message})"); }
            }
        }

        // 중단한 변환기를 종료함. 이미 끝난 프로세스의 종료 실패는 무시해도 결과가 같음.
        private static void KillConverter(System.Diagnostics.Process process)
        {
            try { process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception error) { Debug.LogWarning($"PMX 변환기 종료 실패: {error.Message}"); }
        }

        /// <summary>
        /// PMX 디렉터리의 텍스처 파일을 상대 경로 그대로 관리 폴더로 복사한다.
        /// FBX 재질이 텍스처를 찾을 수 있게 한다.
        /// 사용자가 넓은 디렉터리를 고를 수 있으므로 깊이·개수 상한과
        /// 정션/읽기 불가 디렉터리 건너뛰기로 복사 범위를 제한한다.
        /// </summary>
        private static void CopyPmxTextures(string pmxPath, string targetDir)
        {
            const int MaxDepth = 4;
            const int MaxFiles = 512;
            string sourceDir = Path.GetDirectoryName(Path.GetFullPath(pmxPath));
            if (string.IsNullOrEmpty(sourceDir) || !Directory.Exists(sourceDir))
            {
                return; }
            var textureExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".png", ".jpg", ".jpeg", ".bmp", ".tga", ".dds", ".gif", ".spa", ".sph", ".toon", };
            string targetFull = Path.GetFullPath(targetDir);
            WalkTextureDirectories(sourceDir, targetFull, textureExts, MaxDepth, MaxFiles);
        }

        // 소스 디렉터리를 너비 우선으로 순회하며 텍스처를 복사함.
        private static void WalkTextureDirectories(
            string sourceDir, string targetFull, HashSet<string> textureExts,
            int maxDepth, int maxFiles)
        {
            var pending = new Stack<KeyValuePair<string, int>>();
            pending.Push(new KeyValuePair<string, int>(sourceDir, 0));
            int copied = 0;
            bool depthSkipped = false;
            while (pending.Count > 0)
            {
                KeyValuePair<string, int> item = pending.Pop();
                if (item.Value > maxDepth)
                {
                    depthSkipped = true;
                    continue; }
                if (!TryListTextureDirectory(item.Key, out string[] files, out string[] subdirs))
                {
                    continue; }
                if (!CopyTextureFiles(files, sourceDir, targetFull, textureExts, ref copied, maxFiles))
                {
                    return; }
                foreach (string sub in subdirs)
                {
                    var info = new DirectoryInfo(sub);
                    if (ShouldDescendInto(info, targetFull))
                    {
                        pending.Push(new KeyValuePair<string, int>(sub, item.Value + 1)); } } }
            if (depthSkipped)
            {
                Debug.LogWarning( $"PMX 텍스처 탐색 깊이 상한({maxDepth})을 넘는 폴더를 건너뛰었습니다: {sourceDir}"); } }

        static bool TryListTextureDirectory(string dir, out string[] files, out string[] subdirs)
        {
            try
            {
                files = Directory.GetFiles(dir);
                subdirs = Directory.GetDirectories(dir);
                return true;
            }
            catch (Exception exception)
            {
                files = null;
                subdirs = null;
                Debug.LogWarning($"PMX 텍스처 폴더를 읽을 수 없어 건너뜁니다: {dir} ({exception.Message})");
                return false;
            }
        }

        static bool CopyTextureFiles(
            string[] files, string sourceDir, string targetFull,
            HashSet<string> textureExts, ref int copied, int maxFiles)
        {
            foreach (string file in files)
            {
                if (!textureExts.Contains(Path.GetExtension(file)))
                {
                    continue;
                }
                if (++copied > maxFiles)
                {
                    Debug.LogWarning($"PMX 텍스처 복사 상한({maxFiles}개)에 도달했습니다: {sourceDir}");
                    return false;
                }
                try
                {
                    string relative = file.Substring(sourceDir.Length).TrimStart(
                        Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string dest = Path.Combine(targetFull, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Copy(file, dest, true);
                }
                catch (Exception exception)
                {
                    Debug.LogWarning($"PMX 텍스처 복사를 건너뜁니다: {file} ({exception.Message})");
                } }
            return true; }

        static bool ShouldDescendInto(DirectoryInfo info, string targetFull)
        {
            // 정션·심볼릭 링크는 순환 복사 위험이 있으므로 따라가지 않는다.
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }
            // 관리 폴더가 소스 트리 안에 있으면 자기 복사를 막는다.
            if (info.FullName.StartsWith(targetFull, StringComparison.OrdinalIgnoreCase) ||
                targetFull.StartsWith(info.FullName, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// 엔트리 삭제 시 임포트 사본 폴더를 정리한다. 실패해도 엔트리 삭제는 유지된다.
        /// </summary>
        public static void TryDeleteImportedCopy(string entryId)
        {
            if (string.IsNullOrEmpty(entryId))
            {
                return;
            }
            try
            {
                string assetPath = "Assets/" + IMPORTED_CHARACTERS_FOLDER + "/" +
                                   Path.GetFileName(entryId);
                if (UnityEditor.AssetDatabase.IsValidFolder(assetPath))
                {
                    UnityEditor.AssetDatabase.DeleteAsset(assetPath);
                }
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
        }
#else
        public static void TryDeleteImportedCopy(string entryId) { }
#endif

        private static void DestroyRoot(GameObject root)
        {
            if (root == null)
            {
                return;
            }
            if (Application.isPlaying)
            {
                Object.Destroy(root);
            }
            else
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
