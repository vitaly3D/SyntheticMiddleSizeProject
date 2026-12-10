using System;
using NUnit.Framework;
using Unity.GraphAuthoring.Gtk.Editor;
using UnityEditor;

namespace Unity.GraphAuthoring.Editor.Tests
{
    [Serializable]
    class TestGtkGraphModel : BaseGtkGraphModel<GraphContext>
    {
    }

    class TestGtkGraphObject : BaseGtkGraphObject<TestGtkGraphModel>
    {
    }

    [TestFixture]
    class GtkGraphFrameworkTests : GraphFrameworkTests
    {
        protected override IGraph CreateGraph() => Track(TestGtkGraphObject.CreateInMemory<TestGtkGraphObject>());

        [Test]
        public void CreateNode_CanBeUndone()
        {
            m_Graph.CreateNode<TestConstantNodeDeclaration>();
            Assume.That(m_Graph.Nodes.Count, Is.EqualTo(1));

            Undo.PerformUndo();

            Assert.AreEqual(0, m_Graph.Nodes.Count);
        }

        [Test]
        public void Undo_MultipleLevels_RevertsEditsInReverseOrder()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            Assume.That(m_Graph.Connect(source.Id, "Value", target.Id, "In0"), Is.True);

            Undo.PerformUndo();
            Assert.AreEqual(2, m_Graph.Nodes.Count);
            Assert.AreEqual(0, m_Graph.Edges.Count);

            Undo.PerformUndo();
            Assert.AreEqual(1, m_Graph.Nodes.Count);
            Assert.IsTrue(m_Graph.TryGetNode(source.Id, out _));

            Undo.PerformUndo();
            Assert.AreEqual(0, m_Graph.Nodes.Count);
        }

        [Test]
        public void Connect_CanBeUndone()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            Assume.That(m_Graph.Connect(source.Id, "Value", target.Id, "In0"), Is.True);

            Undo.PerformUndo();

            Assert.AreEqual(2, m_Graph.Nodes.Count);
            Assert.AreEqual(0, m_Graph.Edges.Count);
        }
    }
}
