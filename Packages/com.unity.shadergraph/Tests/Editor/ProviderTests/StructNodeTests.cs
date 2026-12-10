using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.Graphing;
using UnityEditor.Graphing.Util;
using UnityEditor.Rendering;
using UnityEditor.Rendering.BuiltIn.ShaderGraph;
using UnityEditor.ShaderGraph.Drawing;
using UnityEditor.ShaderGraph.Serialization;
using UnityEngine;
using UnityEngine.Rendering;
using static UnityEditor.ShaderGraph.ProviderSystem.Tests.LocalProviderTestInterface;

namespace UnityEditor.ShaderGraph.ProviderSystem.Tests
{
    [TestFixture]
    class StructNodeTests : LocalProviderFixture
    {
        const string kStruct = ProviderSlotUtils.kStructSlotName;

        static T AddNode<T>(GraphData graph, string key = kVaryings) where T : AbstractStructNode, new() => AddStructNode<T>(graph, key);

        static void SetCustomFields(GraphData graph, params PartialStructProvider.CustomField[] fields)
            => graph.SetPartialStructCustomFields(kVaryings, fields);

        static IEdge ConnectConstant(GraphData graph, MaterialSlot target)
        {
            var constant = new Vector1Node();
            graph.AddNode(constant);
            return graph.Connect(constant.GetSlotReference(Vector1Node.OutputSlotId), target.slotReference);
        }

        [Test]
        public void MakeNode_TakesTheFields_AndGivesTheStruct()
        {
            var make = AddNode<StructMakeNode>(InterfaceGraph());

            Assert.AreEqual("UserVaryings Make", make.name);
            CollectionAssert.AreEqual(new[] { "noise", "color" }, SlotNames(make, true));
            CollectionAssert.AreEqual(new[] { kStruct }, SlotNames(make, false));
            Assert.AreEqual(kVaryings, ((ExternalMaterialSlot)Slot(make, kStruct, false)).TypeName);
        }

        [Test]
        public void BreakNode_TakesTheStruct_AndGivesTheFields()
        {
            var breakNode = AddNode<StructBreakNode>(InterfaceGraph());

            Assert.AreEqual("UserVaryings Break", breakNode.name);
            CollectionAssert.AreEqual(new[] { kStruct }, SlotNames(breakNode, true));
            CollectionAssert.AreEqual(new[] { "noise", "color" }, SlotNames(breakNode, false));
        }

        [Test]
        public void CompositeNode_TakesAndGivesBoth_AndItsUnconnectedFieldsPassTheIncomingStructs()
        {
            var composite = AddNode<StructCompositeNode>(InterfaceGraph());

            Assert.AreEqual("UserVaryings Composite", composite.name);
            CollectionAssert.AreEqual(new[] { kStruct, "noise", "color" }, SlotNames(composite, true));
            CollectionAssert.AreEqual(new[] { kStruct, "noise", "color" }, SlotNames(composite, false));
            Assert.IsNull(Slot(composite, kStruct, true).CustomBinding);
            Assert.AreEqual("in", Slot(composite, "noise", true).CustomBinding);
        }

        [Test]
        public void StructPorts_ConnectOnlyToTheSameStruct()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);
            var breakNode = AddNode<StructBreakNode>(graph);
            var otherBreak = AddNode<StructBreakNode>(graph, kLighting);
            var structOutput = Slot(make, kStruct, false);

