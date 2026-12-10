using System.Collections.Generic;
using Unity.GraphAuthoring.Editor.ProviderSystem;
using UnityEditor.ShaderGraph.ProviderSystem;
using UnityEngine.UIElements;

namespace UnityEditor.ShaderGraph.Drawing.Inspector.PropertyDrawers
{
    abstract class AbstractFunctionNodePropertyDrawer<T> : AbstractProviderNodePropertyDrawer<T> where T : IShaderFunction
    {
        private protected override string fieldsTitle => "Parameters";

        private protected override IEnumerable<IShaderField> FieldsOf(AbstractProviderNode<T> node) => ProviderInspectorUtils.FieldsOf(node.Provider.Definition);

        private protected override void AddDescriptionBlocks(VisualElement section, AbstractProviderNode<T> node)
            => ProviderInspectorUtils.AddBlock(section, "Signature", ShaderObjectUtils.QualifySignature(node.Provider.Definition));
    }
}
