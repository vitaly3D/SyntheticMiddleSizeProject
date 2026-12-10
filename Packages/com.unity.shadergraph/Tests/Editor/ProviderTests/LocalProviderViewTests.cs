using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.Experimental.GraphView;
using UnityEditor.Graphing;
using UnityEditor.Graphing.Util;
using UnityEditor.ShaderGraph.Drawing;
using UnityEditor.ShaderGraph.Drawing.Views;
using UnityEditor.ShaderGraph.Internal;
using UnityEditor.ShaderGraph.Serialization;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static UnityEditor.ShaderGraph.ProviderSystem.Tests.LocalProviderTestInterface;

namespace UnityEditor.ShaderGraph.ProviderSystem.Tests
{
    [TestFixture]
    class LocalProviderViewTests : LocalProviderFixture
    {
        class HostWindow : EditorWindow
        {
        }

        GraphObject m_GraphObject;
        HostWindow m_Window;
        GraphEditorView m_View;

        GraphData graph => m_GraphObject.graph;

        [SetUp]
        public void SetUp() => m_GraphObject = InterfaceGraphObject();

        [TearDown]
        public void TearDown()
        {
            m_View?.Dispose();
            if (m_Window != null)
                m_Window.Close();
            Object.DestroyImmediate(m_GraphObject);
        }

        void Open()
        {
            graph.ClearChanges();
            CreateView();
        }

        void CreateView()
        {
            m_Window = EditorWindow.CreateWindow<HostWindow>();
            m_View = new GraphEditorView(m_Window, graph, new MessageManager(), "Test", true);
            m_Window.rootVisualElement.Add(m_View);
        }

        void HandleChanges(bool wasUndoRedoPerformed = false)
        {
            m_View.HandleGraphChanges(wasUndoRedoPerformed);
            graph.ClearChanges();
        }

        List<VirtualFunctionStackView> Stacks() => m_View.graphView.Query<VirtualFunctionStackView>().ToList();

        string[] StackContexts() => Stacks().Select(s => s.stackData.context).ToArray();

        VirtualFunctionStackView Stack(string context) => Stacks().Single(s => s.stackData.context == context);

        static string[] OutputsIn(VirtualFunctionStackView stack)
            => stack.Children().OfType<MaterialNodeView>().Select(v => v.node.name).ToArray();

        List<MaterialNodeView> NodeViews<T>() where T : AbstractMaterialNode
            => m_View.graphView.Query<MaterialNodeView>().Where(v => v.node is T).ToList();

        MaterialNodeView ViewOf(AbstractMaterialNode node) => m_View.graphView.Query<MaterialNodeView>().Where(v => v.node == node).First();

        PropertyReferenceNodeView PropertyViewOf(AbstractMaterialNode node)
            => m_View.graphView.Query<PropertyReferenceNodeView>().Where(v => v.node == node).First();

        List<GraphElement> InterfacePropertyRows()
            => m_View.graphView.Query<GraphElement>(className: "sg-shader-interface-properties__row").ToList();

        GraphElement InterfacePropertyRow(string displayName = "Base color")
            => InterfacePropertyRows().Single(r => r.Q<Pill>().text == displayName);

        VisualElement InterfacePropertyList() => m_View.graphView.Q(className: "sg-shader-interface-properties__list");

        static void Hover(VisualElement view, bool entering)
        {
            using EventBase evt = entering ? MouseEnterEvent.GetPooled() : MouseLeaveEvent.GetPooled();
            evt.target = view;
            view.SendEvent(evt);
        }

        static bool IsHovered(VisualElement view) => view.ClassListContains(LocalProviderHighlight.kHighlightedClass);

        static string TooltipOf(VisualElement element)
        {
            using var evt = TooltipEvent.GetPooled();
            evt.target = element;
            element.SendEvent(evt);
            return evt.tooltip;
        }

        static EventModifiers ActionKey => Application.platform == RuntimePlatform.OSXEditor ? EventModifiers.Command : EventModifiers.Control;

        static void SendMouse(VisualElement target, EventType type, Vector2 position, EventModifiers modifiers)
        {
            var imgui = new Event { type = type, mousePosition = position, modifiers = modifiers, button = 0 };
            using EventBase evt = type switch
            {
                EventType.MouseDown => MouseDownEvent.GetPooled(imgui),
                EventType.MouseUp => MouseUpEvent.GetPooled(imgui),
                EventType.MouseMove => MouseMoveEvent.GetPooled(imgui),
                _ => throw new System.ArgumentException(type.ToString()),
            };
            evt.target = target;
            target.SendEvent(evt);
        }

