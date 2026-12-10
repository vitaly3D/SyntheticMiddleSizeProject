using System;
using Unity.GraphToolkit.Editor;
using Unity.GraphAuthoring.Editor;
using Unity.GraphToolkit.Editor.Implementation;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    /// <summary>
    /// What a declaration is defined as to exist in a GTK graph: the node model type representing it, and the
    /// declaration and state that model is stamped with when created.
    /// </summary>
    abstract class BaseGtkModelInfo
    {
        /// <summary>
        /// The public node type to instantiate. It always implements <see cref="IBaseGtkNode"/>.
        /// </summary>
        public Type NodeType { get; }

        /// The Imp type GTK wraps it in. Derived, never chosen by the tool.
        public Type NodeModelType => UserNodeHelper.GetNodeImpType(NodeType);

        /// <summary>
        /// The declaration the node model is stamped with.
        /// </summary>
        public INodeDeclaration Declaration { get; }

        /// <summary>
        /// The state the node model is stamped with, or null to use the declaration's default state.
        /// </summary>
        public IGraphNodeState State { get; }

        protected BaseGtkModelInfo(Type nodeType, INodeDeclaration declaration, IGraphNodeState state)
        {
            NodeType = nodeType;
            Declaration = declaration;
            State = state;
        }

        /// Creates and assigns a public node instance to a node model.
        public void InitializeNodeModel(AbstractNodeModel model)
        {
            var node = (Node)Activator.CreateInstance(NodeType);
            ((IBaseGtkNode)node).Initialize(Declaration.GetType(), State?.Copy());
            switch (model)
            {
                case UserContextNodeModelImp c: c.InitCustomNode((ContextNode)node); break;
                case UserBlockNodeModelImp b:   b.InitCustomNode((BlockNode)node);   break;
                case UserNodeModelImp n:        n.InitCustomNode(node);              break;
                default:
                    throw new InvalidOperationException(
                        $"Cannot initialize a {model?.GetType().Name ?? "null"} with a {NodeType.Name}: the node model must be a UserNodeModelImp, UserContextNodeModelImp or UserBlockNodeModelImp.");
            }
        }
    }

    /// <summary>
    /// A declaration defined as a node in the graph. A declaration definable as this is offered in the graph
    /// library.
    /// </summary>
    class BaseGtkNodeModelInfo : BaseGtkModelInfo
    {
        public BaseGtkNodeModelInfo(Type nodeType, INodeDeclaration declaration, IGraphNodeState state)
            : base(nodeType, declaration, state) { }

        public static BaseGtkNodeModelInfo Create<TNode>(INodeDeclaration d, IGraphNodeState s)
            where TNode : Node, IBaseGtkNode, new()  => new(typeof(TNode), d, s);
    }

    /// <summary>
    /// A declaration defined as a block inside a context node. A separate type from
    /// <see cref="BaseGtkNodeModelInfo"/> because node definition providers are resolved by their result type,
    /// which is what routes a declaration to the library of a context node instead of the graph library.
    /// </summary>
    class BaseGtkBlockModelInfo : BaseGtkModelInfo
    {
        public BaseGtkBlockModelInfo(Type nodeType, INodeDeclaration declaration, IGraphNodeState state)
            : base(nodeType, declaration, state) { }

        public static BaseGtkBlockModelInfo Create<TBlock>(INodeDeclaration d, IGraphNodeState s)
            where TBlock : BlockNode, IBaseGtkNode, new() => new(typeof(TBlock), d, s);
    }
}
