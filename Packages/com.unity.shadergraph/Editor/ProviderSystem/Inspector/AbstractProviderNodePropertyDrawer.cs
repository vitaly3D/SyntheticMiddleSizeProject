using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.ShaderGraph.ProviderSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.Drawing.Inspector.PropertyDrawers
{
    abstract class AbstractProviderNodePropertyDrawer<T> : IPropertyDrawer, IGetNodePropertyDrawerPropertyData where T : IDefinition
    {
        Action m_SetNodesAsDirtyCallback;
        Action m_UpdateNodeViewsCallback;

        public Action inspectorUpdateDelegate { get; set; }

        void IGetNodePropertyDrawerPropertyData.GetPropertyData(Action setNodesAsDirtyCallback, Action updateNodeViewsCallback)
        {
            m_SetNodesAsDirtyCallback = setNodesAsDirtyCallback;
            m_UpdateNodeViewsCallback = updateNodeViewsCallback;
        }

        public VisualElement DrawProperty(PropertyInfo propertyInfo, object actualObject, InspectableAttribute attribute)
        {
            var node = (AbstractProviderNode<T>)actualObject;
            var sheet = new PropertySheet(PropertyDrawerUtils.CreateLabel($"{node.name} Node", 0, FontStyle.Bold));
            PropertyDrawerUtils.AddDefaultNodeProperties(sheet, node, m_SetNodesAsDirtyCallback, m_UpdateNodeViewsCallback);
            if (!node.isOrphaned)
            {
                AddDescription(ProviderInspectorUtils.AddSection(sheet, "Description"), node);
                ProviderInspectorUtils.AddFields(sheet, fieldsTitle, FieldsOf(node));

                var settings = new VisualElement();
                AddSettings(settings, node, m_SetNodesAsDirtyCallback, m_UpdateNodeViewsCallback);
                if (settings.childCount > 0)
                    ProviderInspectorUtils.AddSection(sheet, "Settings").Add(settings);
            }
            else
                AddOrphanDescription(ProviderInspectorUtils.AddSection(sheet, "Description"), node);
            ProviderInspectorUtils.AddMessages(sheet, node.messages);
            return sheet;
        }

        void IPropertyDrawer.DisposePropertyDrawer()
        {
        }

        void AddDescription(VisualElement section, AbstractProviderNode<T> node)
        {
            var provider = node.Provider;
            ProviderInspectorUtils.AddValue(section, "Key", provider.Info.ProviderKey);
            AddDescriptionValues(section, node);
            if (!string.IsNullOrEmpty(node.tooltip))
                ProviderInspectorUtils.AddValue(section, "Tooltip", node.tooltip);
            AddDescriptionBlocks(section, node);
        }

        // An orphan shows the key it was saved with and where its provider was looked for.
        static void AddOrphanDescription(VisualElement section, AbstractProviderNode<T> node)
        {
            var provider = node.Provider;
            ProviderInspectorUtils.AddValue(section, "Key", node.isLocal ? node.providerKey : provider?.Info.ProviderKey ?? "None");
            var assetID = node.isLocal ? node.owner?.shaderInterface?.AssetID ?? default : provider?.AssetID ?? default;
            var path = assetID != default ? AssetDatabase.GUIDToAssetPath(assetID) : null;
            ProviderInspectorUtils.AddValue(section, node.isLocal ? "Shader Interface" : "Source", string.IsNullOrEmpty(path) ? "Missing" : path);
        }

        private protected virtual string fieldsTitle => "Fields";

        private protected virtual IEnumerable<IShaderField> FieldsOf(AbstractProviderNode<T> node) => Array.Empty<IShaderField>();

        private protected virtual void AddDescriptionValues(VisualElement section, AbstractProviderNode<T> node)
        {
        }

        private protected virtual void AddDescriptionBlocks(VisualElement section, AbstractProviderNode<T> node)
        {
        }

        private protected virtual void AddSettings(VisualElement section, AbstractProviderNode<T> node, Action setNodesAsDirtyCallback, Action updateNodeViewsCallback)
        {
        }
    }
}