        // A point on the canvas, clear of nodes and of the panels the graph view holds.
        Vector2 CanvasPoint()
        {
            // Picking lays the panel out, as dispatching an event would.
            var panel = m_View.graphView.panel;
            panel.Pick(Vector2.zero);
            var bounds = m_View.graphView.worldBound;
            for (float y = bounds.yMin + 10; y < bounds.yMax; y += 20)
            {
                for (float x = bounds.xMin + 10; x < bounds.xMax; x += 20)
                {
                    var picked = panel.Pick(new Vector2(x, y));
                    if (picked?.GetFirstOfType<GraphView>() == m_View.graphView && picked.GetFirstOfType<GraphSubWindow>() == null && picked.GetFirstOfType<Node>() == null)
                        return new Vector2(x, y);
                }
            }
            Assert.Fail("The canvas has no free point.");
            return default;
        }

        // Moves and releases on the element that captured the mouse, as the panel does.
        static void Drag(VisualElement from, VisualElement capturing, Vector2 to, EventModifiers modifiers = EventModifiers.None)
        {
            SendMouse(from, EventType.MouseDown, Vector2.zero, modifiers);
            SendMouse(capturing, EventType.MouseMove, to, modifiers);
            SendMouse(capturing, EventType.MouseUp, to, modifiers);
        }

        void Inspect(GraphElement element)
        {
            m_View.graphView.ClearSelection();
            m_View.graphView.AddToSelection(element);
            m_View.inspectorView.Update();
        }

        string[] InspectorLabels() => m_View.inspectorView.Query<Label>().ToList().Select(l => l.text).ToArray();

        PropertyRow InspectorRow(string label) => m_View.inspectorView.Query<PropertyRow>().ToList().First(r => (r.label as Label)?.text == label);

        string InspectorValue(string label) => InspectorRow(label).Q<Label>(className: "sg-provider-inspector__value").text;

        string InspectorDetail(string label) => InspectorRow(label).Q<Label>(className: "sg-provider-inspector__detail")?.text;

        List<Toggle> EnsureBaseCallToggles() => m_View.inspectorView.Query<PropertyRow>().ToList()
            .Where(r => (r.label as Label)?.text == "Ensure Base Call").Select(r => r.Q<Toggle>()).ToList();

        [Test]
        public void OpeningTheGraph_PutsEachOutputNodeInItsContextStack()
        {
            Open();

            CollectionAssert.AreEquivalent(new[] { "Vertex", "Fragment", "" }, StackContexts());
            CollectionAssert.AreEqual(new[] { "OnVertex" }, OutputsIn(Stack("Vertex")));
            CollectionAssert.AreEqual(new[] { "OnSurface" }, OutputsIn(Stack("Fragment")));
            CollectionAssert.AreEqual(new[] { "GetTint" }, OutputsIn(Stack("")));
        }

        [Test]
        public void WhileTheModeIsUnavailable_OutputNodesStacksAndTheInterfaceTabAreHidden_AndTheOtherNodesShown()
        {
            AddNode<VirtualFunctionInputNode>(graph, kSurface);
            GraphData.isInternalMode = () => false;

            Open();

            CollectionAssert.IsEmpty(Stacks());
            CollectionAssert.IsEmpty(NodeViews<VirtualFunctionOutputNode>());
            Assert.AreEqual(1, NodeViews<VirtualFunctionInputNode>().Count);
            Assert.IsNull(InterfacePropertyList());
        }

        [Test]
        public void Stacks_AreChainedInTheirOrder()
        {
            Open();

            Assert.AreEqual(DisplayStyle.None, Stack("Vertex").inputPort.style.display.value);
            Assert.AreEqual(DisplayStyle.None, Stack("").outputPort.style.display.value);
            Assert.AreEqual(DisplayStyle.Flex, Stack("Fragment").inputPort.style.display.value);
            Assert.AreEqual(DisplayStyle.Flex, Stack("Fragment").outputPort.style.display.value);
            var chain = m_View.graphView.edges.ToList().Where(e => e.input?.node is VirtualFunctionStackView).ToList();
            Assert.AreEqual(2, chain.Count);
            Assert.IsTrue(chain.Any(e => e.output == Stack("Vertex").outputPort && e.input == Stack("Fragment").inputPort));
            Assert.IsTrue(chain.Any(e => e.output == Stack("Fragment").outputPort && e.input == Stack("").inputPort));
        }

