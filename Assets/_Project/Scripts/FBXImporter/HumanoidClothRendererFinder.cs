using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace FbxMotion.FBXImporter
{
    /// <summary>
    /// 씬의 천 시뮬레이션(MagicaCloth2.MagicaCloth) 컴포넌트가 원본으로 쓰는 렌더러를 찾음.
    /// FBXImporter 어셈블리는 천 시뮬레이션 어셈블리를 참조하지 않으므로 형식 이름으로 찾음.
    /// 매핑: MagicaCloth2.MagicaCloth.SerializeData(속성) → ClothSerializeData.sourceRenderers(필드, List&lt;Renderer&gt;).
    /// </summary>
    internal static class HumanoidClothRendererFinder
    {
        private const string ClothTypeName = "MagicaCloth2.MagicaCloth";
        private const string SerializeDataPropertyName = "SerializeData";
        private const string SourceRenderersFieldName = "sourceRenderers";

        internal static HashSet<Renderer> FindSimulatedRenderers()
        {
            var renderers = new HashSet<Renderer>();
            Type clothType = FindClothType();
            if (clothType == null) return renderers;
            PropertyInfo serializeData = clothType.GetProperty(SerializeDataPropertyName, BindingFlags.Instance | BindingFlags.Public);
            if (serializeData == null) return renderers;
            FieldInfo sources = serializeData.PropertyType.GetField(SourceRenderersFieldName, BindingFlags.Instance | BindingFlags.Public);
            if (sources == null) return renderers;
            foreach (UnityEngine.Object cloth in UnityEngine.Object.FindObjectsByType(clothType, FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!(sources.GetValue(serializeData.GetValue(cloth)) is IEnumerable list)) continue;
                foreach (object item in list)
                    if (item is Renderer renderer && renderer != null) renderers.Add(renderer);
            }
            return renderers;
        }

        private static Type FindClothType()
        {
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type type = assembly.GetType(ClothTypeName, false);
                if (type != null) return type;
            }
            return null;
        }
    }
}
