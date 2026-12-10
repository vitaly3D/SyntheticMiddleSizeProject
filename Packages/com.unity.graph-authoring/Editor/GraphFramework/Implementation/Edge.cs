using System;

namespace Unity.GraphAuthoring.Editor
{
    [Serializable]
    struct Edge : IEquatable<Edge>
    {
        public EdgeEndpoint Source;
        public EdgeEndpoint Target;

        public Edge(EdgeEndpoint source, EdgeEndpoint target)
        {
            Source = source;
            Target = target;
        }

        public bool Equals(Edge other) => Source == other.Source && Target == other.Target;

        public override bool Equals(object obj) => obj is Edge other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Source, Target);

        public static bool operator ==(Edge left, Edge right) => left.Equals(right);

        public static bool operator !=(Edge left, Edge right) => !left.Equals(right);
    }
}
