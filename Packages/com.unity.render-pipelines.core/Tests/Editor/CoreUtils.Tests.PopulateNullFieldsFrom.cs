using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.Rendering;

namespace UnityEditor.Rendering.Tests
{
    partial class CoreUtilsTests
    {
        class PopulateNullFieldsData
        {
            public string scalar;
            public string[] array;
            public List<string> list;
        }

        [Test]
        public void PopulateNullFieldsFrom_FillsNullCollectionElementsInTarget_AndLeavesSourceUnchanged()
        {
            var source = new PopulateNullFieldsData
            {
                array = new[] { "sourceA", "sourceB" },
                list = new List<string> { "sourceA", "sourceB" }
            };
            var target = new PopulateNullFieldsData
            {
                array = new[] { "targetA", null },
                list = new List<string> { "targetA", null }
            };

            CoreUtils.PopulateNullFieldsFrom(source, target);

            Assert.That(target.array, Is.EqualTo(new[] { "targetA", "sourceB" }));
            Assert.That(target.list, Is.EqualTo(new[] { "targetA", "sourceB" }));
            Assert.That(source.array, Is.EqualTo(new[] { "sourceA", "sourceB" }));
            Assert.That(source.list, Is.EqualTo(new[] { "sourceA", "sourceB" }));
        }

        [Test]
        public void PopulateNullFieldsFrom_FillsNullScalarFieldInTarget()
        {
            var source = new PopulateNullFieldsData { scalar = "source" };
            var target = new PopulateNullFieldsData();

            CoreUtils.PopulateNullFieldsFrom(source, target);

            Assert.That(target.scalar, Is.EqualTo("source"));
        }

        [Test]
        public void PopulateNullFieldsFrom_KeepsNonNullScalarFieldInTarget()
        {
            var source = new PopulateNullFieldsData { scalar = "source" };
            var target = new PopulateNullFieldsData { scalar = "target" };

            CoreUtils.PopulateNullFieldsFrom(source, target);

            Assert.That(target.scalar, Is.EqualTo("target"));
        }
    }
}
