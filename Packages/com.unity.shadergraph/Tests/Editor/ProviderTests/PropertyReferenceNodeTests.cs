using System.Linq;
using NUnit.Framework;
using UnityEditor.Graphing;
using UnityEditor.Graphing.Util;
using UnityEditor.ShaderGraph.Internal;
using UnityEditor.ShaderGraph.Serialization;
using static UnityEditor.ShaderGraph.ProviderSystem.Tests.LocalProviderTestInterface;

namespace UnityEditor.ShaderGraph.ProviderSystem.Tests
{
    [TestFixture]
    class PropertyReferenceNodeTests : LocalProviderFixture
    {
        const string kConflict = "Reference name '_BaseColor' is reserved by the Shader Interface.";

        [Test]
        public void Node_IsTitledByThePropertysDisplayName_AndShowsItAsItsOnlyOutput()
        {
            var node = AddPropertyReferenceNode(InterfaceGraph());

            Assert.AreEqual("Base color", node.name);
            Assert.IsInstanceOf<Vector4MaterialSlot>(node.FindOutputSlot<MaterialSlot>(PropertyReferenceNode.kOutputSlotId));
            Assert.AreEqual(1, node.GetSlots<MaterialSlot>().Count());
        }

        [Test]
        public void Node_RefersToTheInterfacesProvider_RatherThanCopyingIt()
        {
            var graph = InterfaceGraph();

            Assert.AreSame(PropertyReference(graph), AddPropertyReferenceNode(graph).Provider);
        }

        [Test]
        public void HotReload_APropertyTheInterfaceDropped_LeavesItsNodesAsOrphans_WithTheirSlots_UntilItComesBack()
        {
            var graph = InterfaceGraph();
            var node = AddPropertyReferenceNode(graph);
            graph.messageManager = new MessageManager();

            Write(kDefault, properties: kGlossProperty);
            Reload(graph);

            Assert.IsTrue(graph.ContainsNode(node));
            Assert.IsTrue(node.isOrphaned);
            Assert.IsNotNull(node.FindOutputSlot<MaterialSlot>(PropertyReferenceNode.kOutputSlotId));
            Assert.AreEqual($"Setup: No property '{kBaseColor}' is declared by shader interface '{kName}'.", Errors(graph, node).Single());

            Write(kDefault);
            Reload(graph);
            Assert.IsFalse(node.isOrphaned);
        }

        [Test]
        public void HotReload_ThatChangesThePropertysDefault_ChangesWhatItsOutputReads()
        {
            var graph = InterfaceGraph();
            var node = AddPropertyReferenceNode(graph, kGloss);
            var output = node.FindOutputSlot<MaterialSlot>(PropertyReferenceNode.kOutputSlotId);
            StringAssert.Contains("0.5", node.GetOutputForSlot(output.slotReference, output.concreteValueType, GenerationMode.ForReals));

            Write(kDefault, properties: kBaseColorProperty + kGlossProperty.Replace("= 0.5", "= 0.8"));
            Reload(graph);

            StringAssert.Contains("0.8", node.GetOutputForSlot(output.slotReference, output.concreteValueType, GenerationMode.ForReals));
        }

        [Test]
        public void PickingAnotherInterface_KeepsTheReferencesToAPropertyItDeclares()
        {
            var graph = InterfaceGraph();
            var node = AddPropertyReferenceNode(graph);

            PickOtherInterface(graph, kDefault);

            Assert.IsTrue(graph.ContainsNode(node));
            Assert.AreSame(PropertyReference(graph), node.Provider);
        }

        [Test]
        public void PickingAnInterfaceWithoutTheProperty_OrphansItsReferences()
        {
            var graph = InterfaceGraph();
            var node = AddPropertyReferenceNode(graph);

            PickOtherInterface(graph, kDefault, kGlossProperty);

            Assert.IsTrue(graph.ContainsNode(node));
            Assert.IsTrue(node.isOrphaned);
        }

        [Test]
        public void LeavingTheMode_OrphansThePropertyReferences()
        {
            var graph = InterfaceGraph();
            var node = AddPropertyReferenceNode(graph);

            graph.SwitchShaderInterfaceMode(false);

            Assert.IsTrue(graph.ContainsNode(node));
            Assert.IsTrue(node.isOrphaned);
        }

        [Test]
        public void PropertyReferences_SurviveSerialization()
        {
            var graph = InterfaceGraph();
            AddPropertyReferenceNode(graph, kGloss);

            var loaded = new GraphData();
            MultiJson.Deserialize(loaded, MultiJson.Serialize(graph));
            loaded.ValidateGraph();

            Assert.AreSame(PropertyReference(loaded, kGloss), loaded.GetNodes<PropertyReferenceNode>().Single().Provider);
        }

        [Test]
        public void NewGraphInputs_DontTakeTheShaderInterfacesPropertyNames()
        {
            var graph = InterfaceGraph();

            Assert.AreEqual(kBaseColor + "_1", graph.SanitizeGraphInputReferenceName(new ColorShaderProperty(), kBaseColor));
            Assert.AreEqual(kGloss + "_1", graph.SanitizeGraphInputReferenceName(new Vector1ShaderProperty(), kGloss));
        }

        [Test]
        public void ShaderInterfacePropertyNames_AreFree_WhileTheModeIsUnavailable()
        {
            var graph = InterfaceGraph();
            GraphData.isInternalMode = () => false;

            Assert.AreEqual(kBaseColor, graph.SanitizeGraphInputReferenceName(new ColorShaderProperty(), kBaseColor));
            CollectionAssert.IsEmpty(graph.reservedReferenceNames);
        }

        static string[] ErrorsOfAnInputNamed(string referenceName, ShaderInput input, AbstractMaterialNode node)
        {
            var graph = InterfaceGraph();
            graph.messageManager = new MessageManager();
            graph.AddGraphInput(input);
            input.overrideReferenceName = referenceName;
            graph.AddNode(node);

            graph.ValidateGraph();
            return Errors(graph, node);
        }

        [Test]
        public void InputsThatAlreadyHaveAShaderInterfacePropertyName_AreReportedOnTheirNodes()
        {
            var property = new ColorShaderProperty();
            var keyword = new ShaderKeyword(KeywordType.Boolean);
            var dropdown = new ShaderDropdown();

            Assert.IsTrue(ErrorsOfAnInputNamed(kBaseColor, property, new PropertyNode { property = property }).Any(e => e.Contains(kConflict)));
            Assert.IsTrue(ErrorsOfAnInputNamed(kBaseColor, keyword, new KeywordNode { keyword = keyword }).Any(e => e.Contains(kConflict)));
            Assert.IsTrue(ErrorsOfAnInputNamed(kBaseColor, dropdown, new DropdownNode { dropdown = dropdown }).Any(e => e.Contains(kConflict)));
        }

        [Test]
        public void InputsWithOtherNames_AreNotReported()
        {
            var property = new ColorShaderProperty();

            Assert.IsFalse(ErrorsOfAnInputNamed("_Other", property, new PropertyNode { property = property }).Any(e => e.Contains("is reserved by")));
        }
    }
}
