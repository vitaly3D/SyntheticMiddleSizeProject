using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor.Graphing.Util;
using UnityEditor.Searcher;
using UnityEditor.ShaderGraph.Drawing;
using UnityEngine;
using UnityEngine.UIElements;
using static UnityEditor.ShaderGraph.ProviderSystem.Tests.LocalProviderTestInterface;

namespace UnityEditor.ShaderGraph.ProviderSystem.Tests
{
    [TestFixture]
    class LocalProviderSearcherTests : LocalProviderFixture
    {
        static List<NodeEntry> VirtualFunctionEntries(SearcherProvider searcher)
            => searcher.currentNodeEntries.Where(e => e.node is AbstractVirtualFunctionNode).ToList();

        static List<NodeEntry> LocalEntries(SearcherProvider searcher)
            => searcher.currentNodeEntries.Where(e => e.title[0] == LocalProviderSearchEntries.kCategory).ToList();

        [Test]
        public void Searcher_OffersAnInputNodeForEveryFunction_AndABaseNodeWhereThereIsABase()
        {
            using var searcher = new SearcherProvider();
            searcher.Initialize(null, InterfaceGraph(), null);
            var entries = VirtualFunctionEntries(searcher);

            CollectionAssert.AreEquivalent(new[]
            {
                "Locals/Virtual Functions/Fragment/OnSurface Input",
                "Locals/Virtual Functions/Fragment/OnSurface Base",
                "Locals/Virtual Functions/Vertex/OnVertex Input",
                "Locals/Virtual Functions/Vertex/OnVertex Base",
                "Locals/Virtual Functions/" + AbstractVirtualFunctionNode.kNoContextLabel + "/GetTint Input",
            }, entries.Select(e => string.Join("/", e.title)).ToArray());
        }

        [Test]
        public void Searcher_OffersMakeBreakAndCompositeNodesForEveryStruct()
        {
            using var searcher = new SearcherProvider();
            searcher.Initialize(null, InterfaceGraph(), null);

            CollectionAssert.AreEquivalent(new[]
            {
                "Locals/Partial Structs/UserVaryings/UserVaryings Make",
                "Locals/Partial Structs/UserVaryings/UserVaryings Break",
                "Locals/Partial Structs/UserVaryings/UserVaryings Composite",
                "Locals/Partial Structs/UserLighting/UserLighting Make",
                "Locals/Partial Structs/UserLighting/UserLighting Break",
                "Locals/Partial Structs/UserLighting/UserLighting Composite",
            }, searcher.currentNodeEntries.Where(e => e.node is AbstractStructNode).Select(e => string.Join("/", e.title)).ToArray());
        }

        [Test]
        public void Searcher_OffersANodeForEveryProperty()
        {
            using var searcher = new SearcherProvider();
            searcher.Initialize(null, InterfaceGraph(), null);

            CollectionAssert.AreEqual(new[] { "Locals/Properties/Base color", "Locals/Properties/Gloss" },
                searcher.currentNodeEntries.Where(e => e.node is PropertyReferenceNode).Select(e => string.Join("/", e.title)).ToArray());
        }

        [Test]
        public void Searcher_OffersNoLocals_WhileTheModeIsUnavailable()
        {
            var graph = InterfaceGraph();
            GraphData.isInternalMode = () => false;

            using var searcher = new SearcherProvider();
            searcher.Initialize(null, graph, null);

            CollectionAssert.IsEmpty(LocalEntries(searcher));
            Assert.IsFalse(searcher.currentNodeEntries.Any(e => e.node is IProviderNode { isLocal: true }));
        }

        [Test]
        public void Searcher_ListsLocalsFirst()
        {
            using var searcher = new SearcherProvider();
            searcher.Initialize(null, InterfaceGraph(), null);

            var isLocal = searcher.currentNodeEntries.Select(e => e.title[0] == LocalProviderSearchEntries.kCategory).ToList();
            Assert.IsTrue(isLocal.First());
            Assert.IsFalse(isLocal.SkipWhile(local => local).Any(local => local), "A local entry follows a library entry.");
        }

        [Test]
        public void Searcher_ItalicizesOnlyTheLocalsCategory()
        {
            var adapter = new LocalsSearchWindowAdapter("Create Node");
            var element = adapter.MakeItem();
            var labels = element.Q<VisualElement>("labelsContainer");

            adapter.Bind(element, new SearcherItem(LocalProviderSearchEntries.kCategory), ItemExpanderState.Collapsed, string.Empty);
            Assert.AreEqual(FontStyle.Italic, labels.style.unityFontStyleAndWeight.value);

            adapter.Bind(element, new SearcherItem("Math"), ItemExpanderState.Collapsed, string.Empty);
            Assert.AreEqual(StyleKeyword.Null, labels.style.unityFontStyleAndWeight.keyword);
        }