        [Test]
        public void OpeningAGraph_AfterItsInterfaceGainedAFunction_ShowsEachOutputNodeOnce()
        {
            var json = MultiJson.Serialize(graph);
            Write(kDefault + kLightFunction);
            var loaded = new GraphData();
            MultiJson.Deserialize(loaded, json);
            loaded.ValidateGraph();
            m_GraphObject.graph = loaded;

            // As the window does after loading, without clearing changes first.
            CreateView();
            HandleChanges();

            Assert.AreEqual(4, NodeViews<VirtualFunctionOutputNode>().Count);
            CollectionAssert.AreEquivalent(new[] { "OnSurface", "OnLight" }, OutputsIn(Stack("Fragment")));
        }

        [Test]
        public void GroupingOnlyOutputNodes_CreatesNoGroup()
        {
            Open();
            m_View.graphView.ClearSelection();
            foreach (var view in NodeViews<VirtualFunctionOutputNode>())
                m_View.graphView.AddToSelection(view);

            m_View.graphView.GroupSelection();

            CollectionAssert.IsEmpty(graph.groups);
        }

        [Test]
        public void OutputNodes_CantBeMoved_AndStacksCantBeDeleted()
        {
            Open();

            Assert.IsTrue(NodeViews<VirtualFunctionOutputNode>().All(v => (v.capabilities & Capabilities.Movable) == 0));
            Assert.IsTrue(Stacks().All(s => (s.capabilities & Capabilities.Deletable) == 0));
        }

        [Test]
        public void HotReload_MovesAnOutputNodeToItsNewStack_AndDropsTheEmptyOne()
        {
            Open();

            Write(Hints(kSurface, "Lighting, 3")
                + "UNITY_VIRTUAL void OnSurface(in float3 positionWS, inout half3 albedo, out half alpha) { alpha = 1; }\n"
                + kVertexFunction + kTintFunction);
            Reload(graph);
            HandleChanges();

            CollectionAssert.AreEquivalent(new[] { "Vertex", "Lighting", "" }, StackContexts());
            CollectionAssert.AreEqual(new[] { "OnSurface" }, OutputsIn(Stack("Lighting")));
        }

        [Test]
        public void DeletingAnOrphanOutputNode_RemovesItAndItsStack()
        {
            Open();
            Write(kSurfaceFunction + kTintFunction);
            Reload(graph);
            HandleChanges();
            var orphan = Output(graph, kVertex);

            graph.RemoveElements(new AbstractMaterialNode[] { orphan }, new IEdge[0], new GroupData[0], new StickyNoteData[0]);
            HandleChanges();

            Assert.IsFalse(NodeViews<VirtualFunctionOutputNode>().Any(v => v.node == orphan));
            CollectionAssert.AreEquivalent(new[] { "Fragment", "" }, StackContexts());
        }

        [Test]
        [UnityPlatform(exclude = new RuntimePlatform[] {
            RuntimePlatform.LinuxEditor // Disabled for Instability https://unitycorp.atlassian.net/browse/UUM-163082
        })]
        public void Undo_KeepsEachOutputNodeInItsStack()
        {
            Open();
            var saved = new GraphData();
            MultiJson.Deserialize(saved, MultiJson.Serialize(graph));

            graph.ReplaceWith(saved);
            HandleChanges(true);

            Assert.AreEqual(3, NodeViews<VirtualFunctionOutputNode>().Count);
            Assert.IsTrue(NodeViews<VirtualFunctionOutputNode>().All(v => v.GetFirstAncestorOfType<VirtualFunctionStackView>() != null));
            CollectionAssert.AreEquivalent(new[] { "Vertex", "Fragment", "" }, StackContexts());
        }

        [Test]
        [UnityPlatform(exclude = new RuntimePlatform[] {
            RuntimePlatform.LinuxEditor // Disabled for Instability https://unitycorp.atlassian.net/browse/UUM-162552
        })]
        public void InputAndBaseNodes_AreShownOutsideTheStacks()
        {
            Open();

            AddNode<VirtualFunctionInputNode>(graph, kSurface);
            AddNode<VirtualFunctionBaseNode>(graph, kSurface);
            HandleChanges();

            Assert.AreEqual(1, NodeViews<VirtualFunctionInputNode>().Count);
            Assert.AreEqual(1, NodeViews<VirtualFunctionBaseNode>().Count);
            Assert.IsNull(NodeViews<VirtualFunctionInputNode>().Single().GetFirstAncestorOfType<VirtualFunctionStackView>());
        }

