using System;
using UnityEditor.Experimental.GraphView;
using UnityEditor.Graphing;
using UnityEditor.Rendering;
using UnityEditor.ShaderGraph.Drawing;
using UnityEditor.ShaderGraph.Drawing.Inspector.PropertyDrawers;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.ProviderSystem
{
    sealed class PropertyReferenceNodeView : TokenNode, IShaderNodeView, IInspectable
    {
        internal const string kTokenClass = "sg-interface-token";

        public PropertyReferenceNodeView(PropertyReferenceNode node, IEdgeConnectorListener connectorListener)
            : base(null, ShaderPort.Create(node.FindOutputSlot<MaterialSlot>(PropertyReferenceNode.kOutputSlotId), connectorListener))
        {
            ProviderStyleSheets.Add(this, ProviderStyleSheets.kPropertyReferenceNodeView);
            ProviderStyleSheets.Add(this, ProviderStyleSheets.kInterfaceToken);
            AddToClassList(kTokenClass);
            icon = EditorGUIUtility.IconContent("Shader Icon").image;
            this.node = node;
            viewDataKey = node.objectId;
            userData = node;
            SetPosition(new Rect(node.drawState.position.x, node.drawState.position.y, 0, 0));

            this.Q("title-label").RemoveFromHierarchy();
            Add(new VisualElement { name = "disabledOverlay", pickingMode = PickingMode.Ignore });
            SetActive(node.isActive);
        }

        public Node gvNode => this;

        [Inspectable("Node", null)]
        public AbstractMaterialNode node { get; }

        public VisualElement colorElement => null;
        public string inspectorTitle => $"{node.name} (Node)";

        public object GetObjectToInspect() => node;

        public void SupplyDataToPropertyDrawer(IPropertyDrawer propertyDrawer, Action inspectorUpdateDelegate)
        {
            if (propertyDrawer is IGetNodePropertyDrawerPropertyData nodePropertyDrawer)
                nodePropertyDrawer.GetPropertyData(null, null);
        }

        public void SetColor(Color newColor)
        {
        }

        public void ResetColor()
        {
        }

        public void UpdatePortInputTypes()
        {
        }

        public void UpdateDropdownEntries()
        {
        }

        public void OnModified(ModificationScope scope)
        {
            SetActive(node.isActive);
            if (output is ShaderPort port && node.FindOutputSlot<MaterialSlot>(PropertyReferenceNode.kOutputSlotId) is { } slot)
            {
                port.slot = slot;
                port.portName = slot.displayName;
            }
        }

        void SetActive(bool active)
        {
            if (active)
                RemoveFromClassList("disabled");
            else
                AddToClassList("disabled");
        }

        public void AttachMessage(string errString, ShaderCompilerMessageSeverity severity)
        {
            ClearMessage();
            var badge = severity == ShaderCompilerMessageSeverity.Error
                ? InternalBridge.IconBadge.CreateError(errString)
                : InternalBridge.IconBadge.CreateComment(errString);
            Add(badge);
            badge.AttachTo(this, SpriteAlignment.RightCenter);
        }

        public void ClearMessage()
        {
            var badge = this.Q<IconBadge>();
            badge?.Detach();
            badge?.RemoveFromHierarchy();
        }

        public bool FindPort(SlotReference slot, out ShaderPort port)
        {
            port = output as ShaderPort;
            return port != null && port.slot.slotReference.Equals(slot);
        }

        public void Dispose()
        {
        }
    }
}
