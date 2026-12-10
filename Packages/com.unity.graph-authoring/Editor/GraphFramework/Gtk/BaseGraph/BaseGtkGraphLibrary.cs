using System;
using System.Collections.Generic;
using Unity.GraphToolkit.Editor;
using Unity.GraphToolkit.ItemLibrary.Editor;
using UnityEditor;
using Unity.GraphAuthoring.Editor;
using Unity.GraphAuthoring.Gtk.Editor;
using Unity.GraphToolkit.Editor.Implementation;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    class BaseGtkGraphLibraryHelper : ItemLibraryHelper
    {
        public BaseGtkGraphLibraryHelper(GraphModel graphModel) : base(graphModel) { }

        public override IItemDatabaseProvider GetItemDatabaseProvider()
        {
            if (GraphModel is not BaseGtkGraphModel gtkGraphModel)
                return base.GetItemDatabaseProvider();

            return m_DatabaseProvider ??= gtkGraphModel.CreateItemDatabaseProvider();
        }
    }

    class BaseGtkGraphDatabaseProvider : DefaultDatabaseProvider
    {
        readonly List<BaseGtkBlockModelInfo> m_BlockModelInfos = new();

        public BaseGtkGraphDatabaseProvider(GraphModel graphModel) : base(graphModel) { }

        protected GraphContext AuthoringContext => (GraphModel as BaseGtkGraphModel)?.AuthoringContext;

        protected IReadOnlyList<BaseGtkBlockModelInfo> BlockModelInfos
        {
            get
            {
                GetGraphElementsDatabases();
                return m_BlockModelInfos;
            }
        }

        protected override GraphElementItemDatabase InitialGraphElementDatabase()
        {
            var db = new GraphElementItemDatabase(GraphModel);
            ProcessSupportedDeclarations(db);
            return db;
        }

        public override IReadOnlyList<ItemLibraryDatabaseBase> GetGraphElementContainerDatabases(IGraphElementContainer container)
        {
            if (container is not UserContextNodeModelImp contextNode)
                return base.GetGraphElementContainerDatabases(container);

            var db = new GraphElementItemDatabase(GraphModel);
            foreach (var blockInfo in BlockModelInfos)
            {
                db.Items.Add(CreateBlockLibraryItem(blockInfo, contextNode));
            }

            return new List<ItemLibraryDatabaseBase> { db.Build() };
        }

        protected void ProcessSupportedDeclarations(GraphElementItemDatabase db)
        {
            m_BlockModelInfos.Clear();

            if (AuthoringContext == null)
                return;

            foreach (var type in TypeCache.GetTypesDerivedFrom<INodeDeclaration>())
            {
                if (type.IsAbstract || type.IsInterface)
                    continue;
                if (type.GetConstructor(Type.EmptyTypes) == null)
                    continue;
                if (type.Namespace.EndsWith(".Tests")) // Temp: Ignore declarations used for tests
                    continue;

                var declaration = NodeDeclarationRegistry.GetNodeDeclaration(type);
                if (!AuthoringContext.IsDeclarationSupported(declaration))
                    continue;

                if (declaration is IMultipleNodeDeclaration multiple)
                {
                    foreach (var preset in multiple.Presets)
                    {
                        ProcessDeclaration(db, declaration, preset);
                    }
                }
                else
                {
                    ProcessDeclaration(db, declaration, null);
                }
            }
        }

        protected virtual void ProcessDeclaration(GraphElementItemDatabase db, INodeDeclaration declaration, IGraphNodeState state)
        {
            if (AuthoringContext.CanDefineAs<BaseGtkBlockModelInfo>(declaration))
            {
                m_BlockModelInfos.Add(DefineAs<BaseGtkBlockModelInfo>(declaration, state));
                return;
            }

            var nodeInfo = DefineAs<BaseGtkNodeModelInfo>(declaration, state);
            if (nodeInfo != null)
            {
                db.Items.Add(CreateLibraryItem(nodeInfo));
            }
        }

        protected TInfo DefineAs<TInfo>(INodeDeclaration declaration, IGraphNodeState state) where TInfo : BaseGtkModelInfo
        {
            var node = new GraphNode(null, GraphNodeId.Invalid, declaration, state);

            return AuthoringContext.DefineAs<TInfo>(node)?.Value;
        }

        public static GraphNodeModelLibraryItem CreateLibraryItem(BaseGtkNodeModelInfo info)
        {
            var nodeType = info.NodeModelType;
            var declarationType = info.Declaration.GetType();
            var state = info.State;
            var name = NodeDeclarationRegistry.GetNodeDeclarationName(info.Declaration, state);

            return new GraphNodeModelLibraryItem(name, new NodeItemLibraryData(nodeType),
                data => data.CreateNode(info.NodeModelType, name,
                    node => info.InitializeNodeModel(node)))
            {
                CategoryPath = "Nodes" // NodeDeclarationRegistry.GetNodeDeclarationCategory(declaration)
            };
        }

        public static GraphNodeModelLibraryItem CreateBlockLibraryItem(BaseGtkBlockModelInfo info, UserContextNodeModelImp previewHost)
        {
            var blockType = info.NodeModelType;
            var name = NodeDeclarationRegistry.GetNodeDeclarationName(info.Declaration, info.State);

            var hostNodeType = previewHost.Node.GetType();
            var hostModelType = previewHost.GetType();
            var hostDeclarationType = ((IBaseGtkNode) previewHost.Node).Declaration?.GetType();

            void InitializeBlock(AbstractNodeModel node) => info.InitializeNodeModel(node);

            void InitializeHost(AbstractNodeModel node)
            {
                var hostNode = (ContextNode) Activator.CreateInstance(hostNodeType);
                ((IBaseGtkNode) hostNode).Initialize(hostDeclarationType, null);
                ((UserContextNodeModelImp) node).InitCustomNode(hostNode);
            }

            return new GraphNodeModelLibraryItem(name, new NodeItemLibraryData(blockType), data =>
            {
                if (data is GraphBlockCreationData blockData)
                    return blockData.ContextNodeModel.CreateAndInsertBlock(blockType, name, blockData.OrderInContext, data.Guid, InitializeBlock, data.SpawnFlags);

                if (hostDeclarationType == null)
                    return null;

                var host = data.GraphModel.CreateNode(
                    hostModelType, null, data.Position, data.Guid, InitializeHost, data.SpawnFlags) as ContextNodeModel;
                host?.CreateAndInsertBlock(blockType, name, -1, data.Guid, InitializeBlock, data.SpawnFlags);

                return host;
            })
            {
                CategoryPath = "Blocks"
            };
        }
    }
}

namespace Unity.GraphAuthoring.Editor
{
    static partial class BaseGtkGraphDefaultDefinitionProviders
    {
        [NodeDefinitionProvider]
        public static void Define(this INodeDeclaration declaration, IGraphNodeState state, out Gtk.Editor.BaseGtkNodeModelInfo result)
        {
            result = Gtk.Editor.BaseGtkNodeModelInfo.Create<BaseGtkNode>(declaration, state);
        }
    }
}