        [Test]
        public void InputFieldsOfAnOrphanThatRecovers_LoseTheInactiveStyling()
        {
            var baseCall = AddNode<VirtualFunctionBaseNode>(graph, kSurface);
            Write(kVertexFunction + kTintFunction);
            Reload(graph);
            Open();
            var inputFields = ViewOf(baseCall).Query<PortInputView>().ToList();
            Assert.IsNotEmpty(inputFields);
            Assert.IsTrue(inputFields.All(v => v.ClassListContains("disabled")));

            Write(kDefault);
            Reload(graph);
            HandleChanges();

            Assert.IsTrue(baseCall.isActive);
            Assert.IsFalse(ViewOf(baseCall).Query<PortInputView>().ToList().Any(v => v.ClassListContains("disabled")));
        }

        [Test]
        public void GoToOutputNode_SelectsTheOutputNodeOfTheFunction()
        {
            Open();
            var input = AddNode<VirtualFunctionInputNode>(graph, kVertex);
            HandleChanges();

            VirtualFunctionNodeMenu.GoToOutputNode(m_View.graphView, input);

            var selected = m_View.graphView.selection.OfType<MaterialNodeView>().Single();
            Assert.AreSame(Output(graph, kVertex), selected.node);
        }

        [Test]
        public void NewStacks_ArePlacedBelowThePlacedOnes()
        {
            var placed = new VirtualFunctionStackData("Vertex", new List<string>()) { position = new Vector2(100, 50) };
            var added = new VirtualFunctionStackData("Fragment", new List<string>());

            VirtualFunctionStackData.PlaceNew(new[] { placed, added }, new[] { new Vector2(200, 300), new Vector2(200, 100) });

            Assert.IsTrue(added.isPlaced);
            Assert.AreEqual(100, added.position.x);
            Assert.Greater(added.position.y, 350);
        }

        [Test]
        public void HoveringAnOutputNode_HighlightsTheInputAndBaseNodesOfItsFunction_UntilTheMouseLeaves()
        {
            Open();
            var surfaceInput = AddNode<VirtualFunctionInputNode>(graph, kSurface);
            var surfaceBase = AddNode<VirtualFunctionBaseNode>(graph, kSurface);
            var vertexInput = AddNode<VirtualFunctionInputNode>(graph, kVertex);
            HandleChanges();
            var output = ViewOf(Output(graph, kSurface));

            Hover(output, true);

            Assert.IsTrue(IsHovered(ViewOf(surfaceInput)));
            Assert.IsTrue(IsHovered(ViewOf(surfaceBase)));
            Assert.IsFalse(IsHovered(ViewOf(vertexInput)));
            Assert.IsFalse(IsHovered(output));

            Hover(output, false);

            Assert.IsFalse(IsHovered(ViewOf(surfaceInput)));
            Assert.IsFalse(IsHovered(ViewOf(surfaceBase)));
        }

        [Test]
        public void HoveringAnInputNode_HighlightsTheOtherNodesOfItsFunction_UntilTheMouseLeaves()
        {
            Open();
            var surfaceInput = AddNode<VirtualFunctionInputNode>(graph, kSurface);
            var surfaceBase = AddNode<VirtualFunctionBaseNode>(graph, kSurface);
            HandleChanges();

            Hover(ViewOf(surfaceInput), true);

            Assert.IsTrue(IsHovered(ViewOf(Output(graph, kSurface))));
            Assert.IsTrue(IsHovered(ViewOf(surfaceBase)));
            Assert.IsFalse(IsHovered(ViewOf(surfaceInput)));

            Hover(ViewOf(surfaceInput), false);

            Assert.IsFalse(IsHovered(ViewOf(surfaceBase)));
        }

        [Test]
        public void HoveringAStructNode_HighlightsTheOtherNodesOfItsStruct_UntilTheMouseLeaves()
        {
            Open();
            var make = AddStructNode<StructMakeNode>(graph);
            var breakNode = AddStructNode<StructBreakNode>(graph);
            var lightingMake = AddStructNode<StructMakeNode>(graph, kLighting);
            HandleChanges();

            Hover(ViewOf(make), true);

            Assert.IsTrue(IsHovered(ViewOf(breakNode)));
            Assert.IsFalse(IsHovered(ViewOf(lightingMake)));
            Assert.IsFalse(IsHovered(ViewOf(make)));

            Hover(ViewOf(make), false);

            Assert.IsFalse(IsHovered(ViewOf(breakNode)));
        }

