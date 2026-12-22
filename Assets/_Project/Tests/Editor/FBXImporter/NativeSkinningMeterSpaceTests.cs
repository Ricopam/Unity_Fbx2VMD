using FbxMotion.FBXImporter;
using NUnit.Framework;
using UnityEngine;

namespace Tests.Editor.FBXImporter
{
    public class NativeSkinningMeterSpaceTests
    {
        [Test]
        public void Given_UnitScale_When_Converting_Then_ReusesInputExactly()
        {
            var vertices = new[] { new Vector3(0.1f, 0.2f, 0.3f) };

            float metersPerLocalUnit = NativeSkinningMeterSpace.ResolveMetersPerLocalUnit(
                Vector3.one, out bool isUniform);

            Assert.That(isUniform, Is.True);
            Assert.That(metersPerLocalUnit, Is.EqualTo(1f));
            Assert.That(NativeSkinningMeterSpace.ToMeters(vertices, metersPerLocalUnit), Is.SameAs(vertices));
        }

        [TestCase(0.01f)]
        [TestCase(100f)]
        public void Given_UniformScale_When_RoundTripping_Then_PreservesLocalValue(float scale)
        {
            float metersPerLocalUnit = NativeSkinningMeterSpace.ResolveMetersPerLocalUnit(
                Vector3.one * scale, out bool isUniform);
            var local = new Vector3(12f, -3f, 0.5f);

            Vector3 meters = NativeSkinningMeterSpace.ToMeters(new[] { local }, metersPerLocalUnit)[0];

            Assert.That(isUniform, Is.True);
            Assert.That(metersPerLocalUnit, Is.EqualTo(scale));
            Assert.That(Vector3.Distance(meters, local * scale), Is.LessThan(0.000001f * scale));
            Assert.That(
                Vector3.Distance(NativeSkinningMeterSpace.ToLocal(meters, metersPerLocalUnit), local),
                Is.LessThan(0.00001f));
        }

        [Test]
        public void Given_NonUniformScale_When_Resolving_Then_UsesGeometricMeanAndFlags()
        {
            float metersPerLocalUnit = NativeSkinningMeterSpace.ResolveMetersPerLocalUnit(
                new Vector3(1f, 2f, 4f), out bool isUniform);

            Assert.That(isUniform, Is.False);
            Assert.That(metersPerLocalUnit, Is.EqualTo(2f).Within(0.0001f));
        }

        [Test]
        public void Given_DualQuaternionTranslation_When_Converting_Then_ScalesOnlyDual()
        {
            var transform = new NativeSkinningDualQuaternionTransform(
                new Vector4(0f, 0f, 0f, 1f), new Vector4(0.5f, 1f, 1.5f, 0f));

            NativeSkinningDualQuaternionTransform meters =
                NativeSkinningMeterSpace.ToMeters(new[] { transform }, 0.01f)[0];

            Assert.That(meters.Real, Is.EqualTo(transform.Real));
            Assert.That(Vector4.Distance(meters.Dual, transform.Dual * 0.01f), Is.LessThan(0.0000001f));
        }
    }
}
