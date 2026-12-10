using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.ShaderGraph.ProviderSystem;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.Drawing.Inspector.PropertyDrawers
{
    [SGPropertyDrawer(typeof(PropertyReferenceNode))]
    class PropertyReferenceNodePropertyDrawer : AbstractProviderNodePropertyDrawer<IShaderProperty>
    {
        private protected override void AddDescriptionValues(VisualElement section, AbstractProviderNode<IShaderProperty> node)
            => ProviderInspectorUtils.AddPropertyDeclaration(section, node.Provider.Definition);
    }
}