        [Test]
        public void HoveringAPropertyReferenceNode_HighlightsTheOtherNodesOfItsProperty_AndItsRow_UntilTheMouseLeaves()
        {
            Open();
            var first = AddPropertyReferenceNode(graph);
            var second = AddPropertyReferenceNode(graph);
            var gloss = AddPropertyReferenceNode(graph, kGloss);
            HandleChanges();

            Hover(PropertyViewOf(first), true);

            Assert.IsTrue(IsHovered(PropertyViewOf(second)));
            Assert.IsTrue(IsHovered(InterfacePropertyRow()));
            Assert.IsFalse(IsHovered(PropertyViewOf(gloss)));
            Assert.IsFalse(IsHovered(InterfacePropertyRow("Gloss")));
            Assert.IsFalse(IsHovered(PropertyViewOf(first)));

            Hover(PropertyViewOf(first), false);

            Assert.IsFalse(IsHovered(PropertyViewOf(second)));
            Assert.IsFalse(IsHovered(InterfacePropertyRow()));
        }

        [Test]
        public void HoveringAShaderInterfaceRow_HighlightsItsReferenceNodes_UntilTheMouseLeaves()
        {
            Open();
            var reference = AddPropertyReferenceNode(graph);
            var gloss = AddPropertyReferenceNode(graph, kGloss);
            HandleChanges();

            Hover(InterfacePropertyRow(), true);

            Assert.IsTrue(IsHovered(PropertyViewOf(reference)));
            Assert.IsFalse(IsHovered(PropertyViewOf(gloss)));
            Assert.IsFalse(IsHovered(InterfacePropertyRow()));

            Hover(InterfacePropertyRow(), false);

            Assert.IsFalse(IsHovered(PropertyViewOf(reference)));
        }

        [Test]
        public void ProviderNodes_ShowTheirAuthoredTooltips_OnTheTitleAndPorts()
        {
            Write(kDefault + kFogFunction);
            Reload(graph);
            Open();
            var view = ViewOf(Output(graph, kFog));
            ShaderPort Port(string name) => view.Query<ShaderPort>().Where(p => p.slot.shaderOutputName == name).First();

            Assert.AreEqual("Blends in fog.", TooltipOf(view.Q("title")));
            Assert.AreEqual("The fogged color.", TooltipOf(Port(HeaderUtils.kReturnSlotName)));
            Assert.AreEqual("How thick the fog is.", TooltipOf(Port("density")));
        }

        [Test]
        public void EnsureBaseCall_ChangedForOneOfTwoSelectedNodes_ShowsInBothInspectors()
        {
            Open();
            var input = AddNode<VirtualFunctionInputNode>(graph, kSurface);
            var baseNode = AddNode<VirtualFunctionBaseNode>(graph, kSurface);
            HandleChanges();
            m_View.graphView.ClearSelection();
            m_View.graphView.AddToSelection(ViewOf(input));
            m_View.graphView.AddToSelection(ViewOf(baseNode));
            m_View.inspectorView.Update();
            var toggle = EnsureBaseCallToggles()[0];

            using (var evt = ChangeEvent<bool>.GetPooled(true, false))
            {
                evt.target = toggle;
                toggle.SendEvent(evt);
            }

            Assert.AreEqual(2, EnsureBaseCallToggles().Count);
            Assert.IsTrue(EnsureBaseCallToggles().All(t => !t.value));
        }

        [Test]
        public void SelectingAnOrphan_ShowsItsKeyAndWhereItsProviderWasLookedFor()
        {
            var input = AddNode<VirtualFunctionInputNode>(graph, kVertex);
            Write(kSurfaceFunction);
            Reload(graph);
            Open();

            Inspect(ViewOf(input));

            Assert.IsTrue(input.isOrphaned);
            Assert.AreEqual(kVertex, InspectorValue("Key"));
            Assert.AreEqual(kPath, InspectorValue("Shader Interface"));
        }

        [Test]
        public void SelectingAVirtualFunctionNode_ShowsItsTooltipAndParametersInTheInspector()
        {
            Write(kDefault + kFogFunction);
            Reload(graph);
            Open();

            Inspect(ViewOf(Output(graph, kFog)));

            Assert.AreEqual("Blends in fog.", InspectorValue("Tooltip"));
            CollectionAssert.Contains(InspectorLabels(), "Parameters");
            Assert.AreEqual("return half3", InspectorValue("Out"));
            Assert.AreEqual("The fogged color.", InspectorDetail("Out"));
            Assert.AreEqual("in half3", InspectorValue("color"));
            Assert.IsNull(InspectorDetail("color"));
            Assert.AreEqual("out half", InspectorValue("density"));
            Assert.AreEqual("How thick the fog is.", InspectorDetail("density"));
        }

