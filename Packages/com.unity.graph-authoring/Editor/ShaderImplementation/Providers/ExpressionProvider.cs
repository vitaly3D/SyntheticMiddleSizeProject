using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Scripting.APIUpdating;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    [Serializable]
    [ScriptedProvider]
    [MovedFrom(false, "UnityEditor.ShaderGraph.ProviderSystem", "Unity.ShaderGraph.Editor")]
    internal class ExpressionProvider : IProvider<IShaderFunction>
    {
        // Expression provider is domain agnostic, but we need some sort of keyword filtering that is domain specific.
        internal interface IKeywordFilter
        {
            bool IsReserved(string name);
        }

        internal const string kExpressionProviderKey = "unity:shadergraph:scripted:Expression";
        static readonly string[] kNamespace = { "unity_sg_expression" };

        public ProviderInfo Info => new(kExpressionProviderKey);
        public bool IsValid => Definition is { IsValid: true };

        public IShaderFunction Definition
        {
            get
            {
                EnsureLoaded();
                return m_definition;
            }
        }

        public IReadOnlyList<Message> Messages
        {
            get
            {
                EnsureLoaded();
                return m_messages;
            }
        }

        internal string Expression => m_expression;
        internal string TypeName => m_type;

        [SerializeField]
        string m_name;

        [SerializeField]
        string m_expression;

        [SerializeField]
        string m_type;

        [SerializeReference]
        IKeywordFilter m_keywordFilter;

        [NonSerialized]
        IShaderFunction m_definition;

        [NonSerialized]
        IReadOnlyList<Message> m_messages;

        [NonSerialized]
        bool m_loadAttempted;

        internal ExpressionProvider() : this("Expression", "A", "float") { }

        internal ExpressionProvider(string name, string expression, string type, IKeywordFilter filter = null)
        {
            UpdateExpression(name, expression, type, filter);
        }

        internal void UpdateExpression(string name, string expression, string type, IKeywordFilter filter = null)
        {
            m_name = name;
            m_type = type;
            m_expression = expression;
            m_keywordFilter = filter;
            Reload();
        }

        void EnsureLoaded()
        {
            if (!m_loadAttempted)
                Reload();
        }

        public void Reload()
        {
            m_loadAttempted = true;
            m_definition = ExpressionToShaderFunction(m_name, m_expression, m_type, out _, m_keywordFilter);
            m_messages = Array.Empty<Message>();
        }

        public IProvider Clone() => (ExpressionProvider)MemberwiseClone();

        internal static IShaderFunction ExpressionToShaderFunction(string name, string expression, string type, out string finalExpression, IKeywordFilter keywordFilter = null)
        {
            // don't create fields from comments.
            const string kCommentRegex = @"(\/\*.*?\*\/)|(\/\/.*)";

            // pattern for getting valid identifiers that aren't functions or members.
            const string kIdentifierRegex = @"(?<!\.)\b" + HLSLIdentifiers.kPattern + @"\b(?!\s*[\(])";

            List<string> orderedNames = new();
            HashSet<string> usedNames = new();

            // gather the list of identifiers, deduplicate them, and ignore if they are reserved keywords.
            string HandleName(string name)
            {
                if (!usedNames.Contains(name) && keywordFilter?.IsReserved(name) != true)
                {
                    usedNames.Add(name);
                    orderedNames.Add(name);
                }
                return name;
            }

            // clean out comments.
            expression = Regex.Replace(expression, kCommentRegex, "");

            // process identifiers.
            expression = Regex.Replace(expression, kIdentifierRegex, e => HandleName(e.Value));

            finalExpression = expression;

            // default initialize if there is no expression left.
            if (string.IsNullOrWhiteSpace(expression))
                expression = $"({type})0";

            IShaderType shaderType = new ShaderType(type);

            List<IShaderField> parameters = new();

            foreach (var paramName in orderedNames)
                parameters.Add(new ShaderField(paramName, true, false, shaderType));

            // trust that the name and type is valid.
            var production = new FunctionProductionData(supportsPrecision: true);
            var presentation = new FunctionPresentationData(
                displayName: "Expression",
                searchName: "Expression",
                searchCategory: "Utility",
                searchTerms: new[] { "equation", "calculation", "inline", "code" });
            return new ShaderFunction(name, kNamespace, parameters, shaderType, $"return {expression};", production: production, presentation: presentation);
        }

    }
}
