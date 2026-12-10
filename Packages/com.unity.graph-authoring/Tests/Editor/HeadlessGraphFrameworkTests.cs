using NUnit.Framework;

namespace Unity.GraphAuthoring.Editor.Tests
{
    [TestFixture]
    class HeadlessGraphFrameworkTests : GraphFrameworkTests
    {
        protected override IGraph CreateGraph() => new Graph();
    }
}
