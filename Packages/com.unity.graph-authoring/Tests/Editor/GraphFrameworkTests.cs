using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Unity.GraphAuthoring.Editor.Tests
{
    // ── Test-only node declarations ──────────────────────────────────────────────
    // These use struct states whose members are public fields (not auto-properties), so
    // Unity's serializer actually persists them, as the GTK graph does when recording undo.

    // A node with a float output and no inputs. Useful as an edge source.
    internal class TestConstantNodeDeclaration : INodeDeclaration<StructGraphNodeState<TestConstantNodeDeclaration.State>>
    {
        [Serializable]
        public struct State
        {
            public float Value;
        }

        public StructGraphNodeState<State> DefaultState => new StructGraphNodeState<State>(new State { Value = 1f });

        public void GetPorts(StructGraphNodeState<State> state, IInputPortCollection inputPorts, IOutputPortCollection outputPorts)
        {
            outputPorts.Add("Value", typeof(float), allowsMultipleLinks: true);
        }
    }

    // A node whose number of float inputs is driven by its state, plus a single float output.
    internal class TestMathNodeDeclaration : INodeDeclaration<StructGraphNodeState<TestMathNodeDeclaration.State>>
    {
        [Serializable]
        public struct State
        {
            public int InputCount;
        }

        public StructGraphNodeState<State> DefaultState => new StructGraphNodeState<State>(new State { InputCount = 2 });

        public void GetPorts(StructGraphNodeState<State> state, IInputPortCollection inputPorts, IOutputPortCollection outputPorts)
        {
            var structState = state.StructState;
            for (int i = 0; i < structState.InputCount; i++)
                inputPorts.Add($"In{i}", allowsMultipleLinks: false, 0f);

            outputPorts.Add("Out", typeof(float), allowsMultipleLinks: true);
        }
    }

    // A node with an input and an output sharing a name, like the ports of an inout function parameter.
    internal class TestInOutNodeDeclaration : INodeDeclaration<StructGraphNodeState<TestInOutNodeDeclaration.State>>
    {
        [Serializable]
        public struct State
        {
            public int Unused;
        }

        public StructGraphNodeState<State> DefaultState => new StructGraphNodeState<State>(default);

        public void GetPorts(StructGraphNodeState<State> state, IInputPortCollection inputPorts, IOutputPortCollection outputPorts)
        {
            inputPorts.Add("Color", allowsMultipleLinks: false, 0f);
            outputPorts.Add("Color", typeof(float), allowsMultipleLinks: true);
        }
    }

    // A node with int ports, used to test that connections reject mismatched value types.
    internal class TestIntNodeDeclaration : INodeDeclaration<StructGraphNodeState<TestIntNodeDeclaration.State>>
    {
        [Serializable]
        public struct State
        {
            public int Unused;
        }

        public StructGraphNodeState<State> DefaultState => new StructGraphNodeState<State>(default);

        public void GetPorts(StructGraphNodeState<State> state, IInputPortCollection inputPorts, IOutputPortCollection outputPorts)
        {
            inputPorts.Add("IntIn", allowsMultipleLinks: false, 0);
            outputPorts.Add("IntOut", typeof(int), allowsMultipleLinks: true);
        }
    }

    abstract class GraphFrameworkTests
    {
        protected IGraph m_Graph;
        readonly List<UnityEngine.Object> m_ObjectsToDestroy = new();

        protected abstract IGraph CreateGraph();

        [SetUp]
        public void SetUp()
        {
            m_Graph = CreateGraph();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in m_ObjectsToDestroy)
            {
                if (obj != null)
                    UnityEngine.Object.DestroyImmediate(obj);
            }
            m_ObjectsToDestroy.Clear();
        }

        protected T Track<T>(T obj) where T : UnityEngine.Object
        {
            m_ObjectsToDestroy.Add(obj);
            return obj;
        }

        // ── Node creation ────────────────────────────────────────────────────────

        [Test]
        public void CreateNode_Generic_AddsNodeWithValidId()
        {
            var node = m_Graph.CreateNode<TestConstantNodeDeclaration>();

            Assert.IsNotNull(node);
            Assert.IsTrue(node.Id.IsValid);
            Assert.AreEqual(1, m_Graph.Nodes.Count);
            Assert.IsTrue(m_Graph.TryGetNode(node.Id, out var found));
            Assert.AreSame(node, found);
        }

        [Test]
        public void CreateNode_ByType_ResolvesDeclaration()
        {
            var node = m_Graph.CreateNode(typeof(TestMathNodeDeclaration));

            Assert.IsInstanceOf<TestMathNodeDeclaration>(node.Declaration);
        }

        [Test]
        public void CreateNode_PopulatesPortsFromDeclaration()
        {
            var node = m_Graph.CreateNode<TestMathNodeDeclaration>();

            // DefaultState has InputCount == 2, plus the single "Out" output.
            Assert.AreEqual(2, node.InputPorts.Count);
            Assert.AreEqual(1, node.OutputPorts.Count);
            Assert.IsTrue(node.TryGetInputPort("In0", out var input));
            Assert.AreEqual(IPort.PortDirection.Input, input.Direction);
            Assert.IsTrue(node.TryGetOutputPort("Out", out var output));
            Assert.AreEqual(IPort.PortDirection.Output, output.Direction);
        }

        [Test]
        public void CreateNode_WithCustomState_DerivesPortsFromThatState()
        {
            var state = new StructGraphNodeState<TestMathNodeDeclaration.State>(
                new TestMathNodeDeclaration.State { InputCount = 4 });

            var node = m_Graph.CreateNode<TestMathNodeDeclaration>(state);

            Assert.AreEqual(4, node.InputPorts.Count);
        }

        [Test]
        public void CreateNode_AssignsUniqueIds()
        {
            var a = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var b = m_Graph.CreateNode<TestConstantNodeDeclaration>();

            Assert.AreNotEqual(a.Id, b.Id);
            Assert.AreEqual(2, m_Graph.Nodes.Count);
        }

        [Test]
        public void CreateNode_AfterDelete_DoesNotReuseId()
        {
            var a = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var b = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            Assume.That(m_Graph.DeleteNode(b.Id), Is.True);

            var c = m_Graph.CreateNode<TestConstantNodeDeclaration>();

            Assert.AreNotEqual(a.Id, c.Id);
            Assert.AreNotEqual(b.Id, c.Id);
        }

        // ── Node deletion ──────────────────────────────────────────────────────────

        [Test]
        public void DeleteNode_RemovesNode()
        {
            var node = m_Graph.CreateNode<TestConstantNodeDeclaration>();

            Assert.IsTrue(m_Graph.DeleteNode(node.Id));
            Assert.IsFalse(m_Graph.TryGetNode(node.Id, out _));
            Assert.AreEqual(0, m_Graph.Nodes.Count);
        }

        [Test]
        public void DeleteNode_UnknownId_ReturnsFalse()
        {
            Assert.IsFalse(m_Graph.DeleteNode(GraphNodeId.Invalid));
        }

        [Test]
        public void DeleteNode_AlsoRemovesConnectedEdges()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            m_Graph.Connect(source.Id, "Value", target.Id, "In0");
            Assert.AreEqual(1, m_Graph.Edges.Count);

            m_Graph.DeleteNode(target.Id);

            Assert.AreEqual(0, m_Graph.Edges.Count);
            Assert.IsFalse(m_Graph.IsConnected(source.Id, "Value", target.Id, "In0"));
        }

        // ── Connecting ──────────────────────────────────────────────────────────────

        [Test]
        public void Connect_MatchingPorts_Succeeds()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();

            Assert.IsTrue(m_Graph.CanConnect(source.Id, "Value", target.Id, "In0"));
            Assert.IsTrue(m_Graph.Connect(source.Id, "Value", target.Id, "In0"));
            Assert.AreEqual(1, m_Graph.Edges.Count);
            Assert.IsTrue(m_Graph.IsConnected(source.Id, "Value", target.Id, "In0"));
        }

        [Test]
        public void Connect_OutputToOutput_Fails()
        {
            var a = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var b = m_Graph.CreateNode<TestConstantNodeDeclaration>();

            Assert.IsFalse(m_Graph.CanConnect(a.Id, "Value", b.Id, "Value"));
            Assert.IsFalse(m_Graph.Connect(a.Id, "Value", b.Id, "Value"));
        }

        [Test]
        public void Connect_InputAsSource_Fails()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();

            // "In0" is an input, so it cannot be the source endpoint of an edge.
            Assert.IsFalse(m_Graph.CanConnect(target.Id, "In0", source.Id, "Value"));
        }

        [Test]
        public void Connect_MismatchedValueTypes_Fails()
        {
            var floatSource = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var intTarget = m_Graph.CreateNode<TestIntNodeDeclaration>();

            Assert.IsFalse(m_Graph.CanConnect(floatSource.Id, "Value", intTarget.Id, "IntIn"));
            Assert.IsFalse(m_Graph.Connect(floatSource.Id, "Value", intTarget.Id, "IntIn"));
        }

        [Test]
        public void Connect_UnknownNodeOrPort_Fails()
        {
            var node = m_Graph.CreateNode<TestMathNodeDeclaration>();

            Assert.IsFalse(m_Graph.Connect(GraphNodeId.Invalid, "Out", node.Id, "In0"));
            Assert.IsFalse(m_Graph.Connect(node.Id, "DoesNotExist", node.Id, "In0"));
        }

        [Test]
        public void Connect_OutputWithMultipleLinks_AllowsFanOut()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();

            Assert.IsTrue(m_Graph.Connect(source.Id, "Value", target.Id, "In0"));
            Assert.IsTrue(m_Graph.Connect(source.Id, "Value", target.Id, "In1"));

            Assert.AreEqual(2, m_Graph.Edges.Count);
            Assert.AreEqual(2, source.GetEdgesForOutputPort("Value").Count);
        }

        [Test]
        public void Connect_SameEdgeTwice_Fails()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            Assume.That(m_Graph.Connect(source.Id, "Value", target.Id, "In0"), Is.True);

            Assert.IsFalse(m_Graph.Connect(source.Id, "Value", target.Id, "In0"));
            Assert.AreEqual(1, m_Graph.Edges.Count);
        }

        [Test]
        public void CanConnect_OccupiedSingleLinkInput_ReturnsTrue()
        {
            var first = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var second = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            Assume.That(m_Graph.Connect(first.Id, "Value", target.Id, "In0"), Is.True);

            Assert.IsTrue(m_Graph.CanConnect(second.Id, "Value", target.Id, "In0"));
        }

        [Test]
        public void Connect_SecondSourceToSingleLinkInput_ReplacesExistingEdge()
        {
            var first = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var second = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            Assume.That(m_Graph.Connect(first.Id, "Value", target.Id, "In0"), Is.True);

            Assert.IsTrue(m_Graph.Connect(second.Id, "Value", target.Id, "In0"));
            Assert.AreEqual(1, m_Graph.Edges.Count);
            Assert.IsTrue(m_Graph.IsConnected(second.Id, "Value", target.Id, "In0"));
            Assert.IsFalse(m_Graph.IsConnected(first.Id, "Value", target.Id, "In0"));
        }

        // ── Disconnecting ─────────────────────────────────────────────────────────

        [Test]
        public void Disconnect_ByEndpoints_RemovesEdge()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            m_Graph.Connect(source.Id, "Value", target.Id, "In0");

            var sourceEndpoint = new EdgeEndpoint(source.Id, "Value");
            var targetEndpoint = new EdgeEndpoint(target.Id, "In0");
            Assert.IsTrue(m_Graph.Disconnect(sourceEndpoint, targetEndpoint));

            Assert.AreEqual(0, m_Graph.Edges.Count);
            Assert.IsFalse(m_Graph.IsConnected(sourceEndpoint, targetEndpoint));
        }

        [Test]
        public void Disconnect_ByEdge_RemovesEdge()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            m_Graph.Connect(source.Id, "Value", target.Id, "In0");

            Edge edge = default;
            foreach (var e in m_Graph.Edges)
                edge = e;

            Assert.IsTrue(m_Graph.Disconnect(edge));
            Assert.AreEqual(0, m_Graph.Edges.Count);
        }

        [Test]
        public void Disconnect_UnknownEdge_ReturnsFalse()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();

            var edge = new Edge(new EdgeEndpoint(source.Id, "Value"), new EdgeEndpoint(target.Id, "In0"));
            Assert.IsFalse(m_Graph.Disconnect(edge));
        }

        [Test]
        public void Disconnect_ByEndpoint_RemovesAllEdgesOnThatPort()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            m_Graph.Connect(source.Id, "Value", target.Id, "In0");
            m_Graph.Connect(source.Id, "Value", target.Id, "In1");

            Assert.IsTrue(m_Graph.Disconnect(new EdgeEndpoint(source.Id, "Value")));
            Assert.AreEqual(0, m_Graph.Edges.Count);
        }

        [Test]
        public void Disconnect_ByInputEndpoint_RemovesEdge()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            m_Graph.Connect(source.Id, "Value", target.Id, "In0");
            Assume.That(m_Graph.Edges.Count, Is.EqualTo(1));

            Assert.IsTrue(m_Graph.Disconnect(new EdgeEndpoint(target.Id, "In0")));
            Assert.AreEqual(0, m_Graph.Edges.Count);
            Assert.IsFalse(m_Graph.IsConnected(source.Id, "Value", target.Id, "In0"));
        }

        [Test]
        public void Disconnect_ByNode_RemovesAllEdgesTouchingNode()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            m_Graph.Connect(source.Id, "Value", target.Id, "In0");
            m_Graph.Connect(source.Id, "Value", target.Id, "In1");

            Assert.IsTrue(m_Graph.Disconnect(target.Id));
            Assert.AreEqual(0, m_Graph.Edges.Count);
        }

        // ── Same-named input and output ─────────────────────────────────────────────

        [Test]
        public void Connect_FromOutputSharingNameWithInput_Succeeds()
        {
            var inOut = m_Graph.CreateNode<TestInOutNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();

            Assert.IsTrue(m_Graph.Connect(inOut.Id, "Color", target.Id, "In0"));
        }

        [Test]
        public void Connect_ToSingleLinkInputSharingNameWithOutput_KeepsOutputEdges()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var otherSource = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var inOut = m_Graph.CreateNode<TestInOutNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            Assume.That(m_Graph.Connect(source.Id, "Value", inOut.Id, "Color"), Is.True);
            Assume.That(m_Graph.Connect(inOut.Id, "Color", target.Id, "In0"), Is.True);

            Assert.IsTrue(m_Graph.Connect(otherSource.Id, "Value", inOut.Id, "Color"));
            Assert.IsFalse(m_Graph.IsConnected(source.Id, "Value", inOut.Id, "Color"));
            Assert.IsTrue(m_Graph.IsConnected(inOut.Id, "Color", target.Id, "In0"));
        }

        [Test]
        public void Disconnect_ByNode_RemovesEdgesOfSameNamedInputAndOutput()
        {
            var source = m_Graph.CreateNode<TestConstantNodeDeclaration>();
            var inOut = m_Graph.CreateNode<TestInOutNodeDeclaration>();
            var target = m_Graph.CreateNode<TestMathNodeDeclaration>();
            Assume.That(m_Graph.Connect(source.Id, "Value", inOut.Id, "Color"), Is.True);
            Assume.That(m_Graph.Connect(inOut.Id, "Color", target.Id, "In0"), Is.True);

            Assert.IsTrue(m_Graph.Disconnect(inOut.Id));
            Assert.AreEqual(0, m_Graph.Edges.Count);
        }
    }
}