        [Test]
        public void SelectingAPartialStructNode_ListsTheInterfacesFields_AndEditsTheCustomOnes()
        {
            Open();
            var make = AddStructNode<StructMakeNode>(graph);
            graph.SetPartialStructCustomFields(kVaryings, new[] { Custom("fog", "half") });
            HandleChanges();

            Inspect(ViewOf(make));

            CollectionAssert.Contains(InspectorLabels(), "Fields");
            Assert.AreEqual("float : INTERP0", InspectorValue("noise"));
            Assert.AreEqual("half3 : INTERP1", InspectorValue("color"));
            Assert.IsFalse(InspectorLabels().Contains("fog"), "Custom fields are listed in Settings.");
            Assert.IsNotNull(m_View.inspectorView.Q<ReorderableListView<PartialStructProvider.CustomField>>());
        }

        [Test]
        public void SelectingAPropertyReferenceNode_ShowsThePropertysDeclarationInTheInspector()
        {
            Open();
            var node = AddPropertyReferenceNode(graph);
            HandleChanges();

            Inspect(PropertyViewOf(node));

            Assert.AreEqual("Base color Node", m_View.inspectorView.Q<PropertySheet>().Q("header").Q<Label>().text);
            Assert.AreEqual(kBaseColor, InspectorValue("Key"));
            Assert.AreEqual("Base color", InspectorValue("Display Name"));
            Assert.AreEqual("half4", InspectorValue("Type"));
            Assert.AreEqual("Color", InspectorValue("Property"));
            Assert.AreEqual("1, 1, 1, 1", InspectorValue("Default"));
            Assert.AreEqual("UnityPerMaterial", InspectorValue("Constant Buffer"));
            Assert.IsTrue(m_View.inspectorView.Query<Label>().ToList().Any(l => l.selection.isSelectable && l.text == kBaseColor));
        }

        [Test]
        public void SelectingAShaderInterfaceProperty_ShowsItsDeclarationInTheInspector()
        {
            Open();
            var row = InterfacePropertyRow("Gloss");
            Assert.IsTrue(row.IsSelectable());

            Inspect(row);

            Assert.AreEqual(kGloss, InspectorValue("Key"));
            Assert.AreEqual("half", InspectorValue("Type"));
            Assert.AreEqual("Range (0, 1)", InspectorValue("Property"));
            Assert.AreEqual("0.5", InspectorValue("Default"));
        }

        [Test]
        public void ActionKeyDragFromAStructOutput_AddsABreakNodeConnectedToIt()
        {
            Open();
            var make = AddStructNode<StructMakeNode>(graph);
            HandleChanges();
            var port = ViewOf(make).Query<ShaderPort>().Where(p => p.slot.shaderOutputName == ProviderSlotUtils.kStructSlotName).First();

            Drag(port, m_View.graphView, CanvasPoint(), ActionKey);

            var breakNode = graph.GetNodes<StructBreakNode>().Single();
            Assert.AreEqual(1, graph.GetEdges(Slot(breakNode, ProviderSlotUtils.kStructSlotName, true).slotReference).Count());
        }

        [Test]
        public void ActionKeyPressOnAStructPort_WithoutMoving_AddsNothing()
        {
            Open();
            var make = AddStructNode<StructMakeNode>(graph);
            HandleChanges();
            var port = ViewOf(make).Query<ShaderPort>().Where(p => p.slot.shaderOutputName == ProviderSlotUtils.kStructSlotName).First();

            SendMouse(port, EventType.MouseDown, Vector2.zero, ActionKey);
            SendMouse(m_View.graphView, EventType.MouseUp, new Vector2(2, 0), ActionKey);

            CollectionAssert.IsEmpty(graph.GetNodes<StructBreakNode>());
        }

        static string[] MenuActions(DropdownMenu menu) => menu.MenuItems().OfType<DropdownMenuAction>().Select(a => a.name).ToArray();

