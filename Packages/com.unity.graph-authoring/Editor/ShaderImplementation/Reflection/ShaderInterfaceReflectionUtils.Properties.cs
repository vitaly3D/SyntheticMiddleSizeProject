using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using GUID = UnityEngine.GUID;

namespace Unity.GraphAuthoring.Editor.ProviderSystem.Reflection
{
    internal static partial class ShaderInterfaceReflectionUtils
    {
        const string kUniformAttribute = "Uniform(";

        internal static List<string> GetPropertyKeys(Shader shader)
        {
            List<string> keys = new();
            for (int i = 0; i < shader.GetPropertyCount(); ++i)
                if (TryParseUniform(shader, i, out _, out _, out var uniformName))
                    keys.Add(uniformName);
            return keys;
        }

        internal static bool TryFindProperty(GUID assetID, string uniformName, out int index, out Shader shader)
        {
            if (TryFindShaderInterface(assetID, out _, out shader))
            {
                for (index = 0; index < shader.GetPropertyCount(); ++index)
                {
                    if (TryParseUniform(shader, index, out _, out _, out var name) && name == uniformName)
                        return true;
                }
            }
            index = -1;
            return false;
        }

        internal static IShaderProperty ToShaderProperty(int index, Shader shader, List<Message> messages)
        {
            if (!TryParseUniform(shader, index, out var typeName, out var constantBuffer, out var uniformName))
                return null;

            var propertyType = shader.GetPropertyType(index);
            IFieldEditorData editor = null;
            if (propertyType == ShaderPropertyType.Color)
                editor = new ColorEditorData();
            else if (propertyType == ShaderPropertyType.Range)
            {
                var limits = shader.GetPropertyRangeLimits(index);
                editor = new RangeEditorData(limits.x, limits.y);
            }
            var displayName = shader.GetPropertyDescription(index);
            return new ShaderProperty(uniformName, new ShaderType(typeName), shader.GetPropertyName(index), propertyType, constantBuffer,
                new FieldProductionData(DefaultOf(shader, index, propertyType)),
                new FieldPresentationData(string.IsNullOrEmpty(displayName) ? null : displayName, editor: editor));
        }

        static IFieldDefault DefaultOf(Shader shader, int index, ShaderPropertyType propertyType)
        {
            string Text(float value) => value.ToString(CultureInfo.InvariantCulture);
            switch (propertyType)
            {
                case ShaderPropertyType.Color:
                case ShaderPropertyType.Vector:
                    var vector = shader.GetPropertyDefaultVectorValue(index);
                    return new LiteralDefault($"{Text(vector.x)}, {Text(vector.y)}, {Text(vector.z)}, {Text(vector.w)}");
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    return new LiteralDefault(Text(shader.GetPropertyDefaultFloatValue(index)));
                case ShaderPropertyType.Int:
                    return new LiteralDefault(shader.GetPropertyDefaultIntValue(index).ToString(CultureInfo.InvariantCulture));
                default:
                    return null;
            }
        }

        static bool TryParseUniform(Shader shader, int index, out string typeName, out string constantBuffer, out string uniformName)
        {
            foreach (var attribute in shader.GetPropertyAttributes(index))
                if (TryParseUniformAttribute(attribute, shader.GetPropertyName(index), out typeName, out constantBuffer, out uniformName))
                    return true;

            typeName = null;
            constantBuffer = null;
            uniformName = null;
            return false;
        }

        internal static bool TryParseUniformAttribute(string attribute, string propertyName, out string typeName, out string constantBuffer, out string uniformName)
        {
            typeName = null;
            constantBuffer = null;
            uniformName = null;
            if (attribute == null || !attribute.StartsWith(kUniformAttribute, StringComparison.Ordinal))
                return false;

            int open = kUniformAttribute.Length - 1;
            int close = attribute.LastIndexOf(')');
            if (close <= open)
                return false;

            var arguments = attribute.Substring(open + 1, close - open - 1).Split(',');
            typeName = arguments[0].Trim();
            if (string.IsNullOrEmpty(typeName))
            {
                typeName = null;
                return false;
            }

            constantBuffer = arguments.Length > 1 ? arguments[1].Trim() : null;
            uniformName = arguments.Length > 2 ? arguments[2].Trim() : null;
            if (string.IsNullOrEmpty(uniformName))
                uniformName = propertyName;
            return true;
        }
    }
}
