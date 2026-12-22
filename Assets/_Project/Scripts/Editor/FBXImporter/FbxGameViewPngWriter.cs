using System;
using System.IO;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// Main Camera가 보는 화면을 지정 크기의 PNG로 저장함. 근거 캡처 도구들이 같이 씀.
    /// </summary>
    internal static class FbxGameViewPngWriter
    {
        internal static void Write(string file, int width = 1280,
            int height = 720, bool excludeUi = false)
        {
            Camera camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("Main Camera가 없습니다.");
            var renderTexture = new RenderTexture(width, height, 24);
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            Canvas[] canvases = excludeUi
                ? UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.InstanceID) : Array.Empty<Canvas>();
            bool[] canvasStates = new bool[canvases.Length];
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            try
            {
                for (int index = 0; index < canvases.Length; index++)
                {
                    canvasStates[index] = canvases[index].enabled;
                    canvases[index].enabled = false;
                }
                camera.targetTexture = renderTexture;
                camera.Render();
                RenderTexture.active = renderTexture;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
                File.WriteAllBytes(file, texture.EncodeToPNG());
            }
            finally
            {
                for (int index = 0; index < canvases.Length; index++)
                    if (canvases[index] != null) canvases[index].enabled = canvasStates[index];
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                renderTexture.Release();
                UnityEngine.Object.Destroy(renderTexture);
                UnityEngine.Object.Destroy(texture);
            }
        }
    }
}