        [Test]
        public void ConvertTo_OffersTheOtherStructNodes_AndReplacesTheNode()
        {
            Open();
            var make = AddStructNode<StructMakeNode>(graph);
            HandleChanges();
            var menu = new DropdownMenu();
            using var evt = ContextualMenuPopulateEvent.GetPooled(null, menu, ViewOf(make), null);

            m_View.graphView.AddConversionActions(evt, make);

            CollectionAssert.AreEquivalent(new[] { $"Convert To/{kVaryings} Break", $"Convert To/{kVaryings} Composite" }, MenuActions(menu));
            menu.MenuItems().OfType<DropdownMenuAction>().Single(a => a.name == $"Convert To/{kVaryings} Composite").Execute();
            Assert.IsFalse(graph.ContainsNode(make));
            Assert.AreEqual(1, graph.GetNodes<StructCompositeNode>().Count());
        }

        [Test]
        public void ConvertTo_IsNotOfferedForAnOrphan()
        {
            var make = AddStructNode<StructMakeNode>(graph);
            Write(kLightingStruct + kSurfaceFunction + kVertexFunction + kTintFunction);
            Reload(graph);
            Open();
            var menu = new DropdownMenu();
            using var evt = ContextualMenuPopulateEvent.GetPooled(null, menu, ViewOf(make), null);

            m_View.graphView.AddConversionActions(evt, make);

            CollectionAssert.IsEmpty(MenuActions(menu));
        }

        [Test]
        public void PropertyReferenceNode_IsDrawnAsALabelAndItsPort()
        {
            Open();
            var node = AddPropertyReferenceNode(graph);
            HandleChanges();
            var view = PropertyViewOf(node);

            Assert.IsNull(view.Q("title-label"));
            Assert.AreEqual(node.FindOutputSlot<MaterialSlot>(PropertyReferenceNode.kOutputSlotId).displayName, view.Q<Label>("type").text);
            Assert.IsTrue(view.FindPort(node.GetSlotReference(PropertyReferenceNode.kOutputSlotId), out _));
        }

        [Test]
        public void PropertyReferenceNode_OfAPropertyTheInterfaceDropped_IsDrawnDisabled_UntilItComesBack()
        {
            Open();
            var node = AddPropertyReferenceNode(graph);
            HandleChanges();

            Write(kDefault, properties: kGlossProperty);
            Reload(graph);
            HandleChanges();
            Assert.IsTrue(PropertyViewOf(node).ClassListContains("disabled"));

            Write(kDefault);
            Reload(graph);
            HandleChanges();
            Assert.IsFalse(PropertyViewOf(node).ClassListContains("disabled"));
        }

        [Test]
        public void PropertyReferenceNode_WhosePropertyChangesType_ShowsTheNewPort()
        {
            Open();
            var node = AddPropertyReferenceNode(graph);
            HandleChanges();

            Write(kDefault, properties: kBaseColorProperty.Replace("half4", "half3") + kGlossProperty);
            Reload(graph);
            HandleChanges();

            Assert.IsTrue(PropertyViewOf(node).FindPort(node.GetSlotReference(PropertyReferenceNode.kOutputSlotId), out var port));
            Assert.IsInstanceOf<Vector3MaterialSlot>(port.slot);
        }

        [Test]
        public void PropertyReferenceNode_WhosePropertyIsRenamed_ShowsTheNewName()
        {
            Open();
            var node = AddPropertyReferenceNode(graph);
            HandleChanges();

            Write(kDefault, properties: kBaseColorProperty.Replace("Base color", "Albedo") + kGlossProperty);
            Reload(graph);
            HandleChanges();

            var label = PropertyViewOf(node).Q<Label>("type").text;
            StringAssert.StartsWith("Albedo", label);
            Assert.AreEqual(node.FindOutputSlot<MaterialSlot>(PropertyReferenceNode.kOutputSlotId).displayName, label);
        }

        [Test]
        public void ShaderInterfaceTab_ListsTheInterfacesProperties()
        {
            Open();

            Assert.IsNotNull(m_View.graphView.Q<TabView>(className: "sg-shader-interface-properties"));
            CollectionAssert.AreEqual(new[] { "Base color", "Gloss" }, InterfacePropertyRows().Select(r => r.Q<Pill>().text).ToArray());
            CollectionAssert.AreEqual(new[] { "half4", "half" },
                InterfacePropertyRows().Select(r => r.Q<Label>(className: "sg-shader-interface-properties__type").text).ToArray());
        }

        [Test]
        public void ShaderInterfaceRows_AreOutsideTheTabs()
        {
            Open();

            Assert.IsNull(InterfacePropertyRow().GetFirstAncestorOfType<Tab>());
        }

