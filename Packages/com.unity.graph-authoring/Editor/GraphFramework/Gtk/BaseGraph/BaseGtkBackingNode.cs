using System;
using UnityEngine;
using Unity.GraphAuthoring.Editor;
using UnityEngine.Serialization;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    [Serializable]
    class BaseGtkBackingNode
    {
        [SerializeField, HideInInspector, FormerlySerializedAs("m_BackingNodeId")]
        GraphNodeId m_NodeId;

        [SerializeField, HideInInspector]
        string m_DeclarationTypeName;

        [SerializeReference, HideInInspector]
        IGraphNodeState m_NodeState;

        [NonSerialized]
        INodeDeclaration m_CachedDeclaration;

        public GraphNodeId NodeId
        {
            get => m_NodeId;
            set => m_NodeId = value;
        }

        public INodeDeclaration Declaration
        {
            get
            {
                if (m_CachedDeclaration == null)
                {
                    m_CachedDeclaration = NodeDeclarationRegistry.GetNodeDeclaration(m_DeclarationTypeName);
                }
                return m_CachedDeclaration;
            }
        }

        public IGraphNodeState State => m_NodeState;

        public void Initialize(Type declarationType, IGraphNodeState state)
        {
            m_DeclarationTypeName = declarationType?.AssemblyQualifiedName;
            m_NodeState = state ?? Declaration.DefaultState;
        }

        public string GetName() => NodeDeclarationRegistry.GetNodeDeclarationName(Declaration, State);
    }
}
