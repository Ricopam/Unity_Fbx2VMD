using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.Settings
{
    public class RecordingCaptureResolutionTests
    {
        private const string ResolutionTypeName =
            "FbxMotion.FBXImporter.RecordingCaptureResolution, FbxMotion.FBXImporter";
        private const string PresetTypeName =
            "FbxMotion.FBXImporter.RecordingCaptureQualityPreset, FbxMotion.FBXImporter";
        private const BindingFlags StaticMethods = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        [Test]
        public void Given_RecordingCapturePresetIsUhd4K_When_CreatingPlan_Then_Uses3840By2160()
        {
            Type resolutionType = RequireType(ResolutionTypeName);
            Type presetType = RequireType(PresetTypeName);
            object preset = Enum.Parse(presetType, "Uhd4K");

            object plan = InvokeStatic(resolutionType, "CreatePlan", presetType, preset);

            Assert.That(GetMemberValue<int>(plan, "Width"), Is.EqualTo(3840));
            Assert.That(GetMemberValue<int>(plan, "Height"), Is.EqualTo(2160));
            Assert.That(GetMemberValue<int>(plan, "PixelCount"), Is.EqualTo(8294400));
        }

        [Test]
        public void Given_CustomPresetAndDimensions_When_CreatingPlan_Then_UsesClampedCustomDimensions()
        {
            Type resolutionType = RequireType(ResolutionTypeName);
            Type presetType = RequireType(PresetTypeName);
            object preset = Enum.Parse(presetType, "Custom");
            MethodInfo method = resolutionType.GetMethod(
                "CreatePlan",
                StaticMethods,
                binder: null,
                types: new[] { presetType, typeof(int), typeof(int) },
                modifiers: null);

            Assert.That(method, Is.Not.Null, "Expected custom-aware static CreatePlan overload.");

            object plan = method.Invoke(null, new object[] { preset, 32, 99999 });

            Assert.That(GetMemberValue<int>(plan, "Width"), Is.EqualTo(128));
            Assert.That(GetMemberValue<int>(plan, "Height"), Is.EqualTo(4320));
        }

        private static Type RequireType(string typeName)
        {
            Type type = Type.GetType(typeName);
            Assert.That(type, Is.Not.Null, $"{typeName} must exist.");
            return type;
        }

        private static object InvokeStatic(Type type, string methodName, Type parameterType, object argument)
        {
            return InvokeStatic(type, methodName, new[] { parameterType }, argument);
        }

        private static object InvokeStatic(
            Type type,
            string methodName,
            Type[] parameterTypes,
            params object[] arguments)
        {
            MethodInfo method = type.GetMethod(methodName, StaticMethods, null, parameterTypes, null);
            Assert.That(method, Is.Not.Null, $"Expected static method '{methodName}'.");
            return method.Invoke(null, arguments);
        }

        private static T GetMemberValue<T>(object target, string memberName)
        {
            PropertyInfo property = target.GetType().GetProperty(memberName, InstanceMembers);
            if (property != null)
            {
                return (T)property.GetValue(target);
            }

            FieldInfo field = target.GetType().GetField(memberName, InstanceMembers);
            Assert.That(field, Is.Not.Null, $"Expected field or property '{memberName}'.");
            return (T)field.GetValue(target);
        }
    }
}
