using System.Linq;
using NUnit.Framework;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.Graphing;
using UnityEngine;
using static UnityEditor.ShaderGraph.ProviderSystem.Tests.LocalProviderTestInterface;

namespace UnityEditor.ShaderGraph.ProviderSystem.Tests
{
    // Undo and redo the way the window does: Unity restores the graph object, then the graph is replaced from it.
    [TestFixture]
    class LocalProviderUndoTests : LocalProviderFixture
    {
        GraphObject m_GraphObject;

        GraphData graph => m_GraphObject.graph;

        [SetUp]
        public void SetUp()
        {
            Undo.ClearAll();
            m_GraphObject = InterfaceGraphObject();
        }

        [TearDown]
        public void TearDown()
        {
            Undo.ClearAll();
            Object.DestroyImmediate(m_GraphObject);
        }

        void Record(string actionName)
        {
            Undo.IncrementCurrentGroup();
            m_GraphObject.RegisterCompleteObjectUndo(actionName);
        }

        void PerformUndo()
        {
            Undo.PerformUndo();
            if (m_GraphObject.wasUndoRedoPerformed)
                m_GraphObject.HandleUndoRedo();
        }

        void PerformRedo()
        {
            Undo.PerformRedo();
            if (m_GraphObject.wasUndoRedoPerformed)
                m_GraphObject.HandleUndoRedo();
        }

        string[] OutputKeys() => graph.GetNodes<VirtualFunctionOutputNode>().Select(o => o.providerKey).OrderBy(k => k).ToArray();

        IProvider<IVirtualFunction> Function(string key) => LocalProviderTestInterface.Function(graph, key);

        int InputToOutputEdges() => graph.edges.Count(e => e.outputSlot.node is VirtualFunctionInputNode && e.inputSlot.node is VirtualFunctionOutputNode);

        void AssertEveryVirtualFunctionNodeResolves()
        {
            foreach (var node in graph.GetNodes<AbstractVirtualFunctionNode>())
                Assert.AreSame(Function(node.providerKey), node.Provider, node.name);
        }

        void AssertEveryStructNodeResolves()
        {
            foreach (var node in graph.GetNodes<AbstractStructNode>())
                Assert.AreSame(PartialStruct(graph, node.providerKey), node.Provider, node.name);
        }

        [Test]
        public void AddingANode_UndoesAndRedoes()
        {
            Record("Add Input");
            AddNode<VirtualFunctionInputNode>(graph, kSurface);

            PerformUndo();
            CollectionAssert.IsEmpty(graph.GetNodes<VirtualFunctionInputNode>());

            PerformRedo();
            Assert.AreEqual(1, graph.GetNodes<VirtualFunctionInputNode>().Count());
            AssertEveryVirtualFunctionNodeResolves();
        }

        [Test]
        public void EnsureBaseCall_UndoesAndRedoes_AndNodesFollowTheRestoredProvider()
        {
            Record("Don't Ensure Base Call");
            graph.SetEnsureBaseCall(kSurface, false);

            PerformUndo();
            Assert.IsTrue(Function(kSurface).Definition.EnsureBaseCall);
            AssertEveryVirtualFunctionNodeResolves();

            PerformRedo();
            Assert.IsFalse(Function(kSurface).Definition.EnsureBaseCall);
            AssertEveryVirtualFunctionNodeResolves();
        }

        [Test]
        public void PartialStructCustomFields_UndoesAndRedoes_AndNodesFollowTheRestoredProvider()
        {
            AddStructNode<StructMakeNode>(graph);

            Record("Change Custom Fields");
            graph.SetPartialStructCustomFields(kVaryings, new[] { Custom("fog", "half") });

            PerformUndo();
            CollectionAssert.DoesNotContain(SlotNames(graph.GetNodes<StructMakeNode>().Single(), true), "fog");
            AssertEveryStructNodeResolves();

            PerformRedo();
            CollectionAssert.Contains(SlotNames(graph.GetNodes<StructMakeNode>().Single(), true), "fog");
            AssertEveryStructNodeResolves();
        }

        [Test]
        public void AddingAStructNode_UndoesAndRedoes()
        {
            Record("Add UserVaryings Break");
            AddStructNode<StructBreakNode>(graph);

            PerformUndo();
            CollectionAssert.IsEmpty(graph.GetNodes<AbstractStructNode>());

            PerformRedo();
            Assert.AreEqual(1, graph.GetNodes<StructBreakNode>().Count());
            AssertEveryStructNodeResolves();
        }

        [Test]
        public void ConvertingAStructNode_UndoesAndRedoes()
        {
            var make = AddStructNode<StructMakeNode>(graph);

            Record("Convert To Composite");
            graph.ReplaceNode(make, make.ConversionTargets().OfType<StructCompositeNode>().Single());

            PerformUndo();
            Assert.AreEqual(1, graph.GetNodes<StructMakeNode>().Count());
            CollectionAssert.IsEmpty(graph.GetNodes<StructCompositeNode>());
            AssertEveryStructNodeResolves();

            PerformRedo();
            CollectionAssert.IsEmpty(graph.GetNodes<StructMakeNode>());
            Assert.AreEqual(1, graph.GetNodes<StructCompositeNode>().Count());
            AssertEveryStructNodeResolves();
        }