        [Test]
        public void ShaderInterfaceTab_ShowsTheInterfacesPropertiesInPlaceOfTheGraphs()
        {
            Open();
            var tabs = m_View.graphView.Q<TabView>(className: "sg-shader-interface-properties");
            var blackboard = m_View.graphView.Q<SGBlackboard>();
            // Picking lays the panel out, resolving styles.
            DisplayStyle DisplayOf(VisualElement element)
            {
                m_View.graphView.panel.Pick(Vector2.zero);
                return element.resolvedStyle.display;
            }
            Assert.AreEqual(DisplayStyle.None, DisplayOf(InterfacePropertyList()));
            Assert.AreEqual(DisplayStyle.Flex, DisplayOf(blackboard.scrollView));

            tabs.activeTab = tabs.Query<Tab>().ToList().Single(t => t.label == "Shader Interface");

            Assert.AreEqual(DisplayStyle.Flex, DisplayOf(InterfacePropertyList()));
            Assert.AreEqual(DisplayStyle.None, DisplayOf(blackboard.scrollView));
            Assert.AreEqual(DisplayStyle.None, DisplayOf(blackboard.Q("addButton")));

            // Showing the blackboard again shows its own list, unless the tab puts it back.
            try
            {
                m_View.viewSettings.isBlackboardVisible = false;
                m_View.UserViewSettingsChangeCheck(m_View.colorManager.activeIndex);
                m_View.viewSettings.isBlackboardVisible = true;
                m_View.UserViewSettingsChangeCheck(m_View.colorManager.activeIndex);

                Assert.AreEqual(DisplayStyle.Flex, DisplayOf(InterfacePropertyList()));
                Assert.AreEqual(DisplayStyle.None, DisplayOf(blackboard.scrollView));
            }
            finally
            {
                m_View.viewSettings.isBlackboardVisible = true;
                m_View.UserViewSettingsChangeCheck(m_View.colorManager.activeIndex);
            }
        }

        [Test]
        public void ShaderInterfaceTab_FollowsAReload_AndDeselectsTheRowsItReplaces()
        {
            Open();
            var row = InterfacePropertyRow();
            m_View.graphView.AddToSelection(row);

            Write(kDefault, properties: kGlossProperty);
            Reload(graph);
            HandleChanges();

            CollectionAssert.AreEqual(new[] { "Gloss" }, InterfacePropertyRows().Select(r => r.Q<Pill>().text).ToArray());
            CollectionAssert.DoesNotContain(m_View.graphView.selection, row);
        }

        string EmptyText() => InterfacePropertyList().Q<Label>(className: "sg-shader-interface-properties__empty")?.text;

        [Test]
        public void ShaderInterfaceTab_WithoutAnInterface_AsksForOne()
        {
            graph.SetShaderInterface(null);
            Open();

            StringAssert.StartsWith("Select a shader interface", EmptyText());
        }

        [Test]
        public void ShaderInterfaceTab_WithAnInterfaceThatCantLoad_SaysSo()
        {
            WritePlainShader();
            Reload(graph);
            Open();

            StringAssert.Contains("can't be loaded", EmptyText());
        }

        [Test]
        public void ShaderInterfaceTab_WithAnInterfaceWithoutProperties_SaysSo()
        {
            Write(kDefault, properties: string.Empty);
            Reload(graph);
            Open();

            StringAssert.Contains("declares no uniform properties", EmptyText());
        }

        [Test]
        public void DraggingAShaderInterfaceProperty_AddsAReferenceToIt()
        {
            Open();
            var row = InterfacePropertyRow();

            Drag(row, row, CanvasPoint());

            Assert.AreSame(PropertyReference(graph), graph.GetNodes<PropertyReferenceNode>().Single().Provider);
        }

        [Test]
        public void BlackboardInputWithAShaderInterfacePropertyName_GetsAnErrorBadge_UntilItIsRenamed()
        {
            var property = new ColorShaderProperty();
            graph.AddGraphInput(property);
            graph.categories.First().InsertItemIntoCategory(property);
            property.overrideReferenceName = kBaseColor;
            Open();
            HandleChanges();
            SGBlackboardField Field() => m_View.graphView.Query<SGBlackboardField>().Where(f => f.userData == property).First();

            StringAssert.Contains("is reserved by the Shader Interface", Field().Q<IconBadge>().badgeText);

            property.overrideReferenceName = "_Renamed";
            graph.ValidateGraph();
            HandleChanges();

            Assert.IsNull(Field().Q<IconBadge>());
        }
    }
}