            Assert.IsTrue(structOutput.IsCompatibleWith(Slot(breakNode, kStruct, true)));
            Assert.IsFalse(structOutput.IsCompatibleWith(Slot(otherBreak, kStruct, true)));
            Assert.IsFalse(structOutput.IsCompatibleWith(Slot(make, "noise", true)));
        }

        [Test]
        public void ConvertingACompositeToAMake_KeepsTheEdgesOfTheSlotsAMakeHas_AndItsPlace()
        {
            var graph = InterfaceGraph();
            var composite = AddNode<StructCompositeNode>(graph);
            var upstream = AddNode<StructMakeNode>(graph);
            var downstream = AddNode<StructBreakNode>(graph);
            ConnectConstant(graph, Slot(composite, "noise", true));
            graph.Connect(Slot(upstream, kStruct, false).slotReference, Slot(composite, kStruct, true).slotReference);
            graph.Connect(Slot(composite, kStruct, false).slotReference, Slot(downstream, kStruct, true).slotReference);
            var group = new GroupData("Group", Vector2.zero);
            graph.CreateGroup(group);
            graph.SetGroup(composite, group);
            var position = composite.drawState.position;

            var make = composite.ConversionTargets().OfType<StructMakeNode>().Single();
            graph.ReplaceNode(composite, make);

            Assert.IsFalse(graph.ContainsNode(composite));
            Assert.AreEqual(position, make.drawState.position);
            Assert.AreSame(group, make.group);
            Assert.AreEqual(1, graph.GetEdges(Slot(make, "noise", true).slotReference).Count());
            Assert.AreEqual(1, graph.GetEdges(Slot(make, kStruct, false).slotReference).Count());
            CollectionAssert.IsEmpty(graph.GetEdges(Slot(upstream, kStruct, false).slotReference));
        }

        [Test]
        public void ConvertingAMakeToABreak_DropsTheEdgesWhoseDirectionChanged()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);
            var downstream = AddNode<StructBreakNode>(graph);
            ConnectConstant(graph, Slot(make, "noise", true));
            graph.Connect(Slot(make, kStruct, false).slotReference, Slot(downstream, kStruct, true).slotReference);

            var breakNode = make.ConversionTargets().OfType<StructBreakNode>().Single();
            graph.ReplaceNode(make, breakNode);

            CollectionAssert.IsEmpty(graph.GetEdges(Slot(breakNode, kStruct, true).slotReference));
            CollectionAssert.IsEmpty(graph.GetEdges(Slot(breakNode, "noise", false).slotReference));
            CollectionAssert.IsEmpty(graph.GetEdges(Slot(downstream, kStruct, true).slotReference));
        }

        [Test]
        public void ConvertingAMakeToAComposite_KeepsTheValuesOfItsUnconnectedInputs()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);
            ((Vector1MaterialSlot)Slot(make, "noise", true)).value = 0.25f;

            var composite = make.ConversionTargets().OfType<StructCompositeNode>().Single();
            graph.ReplaceNode(make, composite);

            Assert.AreEqual(0.25f, ((Vector1MaterialSlot)Slot(composite, "noise", true)).value);
        }

        [Test]
        public void StructNodes_OfferTheOtherRolesAsConversions_UnlessOrphaned()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);

            CollectionAssert.AreEquivalent(new[] { typeof(StructBreakNode), typeof(StructCompositeNode) }, make.ConversionTargets().Select(n => n.GetType()).ToArray());
            Assert.IsTrue(make.ConversionTargets().Cast<AbstractStructNode>().All(n => n.isLocal && n.providerKey == kVaryings));

            Write(kLightingStruct + kSurfaceFunction + kVertexFunction + kTintFunction);
            Reload(graph);
            CollectionAssert.IsEmpty(make.ConversionTargets());
        }

        [Test]
        public void StructPorts_FindTheProviderOfTheirStruct_AndTheNodeThatConnectsToThem()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);
            var lightingBreak = AddNode<StructBreakNode>(graph, kLighting);

            Assert.IsTrue(graph.TryGetStructProviderOf(Slot(make, kStruct, false), out var varyings));
            Assert.AreSame(PartialStruct(graph), varyings);
            Assert.IsTrue(graph.TryGetStructProviderOf(Slot(lightingBreak, kStruct, true), out var lighting));
            Assert.AreSame(PartialStruct(graph, kLighting), lighting);
            Assert.IsFalse(graph.TryGetStructProviderOf(Slot(make, "noise", true), out _));
            Assert.IsInstanceOf<StructBreakNode>(AbstractStructNode.NodeConnectingTo(Slot(make, kStruct, false)));
            Assert.IsInstanceOf<StructMakeNode>(AbstractStructNode.NodeConnectingTo(Slot(lightingBreak, kStruct, true)));
        }

        [Test]
        public void DraggedStructNode_IsConnectedToThePortItCameFrom()
        {
            var graph = InterfaceGraph();
            var breakNode = AddNode<StructBreakNode>(graph);
            var structInput = Slot(breakNode, kStruct, true);
            graph.TryGetStructProviderOf(structInput, out var provider);
            var make = AbstractStructNode.NodeConnectingTo(structInput);

            graph.AddStructNodeConnectedTo(structInput, make, provider, Vector2.zero);

            Assert.IsTrue(graph.ContainsNode(make));
            Assert.AreEqual(1, graph.GetEdges(Slot(make, kStruct, false).slotReference).Count());
        }

        [Test]
        public void Nodes_ReferToTheInterfacesProvider_RatherThanCopyingIt()
        {
            var graph = InterfaceGraph();
            var partialStruct = PartialStruct(graph);

            Assert.AreSame(partialStruct, AddNode<StructMakeNode>(graph).Provider);
            Assert.AreSame(partialStruct, AddNode<StructBreakNode>(graph).Provider);
            Assert.AreSame(partialStruct, AddNode<StructCompositeNode>(graph).Provider);
        }

        [Test]
        public void CustomFields_ChangeThePortsOfEveryNodeOfTheStruct_AndOnlyThatStruct()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);
            var breakNode = AddNode<StructBreakNode>(graph);
            var lightingMake = AddNode<StructMakeNode>(graph, kLighting);

            SetCustomFields(graph, Custom("fog", "half"));
            CollectionAssert.AreEqual(new[] { "noise", "color", "fog" }, SlotNames(make, true));
            CollectionAssert.AreEqual(new[] { "noise", "color", "fog" }, SlotNames(breakNode, false));
            CollectionAssert.AreEqual(new[] { "diffuse" }, SlotNames(lightingMake, true));

            SetCustomFields(graph);
            CollectionAssert.AreEqual(new[] { "noise", "color" }, SlotNames(make, true));
            CollectionAssert.AreEqual(new[] { "noise", "color" }, SlotNames(breakNode, false));
        }

        [Test]
        public void CustomFields_KeepTheSlotIdsAndEdgesOfTheOtherFields()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);
            ConnectConstant(graph, Slot(make, "noise", true));
            var noiseId = Slot(make, "noise", true).id;
            var structId = Slot(make, kStruct, false).id;

            SetCustomFields(graph, Custom("fog", "half"));

            Assert.AreEqual(noiseId, Slot(make, "noise", true).id);
            Assert.AreEqual(structId, Slot(make, kStruct, false).id);
            Assert.AreEqual(1, graph.GetEdges(Slot(make, "noise", true).slotReference).Count());
        }

        [Test]
        public void RenamingACustomField_GivesItANewSlot_WithoutTheOldEdges()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);
            SetCustomFields(graph, Custom("fog", "half"));
            ConnectConstant(graph, Slot(make, "fog", true));

            SetCustomFields(graph, Custom("mist", "half"));

            CollectionAssert.AreEqual(new[] { "noise", "color", "mist" }, SlotNames(make, true));
            Assert.IsFalse(graph.GetEdges(Slot(make, "mist", true).slotReference).Any());
        }

        [Test]
        public void CustomFields_ForAStructTheInterfaceDoesntDeclare_ChangeNothing()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);

            graph.SetPartialStructCustomFields("Missing", new[] { Custom("fog", "half") });

            CollectionAssert.AreEqual(new[] { "noise", "color" }, SlotNames(make, true));
        }

        [Test]
        public void CustomField_WithTheNameOfAnotherField_IsAnErrorOnTheNodes()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);

            SetCustomFields(graph, Custom("noise", "half3"));

            Assert.IsInstanceOf<Vector1MaterialSlot>(Slot(make, "noise", true));
            CollectionAssert.Contains(make.messages.Select(m => (m.text, m.severity)).ToArray(),
                ("Custom field 'noise' has the same name as another field.", MessageType.Error));
        }

        [Test]
        public void RemovingARejectedCustomField_ClearsItsErrorFromTheNodes()
        {
            var graph = InterfaceGraph();
            graph.messageManager = new MessageManager();
            var make = AddNode<StructMakeNode>(graph);
            SetCustomFields(graph, Custom("noise", "half3"));
            Assert.IsTrue(Errors(graph, make).Any(e => e.Contains("Custom field 'noise'")));

            SetCustomFields(graph);

            Assert.IsFalse(Errors(graph, make).Any(e => e.Contains("Custom field 'noise'")));
        }

        [Test]
        public void HotReload_AStructTheInterfaceDropped_LeavesItsNodesAsOrphans_WithTheirSlots_UntilItComesBack()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);
            graph.messageManager = new MessageManager();

            Write(kLightingStruct + kSurfaceFunction + kVertexFunction + kTintFunction);
            Reload(graph);

            Assert.IsTrue(graph.ContainsNode(make));
            Assert.IsTrue(make.isOrphaned);
            CollectionAssert.AreEqual(new[] { "noise", "color" }, SlotNames(make, true));
            Assert.AreEqual($"Setup: No struct '{kVaryings}' is declared by shader interface '{kName}'.", Errors(graph, make).Single());

            Write(kDefault);
            Reload(graph);
            Assert.IsFalse(make.isOrphaned);
        }

        [Test]
        public void PickingAnotherInterface_KeepsTheCustomFieldsOfAStructItDeclares()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);
            SetCustomFields(graph, Custom("fog", "half"));

            PickOtherInterface(graph, kDefault);

            Assert.IsTrue(graph.ContainsNode(make));
            Assert.AreSame(PartialStruct(graph), make.Provider);
            CollectionAssert.AreEqual(new[] { "noise", "color", "fog" }, SlotNames(make, true));
        }

        [Test]
        public void PickingAnInterfaceWithoutTheStruct_OrphansItsNodes()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);

            PickOtherInterface(graph, kSurfaceFunction);

            Assert.IsTrue(graph.ContainsNode(make));
            Assert.IsTrue(make.isOrphaned);
        }

        [Test]
        public void LeavingTheMode_OrphansTheStructNodes()
        {
            var graph = InterfaceGraph();
            var make = AddNode<StructMakeNode>(graph);

            graph.SwitchShaderInterfaceMode(false);

            Assert.IsTrue(graph.ContainsNode(make));
            Assert.IsTrue(make.isOrphaned);
        }

        [Test]
        public void StructNodesAndCustomFields_SurviveSerialization()
        {
            var graph = InterfaceGraph();
            AddNode<StructCompositeNode>(graph);
            SetCustomFields(graph, Custom("fog", "half", "INTERP2"));

            var loaded = new GraphData();
            MultiJson.Deserialize(loaded, MultiJson.Serialize(graph));
            loaded.ValidateGraph();

            var composite = loaded.GetNodes<StructCompositeNode>().Single();
            Assert.AreSame(PartialStruct(loaded), composite.Provider);
            CollectionAssert.AreEqual(new[] { kStruct, "noise", "color", "fog" }, SlotNames(composite, true));
        }

        const string kLibraryPath = "Assets/StructNodeTests.hlsl";
        const string kLibraryCategory = "Reflected by Namespace/StructNodeTests";

        // A struct and a function that takes it, both exported, so the library offers both.
        static ProviderLibrary WriteLibraryStruct()
        {
            Assert.IsTrue(ProviderLibrary.TryGetInstance(out var library));
            File.WriteAllText(kLibraryPath, @"#include ""ShaderApiReflectionSupport.hlsl""
namespace StructNodeTests
{
    /// <hints>
    ///     <sg:DisplayName>Surface Data</sg:DisplayName>
    ///     <sg:HelpURL>https://example.com/surface</sg:HelpURL>
    /// </hints>
    UNITY_EXPORT_REFLECTION struct Surface
    {
        float3 albedo;
        /// <hints>
        ///     <sg:Default>0.5</sg:Default>
        /// </hints>
        float alpha;
    };

    /// <funchints>
    ///     <sg:ProviderKey>StructNodeTests.Shade</sg:ProviderKey>
    /// </funchints>
    UNITY_EXPORT_REFLECTION float3 Shade(Surface surface) { return surface.albedo; }
}
");
            AssetDatabase.ImportAsset(kLibraryPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            return library;
        }

        static T AddLibraryNode<T>(GraphData graph, IProvider<IShaderStruct> provider) where T : AbstractStructNode, new()
        {
            var node = new T();
            node.InitializeFromProvider(provider);
            graph.AddNode(node);
            return node;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LibraryStructs_AreOfferedInBothModes_ByTheirSearchCategoryAndName(bool shaderInterfaceMode)
        {
            try
            {
                WriteLibraryStruct();
                using var searcher = new SearcherProvider();
                searcher.Initialize(null, shaderInterfaceMode ? InterfaceGraph() : new GraphData(), null);
                var entries = searcher.currentNodeEntries.Where(e => e.node is AbstractStructNode && string.Join("/", e.title).StartsWith(kLibraryCategory)).ToList();

                CollectionAssert.AreEquivalent(new[]
                {
                    kLibraryCategory + "/Surface Make",
                    kLibraryCategory + "/Surface Break",
                    kLibraryCategory + "/Surface Composite",
                }, entries.Select(e => string.Join("/", e.title)));
                Assert.IsTrue(entries.All(e => e.node is AbstractStructNode { isLocal: false }));
                Assert.AreEqual("Surface Data Make", entries.Single(e => e.node is StructMakeNode).node.name);
            }
            finally
            {
                AssetDatabase.DeleteAsset(kLibraryPath);
            }
        }

        [Test]
        public void LibraryStructNodes_GenerateCodeThatCompiles_InAGraphWithATarget()
        {
            try
            {
                var library = WriteLibraryStruct();
                var surface = library.MainProviders<IShaderStruct>().Single(p => p.Info.ProviderKey == "StructNodeTests::Surface");
                var graph = new GraphData();
                graph.AddContexts();
                graph.InitializeOutputs(new Target[] { new BuiltInTarget() }, null);
                var make = AddLibraryNode<StructMakeNode>(graph, surface);
                var breakNode = AddLibraryNode<StructBreakNode>(graph, surface);
                var composite = AddLibraryNode<StructCompositeNode>(graph, surface);
                var shade = new ProviderNode();
                shade.InitializeFromProvider(library.MainProviders<IShaderFunction>().Single(p => p.Info.ProviderKey == "StructNodeTests.Shade"));
                graph.AddNode(shade);
                graph.Connect(Slot(make, kStruct, false).slotReference, Slot(breakNode, kStruct, true).slotReference);
                graph.Connect(Slot(make, kStruct, false).slotReference, Slot(composite, kStruct, true).slotReference);
                graph.Connect(Slot(breakNode, "albedo", false).slotReference, Slot(composite, "albedo", true).slotReference);
                graph.Connect(Slot(composite, kStruct, false).slotReference, Slot(shade, "surface", true).slotReference);
                shade.SetOverrideActiveState(AbstractMaterialNode.ActiveState.ExplicitActive);

                var shader = new Generator(graph, shade, GenerationMode.Preview, shade.name).generatedShader;

                StringAssert.Contains($"#include \"{kLibraryPath}\"", shader);
                StringAssert.Contains($"StructNodeTests::Surface {make.GetVariableNameForSlot(Slot(make, kStruct, false).id)} = (StructNodeTests::Surface)0;", shader);
                AssertCompiles(shader);
            }
            finally
            {
                AssetDatabase.DeleteAsset(kLibraryPath);
            }
        }

        // Wrapped holds Textured, which holds a texture and a sampler.
        [Test]
        public void AStructWithFieldsThatCantBeZeroed_IsAnError_WhereItWouldStartAtZero()
        {
            try
            {
                Assert.IsTrue(ProviderLibrary.TryGetInstance(out var library));
                File.WriteAllText(kLibraryPath, @"#include ""ShaderApiReflectionSupport.hlsl""
namespace StructNodeTests
{
    UNITY_EXPORT_REFLECTION struct Textured { Texture2D map; SamplerState mapSampler; float4 tint; };
    UNITY_EXPORT_REFLECTION struct Wrapped { Textured textured; float strength; };
}
");
                AssetDatabase.ImportAsset(kLibraryPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                var wrapped = library.MainProviders<IShaderStruct>().Single(p => p.Info.ProviderKey == "StructNodeTests::Wrapped");
                var graph = new GraphData();
                var make = AddLibraryNode<StructMakeNode>(graph, wrapped);
                var composite = AddLibraryNode<StructCompositeNode>(graph, wrapped);
                var fed = AddLibraryNode<StructCompositeNode>(graph, wrapped);
                graph.Connect(Slot(composite, kStruct, false).slotReference, Slot(fed, kStruct, true).slotReference);
                graph.ValidateGraph();
                string[] Errors(AbstractStructNode node) => node.messages.Where(m => m.severity == MessageType.Error).Select(m => m.text).ToArray();

                StringAssert.Contains("'textured.map' (Texture2D), 'textured.mapSampler' (SamplerState)", Errors(make).Single());
                StringAssert.Contains("Use a Composite node", Errors(make).Single());
                StringAssert.Contains("Connect a struct to its struct input", Errors(composite).Single());
                CollectionAssert.IsEmpty(Errors(fed));
            }
            finally
            {
                AssetDatabase.DeleteAsset(kLibraryPath);
            }
        }

        static void AssertCompiles(string shaderCode)
        {
            var shader = ShaderUtil.CreateShaderAsset(shaderCode, false);
            try
            {
                var subshader = ShaderUtil.GetShaderData(shader).GetSubshader(0);
                for (int passIndex = 0; passIndex < subshader.PassCount; ++passIndex)
                {
                    var info = subshader.GetPass(passIndex).CompileVariant(UnityEditor.Rendering.ShaderType.Fragment, new string[0],
                        ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64, GraphicsTier.Tier1, true);
                    Assert.IsTrue(info.Success, string.Join("\n", info.Messages.Select(m => m.message)));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(shader);
            }
        }

        [Test]
        public void AFunctionsStructPort_FindsTheLibraryStruct_AndTheDraggedNodeOwnsACopy()
        {
            try
            {
                var library = WriteLibraryStruct();
                var graph = InterfaceGraph();
                var shade = new ProviderNode();
                shade.InitializeFromProvider(library.MainProviders<IShaderFunction>().Single(p => p.Info.ProviderKey == "StructNodeTests.Shade"));
                graph.AddNode(shade);
                var surfaceInput = Slot(shade, "surface", true);

                Assert.IsTrue(graph.TryGetStructProviderOf(surfaceInput, out var provider));
                Assert.AreEqual("StructNodeTests::Surface", provider.Info.ProviderKey);

                var make = AbstractStructNode.NodeConnectingTo(surfaceInput);
                graph.AddStructNodeConnectedTo(surfaceInput, make, provider, Vector2.zero);

                Assert.IsFalse(make.isLocal);
                Assert.AreNotSame(provider, make.Provider);
                CollectionAssert.AreEqual(new[] { "albedo", "alpha" }, SlotNames(make, true));
                Assert.AreEqual(0.5f, ((Vector1MaterialSlot)Slot(make, "alpha", true)).value);
                Assert.AreEqual("https://example.com/surface", make.documentationURL);
                Assert.AreEqual(1, graph.GetEdges(surfaceInput.slotReference).Count());
            }
            finally
            {
                AssetDatabase.DeleteAsset(kLibraryPath);
            }
        }
    }
}
