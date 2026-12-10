using Unity.GraphToolkit.Editor;

namespace Unity.GraphAuthoring.Gtk.Editor
{
    [GraphEditorWindowDefinition(typeof(BaseGtkGraphObject))]
    class BaseGtkGraphWindow : GraphViewEditorWindow
    {
        public override ItemLibraryHelper CreateItemLibraryHelper(GraphModel graphModel)
        {
            return graphModel == null ? null : new BaseGtkGraphLibraryHelper(graphModel);
        }

        protected override GraphView CreateGraphView(GraphRootViewModel viewModel, ViewSelection viewSelection)
        {
            return new BaseGtkGraphView(this, GraphTool, GraphViewName, viewModel, viewSelection);
        }
    }
}
