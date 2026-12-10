using System.Collections.Generic;
using System.Collections.Immutable;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal interface IVirtualFunction : IShaderFunction
    {
        bool IsPureVirtual { get; }
        IEnumerable<IShaderPass> Passes { get; }

        // When true, the override calls the base first, unless its call stack already does.
        bool EnsureBaseCall { get; }

        // EnsureBaseCall doesn't make it a different declaration.
        bool IDefinition.IsDuplicateOf(IDefinition other) => other is IVirtualFunction function && ShaderObjectUtils.AreDuplicates(this, function);
    }

    internal readonly struct ShaderVirtualFunction : IVirtualFunction
    {
        readonly IShaderFunction m_signature;

        public bool IsValid { get; }
        public string Name => m_signature?.Name;
        public IEnumerable<string> Namespace => m_signature?.Namespace ?? ImmutableArray<string>.Empty;
        public FunctionProductionData Production => m_signature?.Production ?? default;
        public FunctionPresentationData Presentation => m_signature?.Presentation ?? default;
        public IShaderType ReturnType => m_signature?.ReturnType;
        public string FunctionBody => m_signature?.FunctionBody;
        public IEnumerable<IShaderField> Parameters => m_signature?.Parameters ?? ImmutableArray<IShaderField>.Empty;
        public bool HasExternalDefinition => true;
        public bool IsPureVirtual { get; }
        public IEnumerable<IShaderPass> Passes { get; }
        public bool EnsureBaseCall { get; }

        internal ShaderVirtualFunction(IShaderFunction signature, bool isPureVirtual, IEnumerable<IShaderPass> passes, bool ensureBaseCall = true)
        {
            m_signature = signature;
            IsValid = signature?.IsValid ?? false;
            IsPureVirtual = isPureVirtual;
            Passes = passes?.ToImmutableArray() ?? ImmutableArray<IShaderPass>.Empty;
            EnsureBaseCall = ensureBaseCall;
        }
    }
}
