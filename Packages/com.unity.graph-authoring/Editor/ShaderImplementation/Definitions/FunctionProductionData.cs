using System;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    internal readonly struct FunctionProductionData : IEquatable<FunctionProductionData>
    {
        // Interim: replaced by type variables with the shader type rework.
        public bool SupportsPrecision { get; }

        internal FunctionProductionData(bool supportsPrecision = false)
        {
            SupportsPrecision = supportsPrecision;
        }

        public bool Equals(FunctionProductionData other) => SupportsPrecision == other.SupportsPrecision;
        public override bool Equals(object obj) => obj is FunctionProductionData other && Equals(other);
        public override int GetHashCode() => SupportsPrecision.GetHashCode();
    }
}
