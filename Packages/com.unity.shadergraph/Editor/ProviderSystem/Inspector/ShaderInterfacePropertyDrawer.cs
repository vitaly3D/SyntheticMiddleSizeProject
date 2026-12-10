using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.ShaderGraph.ProviderSystem;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.Drawing.Inspector.PropertyDrawers
{
    [SGPropertyDrawer(typeof(PropertyReferenceProvider))]
    class ShaderInterfacePropertyDrawer : IPropertyDrawer
    {
        public Action inspectorUpdateDelegate { get; set; }

        public VisualElement DrawProperty(PropertyInfo propertyInfo, object actualObject, InspectableAttribute attribute)
        {
            var provider = (IProvider<IShaderProperty>)actualObject;
            var sheet = new PropertySheet(PropertyDrawerUtils.CreateLabel($"{(provider.IsValid ? provider.Definition.Presentation.DisplayName : provider.Info.ProviderKey)} Property", 0, FontStyle.Bold));
            if (provider.IsValid)
            {
                var section = ProviderInspectorUtils.AddSection(sheet, "Description");
                ProviderInspectorUtils.AddValue(section, "Key", provider.Info.ProviderKey);
                ProviderInspectorUtils.AddPropertyDeclaration(section, provider.Definition);
                if (!string.IsNullOrEmpty(provider.Definition.Presentation.Tooltip))
                    ProviderInspectorUtils.AddValue(section, "Tooltip", provider.Definition.Presentation.Tooltip);
            }

            List<NodeMessage> messages = new();
            ProviderMessageUtils.Collect(provider.Messages, null, messages);
            ProviderInspectorUtils.AddMessages(sheet, messages);
            return sheet;
        }

        public void DisposePropertyDrawer()
        {
        }
    }
}
