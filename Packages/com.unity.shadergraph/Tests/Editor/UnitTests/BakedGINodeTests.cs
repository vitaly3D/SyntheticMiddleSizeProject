using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEditor.ShaderGraph.Internal;
using UnityEditor.ShaderGraph.Serialization;

namespace UnityEditor.ShaderGraph.UnitTests
{
    [TestFixture]
    class BakedGINodeTests
    {
        const int k_RemovedDynamicUVSlotId = 4;

        // Other fixtures in this assembly replace the log handler without restoring it, which hides logs from LogAssert
        static ILogHandler s_DefaultLogHandler;
        ILogHandler m_PreviousLogHandler;

        [InitializeOnLoadMethod]
        static void CaptureDefaultLogHandler()
        {
            s_DefaultLogHandler = Debug.unityLogger.logHandler;
        }

        [SetUp]
        public void SetUp()
        {
            m_PreviousLogHandler = Debug.unityLogger.logHandler;
            Debug.unityLogger.logHandler = s_DefaultLogHandler;
        }

        [TearDown]
        public void TearDown()
        {
            Debug.unityLogger.logHandler = m_PreviousLogHandler;
        }

        // Builds a graph as it was saved before the Dynamic UV port was removed.
        static string SaveLegacyGraph(bool connectDynamicUV)
        {
            var graph = new GraphData();
            graph.AddContexts();
            var bakedGI = new BakedGINode();
            graph.AddNode(bakedGI);
            bakedGI.AddSlot(new UVMaterialSlot(k_RemovedDynamicUVSlotId, "DynamicUV", "DynamicUV", UVChannel.UV2));

            if (connectDynamicUV)
            {
                var uv = new Vector2Node();
                graph.AddNode(uv);
                graph.Connect(uv.GetSlotReference(Vector2Node.OutputSlotId), bakedGI.GetSlotReference(k_RemovedDynamicUVSlotId));
                Assert.AreEqual(1, graph.edges.Count(), "Expected the legacy edge to the Dynamic UV slot.");
            }

            return MultiJson.Serialize(graph);
        }

        static GraphData Load(string json)
        {
            var graph = new GraphData();
            MultiJson.Deserialize(graph, json);
            graph.ValidateGraph();
            return graph;
        }

        [Test]
        public void Deserialize_ConnectedDynamicUV_RemovesSlotAndEdgeWithWarning()
        {
            var json = SaveLegacyGraph(connectDynamicUV: true);

            LogAssert.Expect(LogType.Warning, BakedGINode.kDynamicUVRemovedWarning);
            var graph = Load(json);

            LogAssert.NoUnexpectedReceived();
            var node = graph.GetNodes<BakedGINode>().Single();
            Assert.IsNull(node.FindSlot<MaterialSlot>(k_RemovedDynamicUVSlotId));
            CollectionAssert.IsEmpty(graph.edges);
            Assert.AreEqual(1, graph.GetNodes<Vector2Node>().Count(), "Only the edge is removed, not the connected node.");
        }

        [Test]
        public void Deserialize_UnconnectedDynamicUV_RemovesSlotWithoutLogs()
        {
            var graph = Load(SaveLegacyGraph(connectDynamicUV: false));

            LogAssert.NoUnexpectedReceived();
            var node = graph.GetNodes<BakedGINode>().Single();
            Assert.IsNull(node.FindSlot<MaterialSlot>(k_RemovedDynamicUVSlotId));
        }

        [Test]
        public void NewNode_DoesNotRequireUV2()
        {
            var graph = new GraphData();
            var node = new BakedGINode();
            graph.AddNode(node);

            Assert.IsNull(node.FindSlot<MaterialSlot>(k_RemovedDynamicUVSlotId));
            Assert.IsTrue(node.RequiresMeshUV(UVChannel.UV1));
            Assert.IsFalse(node.RequiresMeshUV(UVChannel.UV2));
        }

        [Test]
        public void GenerateNodeCode_PassesZeroDynamicLightmapUV()
        {
            var graph = new GraphData();
            var node = new BakedGINode();
            graph.AddNode(node);

            var sb = new ShaderStringBuilder();
            node.GenerateNodeCode(sb, GenerationMode.ForReals);

            StringAssert.Contains("SHADERGRAPH_BAKED_GI(", sb.ToString());
            StringAssert.Contains("$precision2(0, 0)", sb.ToString());
        }
    }
}