        [Test]
        public void SearcherEntries_DoNotReportIntoTheGraph()
        {
            // Without a key, the function loads with a warning.
            Write(kDefault + "UNITY_VIRTUAL half4 OnFog(half4 color) { return color; }\n");
            var graph = InterfaceGraph();
            graph.messageManager = new MessageManager();

            using var searcher = new SearcherProvider();
            searcher.Initialize(null, graph, null);
            var entries = LocalEntries(searcher);

            Assert.IsTrue(entries.Any(e => e.node is AbstractVirtualFunctionNode { messages: { Count: > 0 } }));
            foreach (var entry in entries)
            {
                bool IsEntry(string id) => id == entry.node.objectId;
                CollectionAssert.IsEmpty(graph.messageManager.ErrorStrings(IsEntry), entry.node.name);
                CollectionAssert.IsEmpty(graph.messageManager.ErrorStrings(IsEntry, Rendering.ShaderCompilerMessageSeverity.Warning), entry.node.name);
            }
        }

        [Test]
        public void VirtualFunctionNodes_AreFoundByWhatTheyAre_AndByTheirFunction()
        {
            var graph = InterfaceGraph();
            var input = AddNode<VirtualFunctionInputNode>(graph, kSurface);
            var baseCall = AddNode<VirtualFunctionBaseNode>(graph, kSurface);
            var output = Output(graph, kSurface);

            foreach (var node in new AbstractVirtualFunctionNode[] { input, baseCall, output })
                CollectionAssert.IsSubsetOf(new[] { "OnSurface", "virtual function", "local", "Fragment" }, node.synonyms, node.name);
            CollectionAssert.Contains(input.synonyms, "input");
            CollectionAssert.Contains(baseCall.synonyms, "base");
            CollectionAssert.Contains(output.synonyms, "output");
        }

        [Test]
        public void StructNodes_AreFoundByWhatTheyAre_AndByTheirStruct()
        {
            var graph = InterfaceGraph();
            var make = AddStructNode<StructMakeNode>(graph);
            var breakNode = AddStructNode<StructBreakNode>(graph);
            var composite = AddStructNode<StructCompositeNode>(graph);

            foreach (var node in new AbstractStructNode[] { make, breakNode, composite })
                CollectionAssert.IsSubsetOf(new[] { "UserVaryings", "partial struct", "struct", "local" }, node.synonyms, node.name);
            CollectionAssert.Contains(make.synonyms, "make");
            CollectionAssert.Contains(breakNode.synonyms, "break");
            CollectionAssert.Contains(composite.synonyms, "composite");
        }

        [Test]
        public void PropertyReferenceNodes_AreFoundByWhatTheyAre_AndByTheirProperty()
        {
            var node = AddPropertyReferenceNode(InterfaceGraph());

            CollectionAssert.IsSubsetOf(new[] { "Base color", kBaseColor, "local", "property", "reference", "uniform" }, node.synonyms);
        }

        [Test]
        public void SearcherEntry_AddedToTheGraph_ResolvesThroughTheInterface()
        {
            var graph = InterfaceGraph();
            using var searcher = new SearcherProvider();
            searcher.Initialize(null, graph, null);
            var entry = VirtualFunctionEntries(searcher).First(e => e.node is VirtualFunctionBaseNode);

            var node = (AbstractVirtualFunctionNode)searcher.CopyNodeForGraph(entry.node);
            graph.AddNode(node);

            Assert.AreSame(Function(graph, ((AbstractVirtualFunctionNode)entry.node).providerKey), node.Provider);
            Assert.IsFalse(node.isOrphaned);
        }

        [Test]
        public void SearcherEntry_IsTitledByItsFunction_BeforeItsAdded()
        {
            var graph = InterfaceGraph();
            using var searcher = new SearcherProvider();
            searcher.Initialize(null, graph, null);
            var entry = VirtualFunctionEntries(searcher).First(e => e.node is VirtualFunctionBaseNode);

            Assert.AreEqual(entry.node.name, searcher.CopyNodeForGraph(entry.node).name, "The undo step is named after it.");
        }

        static string Shade(string key, string function) => "/// <funchints>\n/// <sg:ProviderKey>" + key + "</sg:ProviderKey>\n"
            + "/// <sg:Context>Fragment</sg:Context>\n/// <sg:DisplayName>Shade</sg:DisplayName>\n/// </funchints>\n" + function;

        [Test]
        public void FunctionsWithTheSameNameInAContext_GetNumberedEntries()
        {
            Write(Shade("Tests.ShadeA", "UNITY_VIRTUAL half3 ShadeA(half3 color) { return color; }\n")
                + Shade("Tests.ShadeB", "UNITY_VIRTUAL half3 ShadeB(half3 color) { return color; }\n"));
            using var searcher = new SearcherProvider();
            searcher.Initialize(null, InterfaceGraph(), null);

            CollectionAssert.AreEquivalent(new[]
            {
                "Locals/Virtual Functions/Fragment/Shade Input",
                "Locals/Virtual Functions/Fragment/Shade Base",
                "Locals/Virtual Functions/Fragment/Shade Input, (1)",
                "Locals/Virtual Functions/Fragment/Shade Base, (1)",
            }, VirtualFunctionEntries(searcher).Select(e => string.Join("/", e.title)).ToArray());
        }
    }
}
