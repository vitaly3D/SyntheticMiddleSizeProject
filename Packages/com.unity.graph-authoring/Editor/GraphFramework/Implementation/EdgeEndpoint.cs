using System;

namespace Unity.GraphAuthoring.Editor
{
    [Serializable]
    struct EdgeEndpoint : IEquatable<EdgeEndpoint>
    {
        public GraphNodeId NodeId;
        public string PortName;

        public EdgeEndpoint(GraphNodeId nodeId, string portName)
        {
            NodeId = nodeId;
            PortName = portName;
        }

        public bool Equals(EdgeEndpoint other) => NodeId == other.NodeId && PortName == other.PortName;

        public override bool Equals(object obj) => obj is EdgeEndpoint other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(NodeId, PortName);

        public static bool operator ==(EdgeEndpoint left, EdgeEndpoint right) => left.Equals(right);

        public static bool operator !=(EdgeEndpoint left, EdgeEndpoint right) => !left.Equals(right);
    }
}