        [Test]
        public void AddingAPropertyReference_UndoesAndRedoes()
        {
            Record("Add Base color");
            AddPropertyReferenceNode(graph);

            PerformUndo();
            CollectionAssert.IsEmpty(graph.GetNodes<PropertyReferenceNode>());

            PerformRedo();
            Assert.AreSame(PropertyReference(graph), graph.GetNodes<PropertyReferenceNode>().Single().Provider);
        }

        [Test]
        public void PickingAnotherInterface_UndoesAndRedoes()
        {
            Write(kSurfaceFunction + kLightFunction,
                kOtherPath, kOtherName);
            var vertexInput = AddNode<VirtualFunctionInputNode>(graph, kVertex);
            var surface = Output(graph, kSurface);
            graph.Connect(Slot(vertexInput, "positionOS", false).slotReference, Slot(surface, "albedo", true).slotReference);
            graph.virtualFunctionStacks.Single(s => s.context == "Vertex").position = new Vector2(10, 20);

            Record("Change Shader Interface");
            graph.SetShaderInterface(Interface(kOtherPath, kOtherName));

            PerformUndo();
            Assert.AreEqual(kName, graph.shaderInterface.Info.ProviderKey);
            CollectionAssert.AreEqual(new[] { kSurface, kTint, kVertex }, OutputKeys());
            Assert.AreEqual(1, graph.GetNodes<VirtualFunctionInputNode>().Count());
            CollectionAssert.AreEqual(new[] { "Vertex", "Fragment", "" }, StackContexts(graph));
            Assert.AreEqual(new Vector2(10, 20), graph.virtualFunctionStacks.Single(s => s.context == "Vertex").position);
            Assert.AreEqual(1, InputToOutputEdges());
            AssertEveryVirtualFunctionNodeResolves();

            PerformRedo();
            CollectionAssert.AreEqual(
                new[] { kLight, kSurface, kTint, kVertex },
                OutputKeys());
            Assert.IsTrue(graph.GetNodes<VirtualFunctionInputNode>().Single().isOrphaned);
            Assert.AreEqual(1, InputToOutputEdges());
            CollectionAssert.AreEqual(new[] { "Fragment", "Vertex", "" }, StackContexts(graph));
        }

        [Test]
        public void LeavingTheMode_UndoesAndRedoes()
        {
            AddNode<VirtualFunctionInputNode>(graph, kSurface);

            Undo.IncrementCurrentGroup();
            graph.SwitchShaderInterfaceMode(false);

            PerformUndo();
            Assert.IsTrue(graph.isShaderInterfaceMode);
            Assert.AreEqual(3, OutputKeys().Length);
            Assert.IsFalse(graph.GetNodes<VirtualFunctionInputNode>().Single().isOrphaned);

            PerformRedo();
            Assert.IsFalse(graph.isShaderInterfaceMode);
            CollectionAssert.IsEmpty(graph.GetNodes<VirtualFunctionOutputNode>());
        }

        [Test]
        public void DeletingAnOrphanOutputNode_Undoes_BackIntoItsStack()
        {
            Write(kSurfaceFunction + kTintFunction);
            Reload(graph);
            var orphan = Output(graph, kVertex);

            Record("Remove Elements");
            graph.RemoveElements(new AbstractMaterialNode[] { orphan }, new IEdge[0], new GroupData[0], new StickyNoteData[0]);
            Assert.AreEqual(2, OutputKeys().Length);

            PerformUndo();
            Assert.IsTrue(Output(graph, kVertex).isOrphaned);
            Assert.AreEqual("Vertex", StackOf(graph, kVertex));
        }

        [Test]
        public void MovingAStack_Undoes()
        {
            graph.virtualFunctionStacks[0].position = new Vector2(10, 20);

            Record("Move Elements");
            graph.virtualFunctionStacks[0].position = new Vector2(300, 400);

            PerformUndo();
            Assert.AreEqual(new Vector2(10, 20), graph.virtualFunctionStacks[0].position);
        }

        [Test]
        public void UndoAfterAReloadAddedAFunction_KeepsOneOutputNodePerFunction()
        {
            Record("Add Input");
            AddNode<VirtualFunctionInputNode>(graph, kSurface);
            Write(kDefault + kLightFunction);
            Reload(graph);
            Assert.AreEqual(4, OutputKeys().Length);

            PerformUndo();
            CollectionAssert.AreEqual(new[] { kLight, kSurface, kTint, kVertex }, OutputKeys());

            PerformRedo();
            Assert.AreEqual(4, OutputKeys().Length);
            AssertEveryVirtualFunctionNodeResolves();
        }

        [Test]
        public void RepeatedUndoAndRedo_DoesNotAccumulateNodes()
        {
            Record("Add Base");
            AddNode<VirtualFunctionBaseNode>(graph, kSurface);

            for (int i = 0; i < 3; ++i)
            {
                PerformUndo();
                PerformRedo();
            }

            Assert.AreEqual(3, OutputKeys().Length);
            Assert.AreEqual(1, graph.GetNodes<VirtualFunctionBaseNode>().Count());
            Assert.AreEqual(3, graph.virtualFunctionStacks.Sum(s => s.providerKeys.Count));
        }
    }
}
