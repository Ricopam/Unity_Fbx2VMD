using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine.TestRunner;

[assembly: TestRunCallback(typeof(Tests.Editor.LeakedSceneReset))]

namespace Tests.Editor
{
    /// <summary>
    /// 테스트 클래스가 씬을 열어 둔 채 끝나면 실행기 기본 씬으로 되돌림.
    /// 열린 씬의 바닥 충돌체가 남으면 뒤 클래스의 재생 테스트가 접지 보정을 받아 자세가 달라짐
    /// (전체 실행에서만 실패하던 순서 의존의 원인, 2026-12-09 재현).
    /// </summary>
    public sealed class LeakedSceneReset : ITestRunCallback
    {
        public void RunStarted(ITest testsToRun)
        {
        }

        public void RunFinished(ITestResult testResults)
        {
        }

        public void TestStarted(ITest test)
        {
        }

        public void TestFinished(ITestResult result)
        {
            // 같은 클래스 안에서 앞 테스트가 연 씬을 이어 쓰는 흐름은 건드리지 않게 클래스가 끝날 때만 되돌림.
            // Play 중에는 편집기 씬을 새로 만들 수 없으므로 PlayMode 실행에서는 아무것도 하지 않음.
            bool isEditModeRun = !UnityEngine.Application.isPlaying;
            if (isEditModeRun && result.Test is TestFixture && HasLeakedScene())
            {
                // 실행기가 EditMode 시작 때 만드는 씬(카메라·조명)과 같은 구성으로 되돌려 시작 조건을 맞춤.
                EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            }
        }

        // 테스트 실행기가 준비한 씬은 저장 경로가 없는 씬 하나임. 경로가 있거나 여러 개면 테스트가 연 것.
        // 한계: 경로 없는 씬에 테스트가 남긴 오브젝트는 여기서 치우지 않음(만든 테스트가 직접 정리).
        private static bool HasLeakedScene()
        {
            return SceneManager.sceneCount != 1 ||
                !string.IsNullOrEmpty(SceneManager.GetActiveScene().path);
        }
    }
}
